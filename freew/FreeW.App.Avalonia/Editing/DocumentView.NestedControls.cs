using Avalonia;
using Free.Shared.Ribbon.Avalonia;
using FreeW.App.Presentation.ContextMenus;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record NestedControlHit(
        NestedCaretStop Caret, int RunIndex, int RunCount, int Start, int Length, Run Source);

    private NestedControlHit? NestedControlAtCaret()
    {
        if (_nestedCaret is not { } caret || _nestedBlockAnchor is not null
            || _nestedAnchorParagraph is { } anchor && anchor != NestedLeaf(caret.Address).ParagraphIndex
            || ResolveNestedParagraph(caret) is not { } paragraph)
            return null;
        var lo = Math.Min(_nestedAnchor, caret.Offset);
        var hi = Math.Max(_nestedAnchor, caret.Offset);
        foreach (var span in ContentControlSpans(paragraph))
        {
            if (lo < span.Start || hi > span.Start + span.Length
                || lo == hi && lo == span.Start + span.Length)
                continue;
            return new(caret, span.FirstRunIndex, span.RunCount, span.Start, span.Length,
                paragraph.Runs[span.FirstRunIndex]);
        }
        return null;
    }

    private NestedControlHit? NestedControlAtPoint(Point point)
    {
        var stop = _nestedCaretStops.Where(s => s.Cell.Contains(point)
                && point.Y >= s.Caret.Y && point.Y < s.Caret.Bottom)
            .OrderBy(s => Math.Abs(s.Caret.X - point.X)).FirstOrDefault();
        if (stop is null)
            return null;
        foreach (var span in ContentControlSpans(stop.Paragraph))
        {
            var line = _nestedCaretStops.Where(s => s.Block == stop.Block && s.Address == stop.Address
                && Math.Abs(s.Caret.Y - stop.Caret.Y) < 0.5
                && s.Offset >= span.Start && s.Offset <= span.Start + span.Length)
                .OrderBy(s => s.Offset).ToList();
            for (var i = 1; i < line.Count; i++)
                if (point.X >= Math.Min(line[i - 1].Caret.X, line[i].Caret.X)
                    && point.X < Math.Max(line[i - 1].Caret.X, line[i].Caret.X))
                    return new(stop, span.FirstRunIndex, span.RunCount, span.Start, span.Length,
                        stop.Paragraph.Runs[span.FirstRunIndex]);
        }
        return null;
    }

    private bool ApplyNestedControl(NestedControlHit hit, Func<Run, Run?> edit)
    {
        if (!ContentControlInteractionPlanner.CanEditExistingContentControl(hit.Source, RestrictEditingPolicy)
            || ResolveNestedParagraph(hit.Caret) is not { } paragraph
            || hit.RunIndex >= paragraph.Runs.Count || !ReferenceEquals(paragraph.Runs[hit.RunIndex], hit.Source)
            || edit(hit.Source) is not { } updated)
            return false;
        MutationBus.Execute(new ReplaceNestedContentControlRunSpanCommand(
            hit.Caret.Block, hit.Caret.Address, hit.RunIndex, hit.RunCount, [updated]));
        _nestedCaret = hit.Caret with { Offset = hit.Start + updated.Text.Length };
        _nestedAnchor = _nestedCaret.Offset;
        _nestedAnchorParagraph = null;
        _nestedBlockAnchor = null;
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
        return true;
    }

    private bool OperateNestedControl(NestedControlHit hit, bool openMenu)
    {
        if (!ContentControlInteractionPlanner.CanEditExistingContentControl(hit.Source, RestrictEditingPolicy))
            return false;
        if (!openMenu)
            return hit.Source.Control?.Kind == ContentControlKind.CheckBox
                && ApplyNestedControl(hit, ContentControlInteractionPlanner.ToggleCheckBox);
        if (hit.Source.Control?.Kind == ContentControlKind.DatePicker)
            return ShowContentControlCalendar(hit.Source,
                date => ApplyNestedControl(hit, run => ContentControlInteractionPlanner.SelectDate(run, date)));
        if (hit.Source.Control?.Kind is not (ContentControlKind.DropDownList or ContentControlKind.ComboBox))
            return false;
        var today = DateTime.Today;
        var menu = AvaloniaContextMenuRenderer.BuildContextMenu(
            FreeWContextMenuPlanner.BuildContentControl(hit.Source, today, true),
            id => ApplyNestedControl(hit, run => FreeWContextMenuPlanner.ApplyContentControlCommand(run, id, today)));
        OpenContextMenu(menu);
        return true;
    }

    private bool ActivateNestedControl(Point point)
    {
        if (NestedControlAtPoint(point) is not { } hit)
            return false;
        if (hit.Source.Control?.Kind == ContentControlKind.CheckBox)
            return OperateNestedControl(hit, false);
        if (hit.Source.Control?.Kind is ContentControlKind.DatePicker or ContentControlKind.DropDownList or ContentControlKind.ComboBox)
            return OperateNestedControl(hit, true);
        if (hit.Source.Control?.WordMetadata is { ShowingPlaceholder: true }
            && ContentControlInteractionPlanner.CanEditContentControlText(hit.Source, RestrictEditingPolicy))
        {
            _nestedCaret = hit.Caret with { Offset = hit.Start + hit.Length };
            _nestedAnchor = hit.Start;
            _nestedAnchorParagraph = null;
            InvalidateVisual();
            CaretMoved?.Invoke();
            return true;
        }
        return false;
    }
}
