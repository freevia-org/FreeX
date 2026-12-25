using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;
using ModelContentControl = FreeW.Core.Model.ContentControl;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool TryToggleProtectedHfCheckBox(string? text)
    {
        if (!IsEditingLocked || text != " " || _hfCaret is not { } caret
            || !TryGetHfContentControlAt(out var hit, allowTrailingEdge: true)
            || hit.Source.Control?.Kind != ContentControlKind.CheckBox)
            return false;
        var anchor = _hfSelectionAnchor ?? caret;
        var end = hit.ModelStart + hit.Source.Text.Length;
        return SameHfStory(anchor.Target, caret.Target) && anchor.Target.ParaIdx == caret.Target.ParaIdx
            && Math.Min(anchor.Offset, caret.Offset) >= hit.ModelStart
            && Math.Max(anchor.Offset, caret.Offset) <= end
            && ApplyHfContentControlInteraction(hit, ContentControlInteractionPlanner.ToggleCheckBox);
    }

    private readonly record struct HfControlTextSpan(
        HfTarget Target, int RunIndex, int RunCount, int Start, int Length,
        ModelContentControl Control, RunFormatting Formatting, int SelectionStart, int SelectionLength);

    private bool TryGetHfControlTextSpan(out HfControlTextSpan field)
    {
        field = default;
        if (_hfCaret is not { } caret || GetHfParagraph(caret.Target) is not { } paragraph)
            return false;
        var anchor = _hfSelectionAnchor ?? caret;
        if (!SameHfStory(anchor.Target, caret.Target) || anchor.Target.ParaIdx != caret.Target.ParaIdx)
            return false;
        var lo = Math.Min(anchor.Offset, caret.Offset);
        var hi = Math.Max(anchor.Offset, caret.Offset);
        foreach (var span in ContentControlSpans(paragraph))
        {
            var run = paragraph.Runs[span.FirstRunIndex];
            if (lo < span.Start || hi > span.Start + span.Length
                || !ContentControlInteractionPlanner.CanEditContentControlText(run, RestrictEditingPolicy))
                continue;
            field = new(caret.Target, span.FirstRunIndex, span.RunCount, span.Start, span.Length,
                run.Control!, run.Formatting, lo - span.Start, hi - lo);
            return true;
        }
        return false;
    }

    private void ReplaceHfControlSpan(HfControlTextSpan field, IReadOnlyList<Run> replacement, int offset)
    {
        _bus.Execute(new ReplaceHeaderFooterContentControlRunSpanCommand(
            field.Target.SectionIndex, field.Target.UseFinalSectionStore,
            HeaderFooterDialogPlanner.CommandSlotIndexFor(field.Target.Slot), field.Target.ParaIdx,
            field.RunIndex, field.RunCount, replacement));
        _hfCaret = (field.Target, field.Start + Math.Clamp(offset, 0, replacement.Sum(run => run.Text.Length)));
        _hfSelectionAnchor = null;
        Relayout(_laidOutWidth > 0 ? _laidOutWidth : FallbackWidth);
        InvalidateVisual();
        CaretMoved?.Invoke();
    }

    private bool EditProtectedHfControl(string? text, bool backward = false, bool delete = false)
    {
        if (!IsEditingLocked || !TryGetHfControlTextSpan(out var field)
            || GetHfParagraph(field.Target) is not { } paragraph)
            return false;

        var source = new Paragraph();
        source.Runs.AddRange(paragraph.Runs.GetRange(field.RunIndex, field.RunCount)
            .Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)));
        var cells = ParaCells(source);
        var caret = new ContentControlTextCaret(default, field.RunCount, field.Control, field.Formatting,
            field.Start, field.Length, field.SelectionStart, field.SelectionLength);
        var at = field.SelectionStart;
        var length = field.SelectionLength;
        if (delete && length == 0)
        {
            if (backward && at > 0) { at--; length = 1; }
            else if (!backward && at < cells.Count) length = 1;
            else return true;
        }
        if (length > 0)
            at = DeleteContentControlCells(caret, cells, at, length);
        if (!delete && !string.IsNullOrEmpty(text))
        {
            var inserted = TypedContentControlCells(caret, text, cells, at);
            cells.InsertRange(at, inserted);
            at += inserted.Count;
        }
        var control = field.Control;
        if (control.WordMetadata is { ShowingPlaceholder: true } metadata)
        {
            var cleared = control with { WordMetadata = metadata with { ShowingPlaceholder = false } };
            for (var i = 0; i < cells.Count; i++)
                cells[i] = cells[i] with { Control = cleared };
            control = cleared;
        }
        var rebuilt = new Paragraph();
        SetRuns(rebuilt, cells);
        if (rebuilt.Runs.Count == 0)
            rebuilt.Runs.Add(new Run(string.Empty, field.Formatting) { Control = control });
        ReplaceHfControlSpan(field, rebuilt.Runs, at);
        return true;
    }
}
