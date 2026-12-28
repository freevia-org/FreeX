using System.Globalization;
using Avalonia;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private DocumentTextInputClient? _textInputClient;
    private string? _imePreedit;
    private int? _imeCursor;
    private bool _settingImeSelection;

    private void InitializeTextInputMethod()
    {
        _textInputClient = new DocumentTextInputClient(this);
        TextInputMethodClientRequested += (_, e) =>
        {
            if (!IsEditingLocked || CanEditContentControlTextAtCaret() || CanFillLegacyFieldAtCaret())
                e.Client = _textInputClient;
        };
        CaretMoved += OnImePositionChanged;
        DocumentChanged += OnImePositionChanged;
        LayoutUpdated += (_, _) => _textInputClient?.NotifyCursorChanged();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        EndTypingUndoGroup();
        base.OnLostFocus(e);
        ResetImePreedit();
    }

    private void OnImePositionChanged()
    {
        if (!_settingImeSelection)
            ResetImePreedit();
        _textInputClient?.NotifyPositionChanged();
    }

    private void ResetImePreedit()
    {
        if (_imePreedit is null)
            return;
        ClearImePreedit();
        _textInputClient?.Reset();
    }

    private void ClearImePreedit()
    {
        if (_imePreedit is null)
            return;
        _imePreedit = null;
        _imeCursor = null;
        InvalidateVisual();
        _textInputClient?.NotifyCursorChanged();
    }

    private void SetImePreedit(string? text, int? cursor)
    {
        _imePreedit = string.IsNullOrEmpty(text) ? null : text;
        _imeCursor = _imePreedit is null ? null : Math.Clamp(cursor ?? _imePreedit.Length, 0, _imePreedit.Length);
        InvalidateVisual();
        _textInputClient?.NotifyCursorChanged();
    }

    private bool TryGetImeContext(out string text, out TextSelection selection)
    {
        text = string.Empty;
        selection = default;
        if (SelectedCellRange is not null)
            return false;

        // A protected form can still contain an editable field. Never disclose the surrounding
        // protected paragraph to the input method; its offsets are local to the field instead.
        if (IsEditingLocked)
        {
            if (TryGetHfControlTextSpan(out var hfField) && GetHfParagraph(hfField.Target) is { } hfParagraph)
            {
                text = string.Concat(hfParagraph.Runs.GetRange(hfField.RunIndex, hfField.RunCount).Select(run => run.Text));
                selection = new TextSelection(Math.Clamp(hfField.SelectionStart, 0, text.Length),
                    Math.Clamp(hfField.SelectionStart + hfField.SelectionLength, 0, text.Length));
                return true;
            }
            if (TryGetLegacyField(out var legacy, out var start, out var length)
                && legacy.Run.ComplexField?.FormField is { Kind: LegacyFormFieldKind.Text } form
                && FreeW.App.Presentation.DocumentView.LegacyFormFieldInteractionPlanner.CanFill(form, RestrictEditingPolicy))
            {
                text = legacy.Run.Text;
                selection = new TextSelection(Math.Clamp(start, 0, text.Length), Math.Clamp(start + length, 0, text.Length));
                return true;
            }
            if (!TryResolveContentControlTextCaret(out var field) || !TryGetContentControlSpanRuns(field, out var runs))
                return false;
            text = string.Concat(runs.Select(run => run.Text));
            selection = new TextSelection(Math.Clamp(field.Start, 0, text.Length),
                Math.Clamp(field.Start + field.Length, 0, text.Length));
            return true;
        }

        Paragraph? paragraph;
        int anchor, caret;
        if (_hfCaret is { } hf)
        {
            if (TryGetStoryImeParagraphs(out var parts, out var first, out var last))
            {
                text = string.Join("\n", parts.Select(part => part.Text));
                selection = new TextSelection(BodyImeOffset(parts, first), BodyImeOffset(parts, last));
                return true;
            }
            var start = _hfSelectionAnchor ?? hf;
            if (!SameHfStory(start.Target, hf.Target) || start.Target.ParaIdx != hf.Target.ParaIdx
                || !HfTypingIsAllowed(hf.Target, hf.Offset))
                return false;
            paragraph = GetHfParagraph(hf.Target);
            anchor = start.Offset;
            caret = hf.Offset;
        }
        else if (_nestedCaret is { } nested)
        {
            if (TryGetTableImeParagraphs(out var parts, out var first, out var last))
            {
                text = string.Join("\n", parts.Select(part => part.Text));
                selection = new TextSelection(BodyImeOffset(parts, first), BodyImeOffset(parts, last));
                return true;
            }
            if (_nestedBlockAnchor is not null
                || (_nestedAnchorParagraph is { } index && index != NestedLeaf(nested.Address).ParagraphIndex))
                return false;
            paragraph = ResolveNestedParagraph(nested);
            if (paragraph is null || !IsEditableCellParagraph(paragraph))
                return false;
            anchor = _nestedAnchor;
            caret = nested.Offset;
        }
        else if (_shapeCaret is { } shape)
        {
            if (TryGetStoryImeParagraphs(out var parts, out var first, out var last))
            {
                text = string.Join("\n", parts.Select(part => part.Text));
                selection = new TextSelection(BodyImeOffset(parts, first), BodyImeOffset(parts, last));
                return true;
            }
            var start = _shapeSelectionAnchor ?? shape;
            if (start.BlockIndex != shape.BlockIndex || start.RunIndex != shape.RunIndex
                || start.TextParagraphIndex != shape.TextParagraphIndex
                || !TryGetShapeImeParagraph(shape, out _, out var shapeParagraph)
                || start.TextRunIndex < 0 || start.TextRunIndex >= shapeParagraph.Runs.Count
                || shape.TextRunIndex < 0 || shape.TextRunIndex >= shapeParagraph.Runs.Count)
                return false;
            text = shapeParagraph.PlainText;
            selection = new TextSelection(ShapeImeOffset(shapeParagraph, start.TextRunIndex, start.Offset),
                ShapeImeOffset(shapeParagraph, shape.TextRunIndex, shape.Offset));
            return true;
        }
        else if (_cellCaret is { } cell)
        {
            if (TryGetTableImeParagraphs(out var parts, out var first, out var last))
            {
                text = string.Join("\n", parts.Select(part => part.Text));
                selection = new TextSelection(BodyImeOffset(parts, first), BodyImeOffset(parts, last));
                return true;
            }
            paragraph = _cellCaretParagraph;
            var start = _cellAnchor ?? cell;
            if (start.TableBlock != cell.TableBlock || start.Row != cell.Row || start.Col != cell.Col
                || start.ParaIdx != cell.ParaIdx)
                return false;
            anchor = start.Offset;
            caret = cell.Offset;
        }
        else
        {
            paragraph = CurrentParagraph();
            var start = _selectionAnchor ?? _caret;
            if (start.Block != _caret.Block)
            {
                if (!TryGetBodyImeParagraphs(start, _caret, out var parts))
                    return false;
                text = string.Join("\n", parts.Select(part => part.Text));
                selection = new TextSelection(BodyImeOffset(parts, start), BodyImeOffset(parts, _caret));
                return true;
            }
            anchor = start.Offset;
            caret = _caret.Offset;
        }

        if (paragraph is null || (_hfCaret is null && (_cellCaret is not null || _nestedCaret is not null
            ? !IsEditableCellParagraph(paragraph) : !IsEditable(paragraph))))
            return false;
        text = new string(ParaCells(paragraph).Select(c => c.Ch).ToArray());
        selection = new TextSelection(Math.Clamp(anchor, 0, text.Length), Math.Clamp(caret, 0, text.Length));
        return true;
    }

    private bool TryGetStoryImeParagraphs(out List<(int Block, string Text)> parts,
        out DocPosition anchor, out DocPosition caret)
    {
        parts = [];
        anchor = caret = default;
        if (IsEditingLocked) return false;
        if (_hfCaret is { } hf && _hfSelectionAnchor is { } hfAnchor
            && SameHfStory(hfAnchor.Target, hf.Target) && hfAnchor.Target.ParaIdx != hf.Target.ParaIdx
            && ResolveHfStore(hf.Target) is { } store
            && HeaderFooterDialogPlanner.GetSlot(store, hf.Target.Slot) is { } story)
        {
            anchor = new DocPosition(hfAnchor.Target.ParaIdx, hfAnchor.Offset);
            caret = new DocPosition(hf.Target.ParaIdx, hf.Offset);
            var lo = Math.Min(anchor.Block, caret.Block);
            var hi = Math.Max(anchor.Block, caret.Block);
            if (lo < 0 || hi >= story.Paragraphs.Count) return false;
            for (var i = lo; i <= hi; i++)
            {
                var paragraph = story.Paragraphs[i];
                var target = hf.Target with { ParaIdx = i };
                if (HasLockedContentControl(paragraph) || !HfEditIsAllowed(target, 0, HfParaLength(target)))
                    return false;
                parts.Add((i, new string(ParaCells(paragraph).Select(c => c.Ch).ToArray())));
            }
            return true;
        }
        if (_shapeCaret is not { } shape || _shapeSelectionAnchor is not { } shapeAnchor
            || shape.BlockIndex != shapeAnchor.BlockIndex || shape.RunIndex != shapeAnchor.RunIndex
            || shape.TextParagraphIndex == shapeAnchor.TextParagraphIndex
            || !TryGetShapeTextTarget(shape.BlockIndex, shape.RunIndex, _activeShapeTextChildPath, out _, out var targetShape))
            return false;
        var firstIndex = Math.Min(shape.TextParagraphIndex, shapeAnchor.TextParagraphIndex);
        var lastIndex = Math.Max(shape.TextParagraphIndex, shapeAnchor.TextParagraphIndex);
        if (firstIndex < 0 || lastIndex >= targetShape.TextParagraphs.Count) return false;
        for (var i = firstIndex; i <= lastIndex; i++)
        {
            var position = ShapeTextPositionAtOffset(targetShape, shape.BlockIndex, shape.RunIndex, i, 0);
            if (!TryGetShapeImeParagraph(position, out _, out var paragraph)) return false;
            parts.Add((i, paragraph.PlainText));
        }
        var anchorParagraph = targetShape.TextParagraphs[shapeAnchor.TextParagraphIndex];
        var caretParagraph = targetShape.TextParagraphs[shape.TextParagraphIndex];
        if (shapeAnchor.TextRunIndex < 0 || shapeAnchor.TextRunIndex >= anchorParagraph.Runs.Count
            || shape.TextRunIndex < 0 || shape.TextRunIndex >= caretParagraph.Runs.Count) return false;
        anchor = new DocPosition(shapeAnchor.TextParagraphIndex,
            ShapeImeOffset(anchorParagraph, shapeAnchor.TextRunIndex, shapeAnchor.Offset));
        caret = new DocPosition(shape.TextParagraphIndex, ShapeImeOffset(caretParagraph, shape.TextRunIndex, shape.Offset));
        return true;
    }

    private bool TryGetTableImeParagraphs(out List<(int Block, string Text)> parts,
        out DocPosition anchor, out DocPosition caret)
    {
        parts = [];
        anchor = caret = default;
        TableCell? cell;
        if (_nestedCaret is { } nested && _nestedBlockAnchor is null
            && ResolveNestedTable(nested) is { } table)
        {
            var leaf = NestedLeaf(nested.Address);
            var index = _nestedAnchorParagraph ?? leaf.ParagraphIndex;
            cell = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex];
            if (index == leaf.ParagraphIndex || index < 0 || index >= cell.Paragraphs.Count) return false;
            var start = nested with { Address = WithNestedParagraph(nested.Address, index),
                Paragraph = cell.Paragraphs[index], Offset = _nestedAnchor };
            if (!CanSelectNestedParagraphs(start, nested)) return false;
            anchor = new DocPosition(index, _nestedAnchor);
            caret = new DocPosition(leaf.ParagraphIndex, nested.Offset);
        }
        else if (_cellCaret is { } current && _cellAnchor is { } start
            && start.TableBlock == current.TableBlock && start.Row == current.Row && start.Col == current.Col
            && start.ParaIdx != current.ParaIdx)
        {
            cell = GetCellModel(current.TableBlock, current.Row, current.Col);
            anchor = new DocPosition(start.ParaIdx, start.Offset);
            caret = new DocPosition(current.ParaIdx, current.Offset);
        }
        else return false;

        var lo = Math.Min(anchor.Block, caret.Block);
        var hi = Math.Max(anchor.Block, caret.Block);
        if (cell is null || lo < 0 || hi >= cell.Paragraphs.Count
            || cell.NestedTableParagraphOffsets.Any(offset => offset > lo && offset <= hi))
            return false;
        for (var i = lo; i <= hi; i++)
        {
            var paragraph = cell.Paragraphs[i];
            if (!IsEditableCellParagraph(paragraph) || HasLockedContentControl(paragraph))
                return false;
            parts.Add((i, new string(ParaCells(paragraph).Select(c => c.Ch).ToArray())));
        }
        return true;
    }

    private bool TryGetBodyImeParagraphs(DocPosition first, DocPosition last, out List<(int Block, string Text)> parts)
    {
        parts = [];
        for (var block = Math.Min(first.Block, last.Block); block <= Math.Max(first.Block, last.Block); block++)
        {
            if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Paragraph paragraph
                || !IsEditable(paragraph) || HasLockedContentControl(paragraph))
                return false;
            parts.Add((block, new string(ParaCells(paragraph).Select(c => c.Ch).ToArray())));
        }
        return true;
    }

    private static int BodyImeOffset(List<(int Block, string Text)> parts, DocPosition position)
    {
        var offset = 0;
        foreach (var part in parts)
        {
            if (part.Block == position.Block)
                return offset + Math.Clamp(position.Offset, 0, part.Text.Length);
            offset += part.Text.Length + 1;
        }
        return offset;
    }

    private static DocPosition BodyImePosition(List<(int Block, string Text)> parts, int offset)
    {
        foreach (var part in parts)
        {
            if (offset <= part.Text.Length)
                return new DocPosition(part.Block, Math.Max(0, offset));
            offset -= part.Text.Length + 1;
        }
        var last = parts[^1];
        return new DocPosition(last.Block, last.Text.Length);
    }

    private bool TryGetShapeImeParagraph(
        (int BlockIndex, int RunIndex, int TextParagraphIndex, int TextRunIndex, int Offset) caret,
        out Shape shape, out Paragraph paragraph)
    {
        paragraph = null!;
        if (!TryGetShapeTextTarget(caret.BlockIndex, caret.RunIndex, _activeShapeTextChildPath, out _, out shape)
            || caret.TextParagraphIndex < 0 || caret.TextParagraphIndex >= shape.TextParagraphs.Count)
            return false;
        paragraph = shape.TextParagraphs[caret.TextParagraphIndex];
        return paragraph.Runs.Count > 0 && paragraph.Runs.All(run => IsShapeTextRunEditable(run)
            && run.FieldKind == RunFieldKind.None && run.ComplexField is null && run.Image is null
            && run.Shape is null);
    }

    private static int ShapeImeOffset(Paragraph paragraph, int runIndex, int offset) =>
        paragraph.Runs.Take(runIndex).Sum(run => run.Text.Length)
        + Math.Clamp(offset, 0, paragraph.Runs[runIndex].Text.Length);

    private void SetImeSelection(TextSelection selection)
    {
        if (!TryGetImeContext(out var text, out _))
            return;
        var anchor = Math.Clamp(selection.Start, 0, text.Length);
        var caret = Math.Clamp(selection.End, 0, text.Length);
        if (IsEditingLocked && TryGetHfControlTextSpan(out var hfField))
        {
            anchor += hfField.Start;
            caret += hfField.Start;
        }
        else if (IsEditingLocked && TryGetLegacyField(out var legacy, out _, out _))
        {
            anchor += legacy.Start;
            caret += legacy.Start;
        }
        else if (IsEditingLocked && TryResolveContentControlTextCaret(out var field))
        {
            anchor += field.SpanStart;
            caret += field.SpanStart;
        }
        _settingImeSelection = true;
        try
        {
            if (TryGetStoryImeParagraphs(out var storyParts, out _, out _))
            {
                var start = BodyImePosition(storyParts, anchor);
                var end = BodyImePosition(storyParts, caret);
                if (_hfCaret is { } storyHf)
                {
                    _hfSelectionAnchor = (storyHf.Target with { ParaIdx = start.Block }, start.Offset);
                    _hfCaret = (storyHf.Target with { ParaIdx = end.Block }, end.Offset);
                }
                else if (_shapeCaret is { } storyShape
                    && TryGetShapeTextTarget(storyShape.BlockIndex, storyShape.RunIndex, _activeShapeTextChildPath, out _, out var target))
                {
                    _shapeSelectionAnchor = ShapeTextPositionAtOffset(target, storyShape.BlockIndex, storyShape.RunIndex, start.Block, start.Offset);
                    _shapeCaret = ShapeTextPositionAtOffset(target, storyShape.BlockIndex, storyShape.RunIndex, end.Block, end.Offset);
                }
            }
            else if (TryGetTableImeParagraphs(out var parts, out _, out _))
            {
                var start = BodyImePosition(parts, anchor);
                var end = BodyImePosition(parts, caret);
                if (_nestedCaret is { } nested)
                {
                    var leaf = NestedLeaf(nested.Address);
                    var table = ResolveNestedTable(nested)!;
                    var paragraph = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex].Paragraphs[end.Block];
                    var next = nested with { Address = WithNestedParagraph(nested.Address, end.Block),
                        Paragraph = paragraph, Offset = end.Offset };
                    _nestedCaret = FindNestedCaretStop(next) ?? next;
                    _nestedAnchorParagraph = start.Block;
                    _nestedAnchor = start.Offset;
                    _nestedPreferredX = null;
                }
                else if (_cellCaret is { } cell)
                {
                    _cellCaret = cell with { ParaIdx = end.Block, Offset = end.Offset };
                    _cellAnchor = cell with { ParaIdx = start.Block, Offset = start.Offset };
                }
            }
            else if (_hfCaret is { } hf)
            {
                _hfSelectionAnchor = (hf.Target, anchor);
                _hfCaret = (hf.Target, caret);
            }
            else if (_nestedCaret is { } nested)
            {
                var next = nested with { Offset = caret };
                _nestedCaret = FindNestedCaretStop(next) ?? next;
                _nestedAnchor = anchor;
                _nestedAnchorParagraph = NestedLeaf(nested.Address).ParagraphIndex;
                _nestedPreferredX = null;
            }
            else if (_shapeCaret is { } shape)
            {
                if (!TryGetShapeImeParagraph(shape, out var target, out _))
                    return;
                _shapeSelectionAnchor = ShapeTextPositionAtOffset(target, shape.BlockIndex, shape.RunIndex, shape.TextParagraphIndex, anchor);
                _shapeCaret = ShapeTextPositionAtOffset(target, shape.BlockIndex, shape.RunIndex, shape.TextParagraphIndex, caret);
            }
            else if (_cellCaret is { } cell)
            {
                _cellCaret = cell with { Offset = caret };
                _cellAnchor = cell with { Offset = anchor };
            }
            else
            {
                var previousAnchor = _selectionAnchor ?? _caret;
                if (previousAnchor.Block != _caret.Block && TryGetBodyImeParagraphs(previousAnchor, _caret, out var bodyParts))
                {
                    _caret = BodyImePosition(bodyParts, caret);
                    _selectionAnchor = BodyImePosition(bodyParts, anchor);
                }
                else
                {
                    _caret = _caret with { Offset = caret };
                    _selectionAnchor = _caret with { Offset = anchor };
                }
            }
            CaretMoved?.Invoke();
            InvalidateVisual();
        }
        finally
        {
            _settingImeSelection = false;
        }
    }

    private bool TryGetImeAnchor(out Rect rect)
    {
        if (_hfCaret is not null)
            return TryGetHfCaretRect(out rect);
        if (_shapeCaret is not null)
        {
            if (TryGetActiveShapeCaretStop(out var stop))
            {
                rect = new Rect(stop.X, stop.Y, 1.5, stop.Height);
                return true;
            }
            rect = default;
            return false;
        }
        if (_nestedCaret is not null)
            return TryGetCaretRect(out rect);

        if (TryGetImeContext(out _, out var selection) && selection.Start != selection.End)
        {
            var offset = Math.Min(selection.Start, selection.End);
            var bodyBlock = _caret.Block;
            if (!IsEditingLocked && _cellCaret is null && _selectionAnchor is { } anchor
                && anchor.Block != _caret.Block)
            {
                var start = anchor.Block < _caret.Block ? anchor : _caret;
                bodyBlock = start.Block;
                offset = start.Offset;
            }
            if (IsEditingLocked && TryGetLegacyField(out var legacy, out _, out _))
                offset += legacy.Start;
            else if (IsEditingLocked && TryResolveContentControlTextCaret(out var field))
                offset += field.SpanStart;
            foreach (var pc in _placed)
            {
                var match = _cellCaret is { } cell
                    ? pc.Block == cell.TableBlock && pc.CellRow == cell.Row && pc.CellCol == cell.Col
                        && pc.CellParaIdx == cell.ParaIdx && pc.CellParaOffset == offset
                    : pc.Block == bodyBlock && !pc.IsCell && pc.Offset == offset;
                if (match)
                {
                    rect = new Rect(pc.CaretX, pc.Y, 1.5, pc.LineHeight);
                    return true;
                }
            }
        }
        return TryGetCaretRect(out rect);
    }

    private Rect ImeCursorRectangle()
    {
        if (!TryGetImeAnchor(out var rect))
            return default;
        if (_imePreedit is not null)
        {
            var composition = LayoutImePreedit();
            rect = new Rect(rect.X + composition.CaretX - composition.StartX, rect.Y, rect.Width, rect.Height);
        }
        if (_shapeCaret is { } caret)
        {
            var shape = _floatingShapes.Concat(_inlineShapes).FirstOrDefault(s =>
                s.BlockIndex == caret.BlockIndex && s.RunIndex == caret.RunIndex
                && ShapeChildPathsEqual(s.ChildPath, _activeShapeTextChildPath));
            if (shape is not null)
            {
                var center = new Point(shape.Rect.X + shape.Rect.Width / 2, shape.Rect.Y + shape.Rect.Height / 2);
                var matrix = Matrix.Identity;
                if (shape.TextDirection is ShapeTextDirection.Rotate90 or ShapeTextDirection.Rotate270)
                {
                    var angle = shape.TextDirection == ShapeTextDirection.Rotate90 ? Math.PI / 2 : -Math.PI / 2;
                    matrix *= Matrix.CreateTranslation(-center.X, -center.Y)
                        * Matrix.CreateRotation(angle) * Matrix.CreateTranslation(center.X, center.Y);
                }
                var outer = Matrix.CreateTranslation(-center.X, -center.Y);
                if (shape.FlipH) outer *= new Matrix(-1, 0, 0, 1, 0, 0);
                if (shape.FlipV) outer *= new Matrix(1, 0, 0, -1, 0, 0);
                if (shape.RotationAngle != 0) outer *= Matrix.CreateRotation(shape.RotationAngle * Math.PI / 180);
                outer *= Matrix.CreateTranslation(center.X, center.Y);
                rect = rect.TransformToAABB(matrix * outer);
            }
        }
        return rect;
    }

    private void DrawImePreedit(DrawingContext context)
    {
        if (!IsFocused || _imePreedit is null || _shapeCaret is not null || !TryGetImeAnchor(out var rect))
            return;
        DrawImePreeditAt(context, rect);
    }

    private void DrawImePreeditAt(DrawingContext context, Rect rect)
    {
        if (_imePreedit is null)
            return;
        var composition = LayoutImePreedit();
        var origin = new Point(rect.X - composition.StartX, rect.Y);
        var bounds = composition.Layout.TextLines[0].GetTextBounds(0, _imePreedit.Length);
        foreach (var bound in bounds)
        {
            var box = bound.Rectangle;
            context.FillRectangle(Brushes.White, new Rect(origin.X + box.X, origin.Y + box.Y,
                box.Width, Math.Max(rect.Height, box.Height)));
        }
        composition.Layout.Draw(context, origin);
        foreach (var bound in bounds)
        {
            var box = bound.Rectangle;
            context.DrawLine(new Pen(Brushes.Black, 1), new Point(origin.X + box.X, origin.Y + box.Bottom),
                new Point(origin.X + box.Right, origin.Y + box.Bottom));
        }
        context.FillRectangle(Brushes.Black, new Rect(origin.X + composition.CaretX, rect.Y, 1,
            composition.Layout.TextLines[0].Height));
    }

    private (TextLayout Layout, double StartX, double CaretX) LayoutImePreedit()
    {
        var text = _imePreedit!;
        var (run, paragraph) = GetCaretFormatting();
        var format = LayoutMetricFormatting(run);
        var face = new Typeface(format.FontFamily is { Length: > 0 } family ? new FontFamily(family) : FontFamily.Default,
            format.Italic ? FontStyle.Italic : FontStyle.Normal, format.Bold ? FontWeight.Bold : FontWeight.Normal);
        var layout = new TextLayout(text, face, FontSizePx(format), BrushFor(format.ColorHex),
            global::Avalonia.Media.TextAlignment.Left, TextWrapping.NoWrap, TextTrimming.None, null,
            paragraph.Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight);
        var starts = StringInfo.ParseCombiningCharacters(text);
        double Edge(int offset)
        {
            var index = Array.BinarySearch(starts, offset);
            var trailing = offset >= text.Length;
            if (trailing) index = starts.Length - 1;
            else if (index < 0) index = Math.Max(0, ~index - 1);
            var start = starts[index];
            var length = (index + 1 < starts.Length ? starts[index + 1] : text.Length) - start;
            var bounds = layout.TextLines[0].GetTextBounds(start, length);
            if (bounds.Count == 0) return 0;
            var bound = bounds[0];
            var rtl = bound.FlowDirection == FlowDirection.RightToLeft;
            return trailing != rtl ? bound.Rectangle.Right : bound.Rectangle.Left;
        }
        return (layout, Edge(0), Edge(_imeCursor ?? text.Length));
    }

    private sealed class DocumentTextInputClient(DocumentView owner) : TextInputMethodClient
    {
        public override Visual TextViewVisual => owner;
        public override bool SupportsPreedit => true;
        public override bool SupportsSurroundingText => owner.TryGetImeContext(out _, out _);
        public override string SurroundingText => owner.TryGetImeContext(out var text, out _) ? text : string.Empty;
        public override Rect CursorRectangle => owner.ImeCursorRectangle();
        public override TextSelection Selection
        {
            get => owner.TryGetImeContext(out _, out var selection) ? selection : default;
            set => owner.SetImeSelection(value);
        }
        public override void SetPreeditText(string? text) => owner.SetImePreedit(text, null);
        public override void SetPreeditText(string? text, int? cursorPos) => owner.SetImePreedit(text, cursorPos);
        internal void NotifyCursorChanged() => RaiseCursorRectangleChanged();
        internal void NotifyPositionChanged()
        {
            RaiseSurroundingTextChanged();
            RaiseSelectionChanged();
            RaiseCursorRectangleChanged();
        }
        internal void Reset() => RequestReset();
    }
}
