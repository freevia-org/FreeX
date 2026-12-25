using Avalonia.Controls;
using Avalonia;
using Avalonia.Input;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    public event Action<ComplexField>? LegacyFormFieldOptionsRequested;

    internal bool TryRequestLegacyFieldOptions(Point point)
    {
        if (!RestrictEditingPolicy.Allows(RestrictEditingOperationKind.BodyTextEdit)
            || LegacyFormFieldOptionsRequested is null)
            return false;

        var field = LegacyHeaderFooterFieldAt(point) ?? NestedLegacyFieldAt(point)?.Span.Run.ComplexField
            ?? LegacyFieldGlyphAt(point)?.SourceRun?.ComplexField;
        if (field?.FormField is null)
            return false;

        LegacyFormFieldOptionsRequested.Invoke(field);
        return true;
    }

    private readonly record struct LegacyFieldSpan(Run Run, int Start, int End);

    private (NestedCaretStop Stop, LegacyFieldSpan Span)? NestedLegacyFieldAt(Point point)
    {
        var stop = _nestedCaretStops.Where(s => s.Cell.Contains(point)
                && point.Y >= s.Caret.Y && point.Y < s.Caret.Bottom)
            .OrderBy(s => Math.Abs(s.Caret.X - point.X)).FirstOrDefault();
        if (stop is null)
            return null;

        foreach (var span in LegacyFieldSpans(stop.Paragraph, stop.Block, 0, 0, 0))
        {
            var lineStops = _nestedCaretStops.Where(s => s.Block == stop.Block && s.Address == stop.Address
                && Math.Abs(s.Caret.Y - stop.Caret.Y) < 0.5 && s.Offset >= span.Start && s.Offset <= span.End)
                .OrderBy(s => s.Offset).ToList();
            for (var i = 1; i < lineStops.Count; i++)
            {
                var a = lineStops[i - 1].Caret.X;
                var b = lineStops[i].Caret.X;
                if (point.X >= Math.Min(a, b) && point.X < Math.Max(a, b))
                    return (stop, span);
            }
        }
        return null;
    }

    private bool ActivateNestedLegacyField(Point point)
    {
        if (NestedLegacyFieldAt(point) is not { } hit
            || hit.Span.Run.ComplexField?.FormField is not { } field
            || !LegacyFormFieldInteractionPlanner.CanFill(field, RestrictEditingPolicy)
            || field.Kind == LegacyFormFieldKind.Text && !LegacyFormField.IsBlankText(hit.Span.Run.Text))
            return false;

        MoveNestedTo(hit.Stop with { Offset = hit.Span.End }, false);
        _nestedAnchor = hit.Span.Start;
        if (field.Kind == LegacyFormFieldKind.CheckBox
            && LegacyFormFieldInteractionPlanner.ToggleCheckBox(field) is { } toggled)
            ApplyLegacyFieldEdit(hit.Span, toggled.Text, toggled.Field, 0);
        else if (field.Kind == LegacyFormFieldKind.DropDown)
            OpenLegacyFieldMenu(hit.Span, field);
        InvalidateVisual();
        CaretMoved?.Invoke();
        return true;
    }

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
        if (_shapeCaret is not null || SelectedCellRange is not null)
            return false;

        Paragraph? paragraph;
        int block, row, column, index, lo, hi;
        if (_nestedCaret is { } nested)
        {
            if (_nestedBlockAnchor is not null
                || _nestedAnchorParagraph is { } anchorParagraph
                && anchorParagraph != NestedLeaf(nested.Address).ParagraphIndex)
                return false;
            paragraph = ResolveNestedParagraph(nested);
            block = nested.Block;
            row = column = index = 0;
            lo = Math.Min(_nestedAnchor, nested.Offset);
            hi = Math.Max(_nestedAnchor, nested.Offset);
        }
        else if (_hfCaret is { } hf)
        {
            var anchor = _hfSelectionAnchor ?? hf;
            if (!SameHfStory(anchor.Target, hf.Target) || anchor.Target.ParaIdx != hf.Target.ParaIdx)
                return false;
            paragraph = GetHfParagraph(hf.Target);
            block = -1;
            row = column = index = 0;
            lo = Math.Min(anchor.Offset, hf.Offset);
            hi = Math.Max(anchor.Offset, hf.Offset);
        }
        else if (_cellCaret is { } cell)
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
        if (_nestedCaret is { } nested)
        {
            // Form results are editable text even though ordinary complex fields are atomic.
            _nestedCaret = nested with { Offset = offset };
            _nestedAnchor = offset;
            _nestedAnchorParagraph = null;
            _nestedBlockAnchor = null;
        }
        else if (_hfCaret is { } hf)
        {
            _hfCaret = (hf.Target, Math.Clamp(offset, 0, HfParaLength(hf.Target)));
            _hfSelectionAnchor = null;
            Relayout(_laidOutWidth > 0 ? _laidOutWidth : FallbackWidth);
        }
        else if (_cellCaret is { } cell)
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
            if (_nestedCaret is not null)
            {
                TabNestedLegacyField((e.KeyModifiers & KeyModifiers.Shift) == 0);
                return true;
            }
            return false;
        }

        if (field.Kind != LegacyFormFieldKind.DropDown
            || !(e.Key == Key.F4 || e.Key == Key.Down && e.KeyModifiers == KeyModifiers.Alt))
            return false;
        OpenLegacyFieldMenu(span, field);
        return true;
    }

    private void TabNestedLegacyField(bool forward)
    {
        if (_nestedCaret is not { } caret || ResolveNestedTable(caret) is not { } table)
            return;

        var stops = new List<(int Row, int Cell, int Paragraph, LegacyFieldSpan Span)>();
        for (var row = 0; row < table.Rows.Count; row++)
            for (var cell = 0; cell < table.Rows[row].Cells.Count; cell++)
                for (var p = 0; p < table.Rows[row].Cells[cell].Paragraphs.Count; p++)
                    foreach (var span in LegacyFieldSpans(table.Rows[row].Cells[cell].Paragraphs[p], caret.Block, row, cell, p))
                        if (LegacyFormFieldInteractionPlanner.IsTabStop(span.Run.ComplexField?.FormField, RestrictEditingPolicy))
                            stops.Add((row, cell, p, span));
        if (stops.Count == 0)
            return;

        var current = NestedLeaf(caret.Address);
        var index = stops.FindIndex(stop => stop.Row == current.RowIndex && stop.Cell == current.CellIndex
            && stop.Paragraph == current.ParagraphIndex
            && caret.Offset >= stop.Span.Start && caret.Offset <= stop.Span.End);
        var next = index < 0 ? (forward ? 0 : stops.Count - 1)
            : (index + (forward ? 1 : stops.Count - 1)) % stops.Count;
        var target = stops[next];
        var address = WithNestedParagraph(WithNestedCell(caret.Address, target.Row, target.Cell), target.Paragraph);
        var paragraph = table.Rows[target.Row].Cells[target.Cell].Paragraphs[target.Paragraph];
        MoveNestedTo(caret with { Address = address, Paragraph = paragraph, Offset = target.Span.End }, false);
        _nestedAnchor = target.Span.Start;
        InvalidateVisual();
        CaretMoved?.Invoke();
    }

    private bool TabHfLegacyField(bool forward)
    {
        if (_hfCaret is not { } caret || !RestrictEditingPolicy.IsFormFieldEditingOnly
            || ResolveHfStore(caret.Target) is not { } store
            || HeaderFooterDialogPlanner.GetSlot(store, caret.Target.Slot) is not { } story)
            return false;

        var stops = new List<(int Paragraph, int Start, int End)>();
        for (var i = 0; i < story.Paragraphs.Count; i++)
        {
            foreach (var span in LegacyFieldSpans(story.Paragraphs[i], -1, 0, 0, i))
                if (LegacyFormFieldInteractionPlanner.IsTabStop(span.Run.ComplexField?.FormField, RestrictEditingPolicy))
                    stops.Add((i, span.Start, span.End));
            foreach (var span in ContentControlSpans(story.Paragraphs[i]))
                if (ContentControlInteractionPlanner.CanEditExistingContentControl(
                        story.Paragraphs[i].Runs[span.FirstRunIndex], RestrictEditingPolicy))
                    stops.Add((i, span.Start, span.Start + span.Length));
        }
        stops.Sort();
        if (stops.Count == 0)
            return true;
        var ordered = forward ? stops : stops.AsEnumerable().Reverse().ToList();
        var target = ordered.FindIndex(stop => forward
            ? (stop.Paragraph, stop.Start).CompareTo((caret.Target.ParaIdx, caret.Offset)) > 0
            : (stop.Paragraph, stop.End).CompareTo((caret.Target.ParaIdx, caret.Offset)) < 0);
        var stop = ordered[target < 0 ? 0 : target];
        var next = caret.Target with { ParaIdx = stop.Paragraph };
        PlaceCaretInHeaderFooter(next, stop.End);
        _hfSelectionAnchor = (next, stop.Start);
        InvalidateVisual();
        CaretMoved?.Invoke();
        return true;
    }

    internal bool ActivateHfLegacyField(Point point)
    {
        if (LegacyHeaderFooterItemAt(point) is not { Target: { } target, LegacyField: { FormField: { } field } identity } item
            || GetHfParagraph(target) is not { } paragraph
            || paragraph.Runs.FirstOrDefault(run => ReferenceEquals(run.ComplexField, identity)) is not { } run
            || !LegacyFormFieldInteractionPlanner.CanFill(field, RestrictEditingPolicy))
            return false;
        if (field.Kind == LegacyFormFieldKind.Text && !LegacyFormField.IsBlankText(run.Text))
            return false;
        var span = new LegacyFieldSpan(run, item.ModelStartOffset, item.ModelStartOffset + run.Text.Length);
        PlaceCaretInHeaderFooter(target, span.End);
        _hfSelectionAnchor = (target, span.Start);
        if (field.Kind == LegacyFormFieldKind.CheckBox
            && LegacyFormFieldInteractionPlanner.ToggleCheckBox(field) is { } toggled)
            ApplyLegacyFieldEdit(span, toggled.Text, toggled.Field, 0);
        else if (field.Kind == LegacyFormFieldKind.DropDown)
            OpenLegacyFieldMenu(span, field);
        InvalidateVisual();
        CaretMoved?.Invoke();
        return true;
    }

    // Ordinary text hit testing rejects paragraphs containing complex fields. Hit the
    // rendered field glyph itself instead, retaining its physical cell address.
    private PlacedChar? LegacyFieldGlyphAt(Point point)
    {
        foreach (var glyph in _placed)
        {
            if (glyph.Sentinel || glyph.SourceRun?.ComplexField?.FormField is null)
                continue;
            if (_surfacePlan.UsesProjectedPageFlow
                && RenderedPageIndexForPoint(point.X, point.Y)
                    != RenderedPageIndexForPoint(glyph.CellTextRotationCenter?.X ?? glyph.X,
                        glyph.CellTextRotationCenter?.Y ?? glyph.Y))
                continue;
            var p = UnrotateCellTextPoint(point, glyph);
            var top = glyph.Y;
            var bottom = glyph.Y + glyph.LineHeight;
            if (glyph.PaintClip is { } clip)
            {
                top = Math.Max(top, glyph.Y + clip.Top);
                bottom = Math.Min(bottom, glyph.Y + clip.Bottom);
            }
            if (p.X >= glyph.X && p.X < glyph.X + Math.Max(1, glyph.W) && p.Y >= top && p.Y < bottom)
                return glyph;
        }
        return null;
    }

    private bool LeaveLegacyFieldOnPointer(Point point)
    {
        if (_hfCaret is not null || !RestrictEditingPolicy.IsFormFieldEditingOnly
            || !TryGetLegacyField(out var current, out _, out _)
            || current.Run.ComplexField?.FormField is not { Kind: LegacyFormFieldKind.Text } field
            || !LegacyFormFieldInteractionPlanner.CanFill(field, RestrictEditingPolicy)
            || ReferenceEquals(LegacyFieldGlyphAt(point)?.SourceRun, current.Run))
            return false;

        var exit = LegacyFormFieldInteractionPlanner.FormatOnExit(field, current.Run.Text);
        if (!exit.IsValid)
        {
            SetLegacyFieldCaret(current.End);
            return true;
        }
        if (exit.Text != current.Run.Text)
            ApplyLegacyFieldEdit(current, exit.Text, field, exit.Text.Length);
        return false;
    }

    private bool TryActivateLegacyField(Point point)
    {
        if (_hfCaret is not null || _shapeCaret is not null || _nestedCaret is not null
            || LegacyFieldGlyphAt(point) is not { } glyph
            || glyph.SourceRun is not { ComplexField.FormField: { } field } run
            || !LegacyFormFieldInteractionPlanner.CanFill(field, RestrictEditingPolicy))
            return false;

        var paragraph = glyph.IsCell
            ? GetCellParagraph(glyph.Block, glyph.CellRow, glyph.CellCol, glyph.CellParaIdx)
            : _doc.Blocks[glyph.Block] as Paragraph;
        if (paragraph is null)
            return false;
        var span = LegacyFieldSpans(paragraph, glyph.Block, glyph.IsCell ? glyph.CellRow : -1,
            glyph.CellCol, glyph.CellParaIdx).FirstOrDefault(s => ReferenceEquals(s.Run, run));
        if (span.Run is null)
            return false;

        if (glyph.IsCell)
            PlaceCaretInCell(glyph.Block, glyph.CellRow, glyph.CellCol, glyph.CellParaIdx, span.Start);
        else
        {
            _cellCaret = null;
            _cellAnchor = null;
            _caret = new DocPosition(glyph.Block, span.Start);
            _selectionAnchor = _caret;
        }

        if (field.Kind == LegacyFormFieldKind.Text && !LegacyFormField.IsBlankText(run.Text))
        {
            var p = UnrotateCellTextPoint(point, glyph);
            var offset = glyph.IsCell ? glyph.CellParaOffset : glyph.Offset;
            if (p.X > glyph.X + glyph.W / 2)
                offset++;
            SetLegacyFieldCaret(Math.Clamp(offset, span.Start, span.End));
            return true;
        }

        SetLegacyFieldCaret(span.End);
        if (_cellCaret is { } cell)
            _cellAnchor = cell with { Offset = span.Start };
        else
            _selectionAnchor = _caret with { Offset = span.Start };
        if (field.Kind == LegacyFormFieldKind.CheckBox
            && LegacyFormFieldInteractionPlanner.ToggleCheckBox(field) is { } toggled)
            ApplyLegacyFieldEdit(span, toggled.Text, toggled.Field, 0);
        else if (field.Kind == LegacyFormFieldKind.DropDown)
            OpenLegacyFieldMenu(span, field);
        InvalidateVisual();
        CaretMoved?.Invoke();
        return true;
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
