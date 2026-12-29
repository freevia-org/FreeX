using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool TryGetFocusedBodyControl(out ContentControlTarget target, out Run run)
    {
        target = default;
        run = null!;
        if (_hfCaret is not null || _shapeCaret is not null || _nestedCaret is not null || SelectedCellRange is not null)
            return false;
        Paragraph? paragraph;
        int lo, hi;
        if (_cellCaret is { } cell)
        {
            var anchor = _cellAnchor ?? cell;
            if (anchor.TableBlock != cell.TableBlock || anchor.Row != cell.Row
                || anchor.Col != cell.Col || anchor.ParaIdx != cell.ParaIdx)
                return false;
            paragraph = GetCellParagraph(cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx);
            lo = Math.Min(anchor.Offset, cell.Offset);
            hi = Math.Max(anchor.Offset, cell.Offset);
        }
        else
        {
            paragraph = CurrentParagraph();
            var anchor = _selectionAnchor ?? _caret;
            if (anchor.Block != _caret.Block)
                return false;
            lo = Math.Min(anchor.Offset, _caret.Offset);
            hi = Math.Max(anchor.Offset, _caret.Offset);
        }
        if (paragraph is null || !paragraph.Runs.Any(r => r.Control is not null))
            return false;
        foreach (var span in ContentControlCaretSpans(paragraph))
        {
            if (lo < span.Start || hi > span.Start + span.Length
                || lo == hi && lo == span.Start + span.Length)
                continue;
            var candidate = paragraph.Runs[span.FirstRunIndex];
            if (!ContentControlInteractionPlanner.CanEditExistingContentControl(candidate, RestrictEditingPolicy))
                continue;
            target = _cellCaret is { } cellTarget
                ? new ContentControlTarget(cellTarget.TableBlock, span.FirstRunIndex,
                    cellTarget.Row, cellTarget.Col, cellTarget.ParaIdx)
                : new ContentControlTarget(_caret.Block, span.FirstRunIndex);
            run = candidate;
            return true;
        }
        return false;
    }

    private bool OperateFocusedContentControl(bool openMenu)
    {
        if (_nestedCaret is not null)
            return NestedControlAtCaret() is { } nested && OperateNestedControl(nested, openMenu);

        if (_shapeCaret is { } shape)
        {
            var anchor = _shapeSelectionAnchor ?? shape;
            if (anchor.BlockIndex != shape.BlockIndex || anchor.RunIndex != shape.RunIndex
                || anchor.TextParagraphIndex != shape.TextParagraphIndex || anchor.TextRunIndex != shape.TextRunIndex
                || !TryGetShapeTextRun(shape.BlockIndex, shape.RunIndex, shape.TextParagraphIndex, shape.TextRunIndex, out var shapeRun)
                || Math.Min(anchor.Offset, shape.Offset) >= shapeRun.Text.Length)
                return false;

            return shapeRun.Control?.Kind switch
            {
                ContentControlKind.CheckBox when !openMenu =>
                    ApplyShapeTextContentControlInteraction(shape, shapeRun, ContentControlInteractionPlanner.ToggleCheckBox),
                ContentControlKind.DatePicker when openMenu => ShowContentControlCalendar(shapeRun,
                    date => ApplyShapeTextContentControlInteraction(shape, shapeRun,
                        item => ContentControlInteractionPlanner.SelectDate(item, date))),
                ContentControlKind.DropDownList or ContentControlKind.ComboBox when openMenu =>
                    OpenShapeTextContentControlMenu(shape, shapeRun),
                _ => false
            };
        }

        if (_hfCaret is { } caret)
        {
            if (!TryGetHfContentControlAt(out var hit, allowTrailingEdge: true)
                || !ContentControlInteractionPlanner.CanEditExistingContentControl(hit.Source, RestrictEditingPolicy))
                return false;
            var anchor = _hfSelectionAnchor ?? caret;
            if (!SameHfStory(anchor.Target, caret.Target) || anchor.Target.ParaIdx != caret.Target.ParaIdx
                || Math.Min(anchor.Offset, caret.Offset) < hit.ModelStart
                || Math.Max(anchor.Offset, caret.Offset) > hit.ModelStart + hit.Source.Text.Length
                || !openMenu && anchor.Offset == caret.Offset && caret.Offset == hit.ModelStart + hit.Source.Text.Length)
                return false;
            return hit.Source.Control?.Kind switch
            {
                ContentControlKind.CheckBox when !openMenu =>
                    ApplyHfContentControlInteraction(hit, ContentControlInteractionPlanner.ToggleCheckBox),
                ContentControlKind.DatePicker when openMenu => OpenHfContentControlCalendar(hit),
                ContentControlKind.DropDownList or ContentControlKind.ComboBox when openMenu => OpenHfContentControlMenu(hit),
                _ => false
            };
        }

        if (!TryGetFocusedBodyControl(out var target, out var run))
            return false;
        return run.Control?.Kind switch
        {
            ContentControlKind.CheckBox when !openMenu =>
                ApplyContentControlInteraction(target, ContentControlInteractionPlanner.ToggleCheckBox),
            ContentControlKind.DatePicker when openMenu => OpenContentControlCalendar(target, run),
            ContentControlKind.DropDownList or ContentControlKind.ComboBox when openMenu => OpenContentControlMenu(target, run),
            _ => false
        };
    }
}
