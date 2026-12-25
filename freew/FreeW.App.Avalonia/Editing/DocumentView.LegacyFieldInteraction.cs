using Avalonia.Controls;
using Avalonia;
using Avalonia.Input;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private readonly record struct LegacyFieldSpan(Run Run, int Start, int End);

    private IEnumerable<LegacyFieldSpan> LegacyFieldSpans(
        Paragraph paragraph, int block, int row, int column, int paragraphIndex)
    {
        var offset = 0;
        foreach (var run in paragraph.Runs)
        {
            var start = offset;
            offset += run.Text.Length;
            if (run.ComplexField?.FormField is null)
                continue;

            if (row < 0 && paragraph.Runs.Any(r => r.Image is not null || r.Equation is not null
                || r.FieldKind != RunFieldKind.None || r.ComplexField is { FormField: null }
                || r.FootnoteId is not null || r.EndnoteId is not null || IsFloatingDrawingRun(r)))
            {
                // Rendered field values can differ from their stored text. Use the same
                // caret space as the placed glyphs rather than shifting adjacent text.
                if (_laidOutWidth < 0)
                    Relayout(FallbackWidth);
                var glyphs = _placed.Where(p => !p.Sentinel && !p.IsCell && p.Block == block
                    && ReferenceEquals(p.SourceRun, run)).ToList();
                if (glyphs.Count == 0)
                    continue;
                start = glyphs.Min(p => p.Offset);
                yield return new LegacyFieldSpan(run, start, glyphs.Max(p => p.Offset) + 1);
            }
            else
                yield return new LegacyFieldSpan(run, start, offset);
        }
    }

    private bool TryGetLegacyField(out LegacyFieldSpan span, out int start, out int length)
    {
        span = default;
        start = length = 0;
        if (_shapeCaret is not null || _hfCaret is not null || _nestedCaret is not null || SelectedCellRange is not null)
            return false;

        Paragraph? paragraph;
        int block, row, column, index, lo, hi;
        if (_cellCaret is { } cell)
        {
            var anchor = _cellAnchor ?? cell;
            if (anchor.TableBlock != cell.TableBlock || anchor.Row != cell.Row
                || anchor.Col != cell.Col || anchor.ParaIdx != cell.ParaIdx)
                return false;
            (block, row, column, index) = (cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx);
            paragraph = GetCellParagraph(block, row, column, index);
            lo = Math.Min(anchor.Offset, cell.Offset);
            hi = Math.Max(anchor.Offset, cell.Offset);
        }
        else
        {
            block = _caret.Block;
            row = column = index = -1;
            paragraph = CurrentParagraph();
            lo = hi = _caret.Offset;
            if (NormalizedSelection() is { } selection)
            {
                if (selection.Start.Block != block || selection.End.Block != block)
                    return false;
                lo = selection.Start.Offset;
                hi = selection.End.Offset;
            }
        }

        if (paragraph is null)
            return false;
        foreach (var candidate in LegacyFieldSpans(paragraph, block, row, column, index))
        {
            if (lo < candidate.Start || hi > candidate.End)
                continue;
            span = candidate;
            start = lo - candidate.Start;
            length = hi - lo;
            return true;
        }
        return false;
    }

    private bool CanFillLegacyFieldAtCaret() =>
        TryGetLegacyField(out var span, out _, out _)
        && LegacyFormFieldInteractionPlanner.CanFill(span.Run.ComplexField?.FormField, RestrictEditingPolicy);

    private void SetLegacyFieldCaret(int offset)
    {
        if (_cellCaret is { } cell)
            PlaceCaretInCell(cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx, offset);
        else
        {
            _caret = _caret with { Offset = offset };
            _selectionAnchor = _caret;
        }
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
    }

    private void ApplyLegacyFieldEdit(LegacyFieldSpan span, string text, LegacyFormField field, int offset)
    {
        var command = new SetLegacyFormFieldCommand(span.Run.ComplexField!, text, field);
        _bus.Execute(command);
        SetLegacyFieldCaret(span.Start + Math.Clamp(offset, 0, text.Length));
    }

    private bool TryInsertLegacyFieldText(string text)
    {
        if (!TryGetLegacyField(out var span, out var start, out var length))
            return false;
        var field = span.Run.ComplexField!.FormField!;
        if (!LegacyFormFieldInteractionPlanner.CanFill(field, RestrictEditingPolicy))
            return true;
        if (field.Kind == LegacyFormFieldKind.CheckBox && text == " ")
        {
            if (LegacyFormFieldInteractionPlanner.ToggleCheckBox(field) is { } toggled)
                ApplyLegacyFieldEdit(span, toggled.Text, toggled.Field, 0);
        }
        else if (LegacyFormFieldInteractionPlanner.ApplyTypedText(field, span.Run.Text, start, length, text) is { } edit)
            ApplyLegacyFieldEdit(span, edit.Text, field, edit.CaretOffset);
        return true;
    }

    private bool TryDeleteLegacyFieldText(bool backward)
    {
        if (!TryGetLegacyField(out var span, out var start, out var length))
            return false;
        var field = span.Run.ComplexField!.FormField!;
        if (LegacyFormFieldInteractionPlanner.CanFill(field, RestrictEditingPolicy)
            && LegacyFormFieldInteractionPlanner.ApplyDeletion(field, span.Run.Text, start, length, backward) is { } edit)
            ApplyLegacyFieldEdit(span, edit.Text, field, edit.CaretOffset);
        return true;
    }

    private bool TryHandleLegacyFieldKey(KeyEventArgs e, DocumentEditorInputPlan input)
    {
        if (!TryGetLegacyField(out var span, out _, out _))
            return false;
        var field = span.Run.ComplexField!.FormField!;
        if (!LegacyFormFieldInteractionPlanner.CanFill(field, RestrictEditingPolicy))
            return false;

        if (input.Intent == DocumentEditorInputIntent.NavigateTab && RestrictEditingPolicy.IsFormFieldEditingOnly)
        {
            var exit = LegacyFormFieldInteractionPlanner.FormatOnExit(field, span.Run.Text);
            if (!exit.IsValid)
                return true;
            if (exit.Text != span.Run.Text)
                ApplyLegacyFieldEdit(span, exit.Text, field, exit.Text.Length);
            return false;
        }

        if (field.Kind != LegacyFormFieldKind.DropDown
            || !(e.Key == Key.F4 || e.Key == Key.Down && e.KeyModifiers == KeyModifiers.Alt))
            return false;
        OpenLegacyFieldMenu(span, field);
        return true;
    }

    private bool TryActivateLegacyField(Point point)
    {
        if (_hfCaret is not null || _shapeCaret is not null || _nestedCaret is not null
            || !TryHitTest(point, out var position) || position.Block < 0
            || position.Block >= _doc.Blocks.Count || _doc.Blocks[position.Block] is not Paragraph paragraph)
            return false;
        foreach (var span in LegacyFieldSpans(paragraph, position.Block, -1, -1, -1))
        {
            if (position.Offset < span.Start || position.Offset >= span.End
                || span.Run.ComplexField?.FormField is not { } field
                || !LegacyFormFieldInteractionPlanner.CanFill(field, RestrictEditingPolicy))
                continue;
            if (field.Kind == LegacyFormFieldKind.Text && !LegacyFormField.IsBlankText(span.Run.Text))
                return false;
            _cellCaret = null;
            _cellAnchor = null;
            _caret = position with { Offset = span.End };
            _selectionAnchor = _caret with { Offset = span.Start };
            InvalidateVisual();
            CaretMoved?.Invoke();
            if (field.Kind == LegacyFormFieldKind.CheckBox
                && LegacyFormFieldInteractionPlanner.ToggleCheckBox(field) is { } toggled)
                ApplyLegacyFieldEdit(span, toggled.Text, toggled.Field, 0);
            else if (field.Kind == LegacyFormFieldKind.DropDown)
                OpenLegacyFieldMenu(span, field);
            return true;
        }
        return false;
    }

    private void OpenLegacyFieldMenu(LegacyFieldSpan span, LegacyFormField field)
    {
        var menu = new ContextMenu();
        for (var i = 0; i < field.DropDownEntries.Count; i++)
        {
            var index = i;
            var item = new MenuItem { Header = field.DropDownEntries[i], IsChecked = i == field.SelectedIndex };
            item.Click += (_, _) =>
            {
                if (LegacyFormFieldInteractionPlanner.SelectDropDownEntry(field, index) is { } picked)
                    ApplyLegacyFieldEdit(span, picked.Text, picked.Field, 0);
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count > 0)
            OpenContextMenu(menu);
    }
}
