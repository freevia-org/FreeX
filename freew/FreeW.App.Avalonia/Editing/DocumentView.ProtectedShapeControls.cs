using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using Avalonia.Controls;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private void NavigateProtectedShapeControl(Shape shape, bool reverse, bool fromStart = false)
    {
        if (!fromStart && !FinishProtectedShapeLegacyField()) return;
        if (_shapeCaret is not { } caret) return;
        var stops = new List<(int Paragraph, int First, int Last)>();
        for (var p = 0; p < shape.TextParagraphs.Count; p++)
        {
            var paragraph = shape.TextParagraphs[p];
            foreach (var span in ContentControlSpans(paragraph))
                if (ContentControlInteractionPlanner.CanEditExistingContentControl(
                        paragraph.Runs[span.FirstRunIndex], RestrictEditingPolicy))
                    stops.Add((p, span.FirstRunIndex, span.FirstRunIndex + span.RunCount - 1));
            for (var r = 0; r < paragraph.Runs.Count; r++)
                if (LegacyFormFieldInteractionPlanner.IsTabStop(paragraph.Runs[r].ComplexField?.FormField, RestrictEditingPolicy))
                    stops.Add((p, r, r));
        }
        if (stops.Count == 0) return;
        stops.Sort((a, b) => (a.Paragraph, a.First).CompareTo((b.Paragraph, b.First)));
        var anchor = _shapeSelectionAnchor ?? caret;
        var current = stops.FindIndex(s => s.Paragraph == caret.TextParagraphIndex
            && s.Paragraph == anchor.TextParagraphIndex && s.First == anchor.TextRunIndex
            && s.Last == caret.TextRunIndex && anchor.Offset == 0
            && caret.Offset == shape.TextParagraphs[s.Paragraph].Runs[s.Last].Text.Length);
        var next = fromStart ? 0 : current >= 0 ? (current + (reverse ? stops.Count - 1 : 1)) % stops.Count
            : reverse ? stops.FindLastIndex(s => (s.Paragraph, s.Last).CompareTo((caret.TextParagraphIndex, caret.TextRunIndex)) < 0)
            : stops.FindIndex(s => (s.Paragraph, s.First).CompareTo((caret.TextParagraphIndex, caret.TextRunIndex)) > 0);
        if (next < 0) next = reverse ? stops.Count - 1 : 0;
        var stop = stops[next];
        _shapeSelectionAnchor = (caret.BlockIndex, caret.RunIndex, stop.Paragraph, stop.First, 0);
        _shapeCaret = (caret.BlockIndex, caret.RunIndex, stop.Paragraph, stop.Last,
            shape.TextParagraphs[stop.Paragraph].Runs[stop.Last].Text.Length);
        InvalidateVisual();
        CaretMoved?.Invoke();
    }

    private bool TryGetProtectedShapeLegacyField(out Run run, out LegacyFormField field, out int start, out int length)
    {
        run = null!;
        field = null!;
        start = length = 0;
        if (!RestrictEditingPolicy.IsFormFieldEditingOnly || _shapeCaret is not { } caret) return false;
        var anchor = _shapeSelectionAnchor ?? caret;
        if (anchor.TextParagraphIndex != caret.TextParagraphIndex || anchor.TextRunIndex != caret.TextRunIndex
            || !TryGetShapeTextRun(caret.BlockIndex, caret.RunIndex, caret.TextParagraphIndex, caret.TextRunIndex,
                out run, _activeShapeTextChildPath)
            || run.ComplexField?.FormField is not { } found
            || !LegacyFormFieldInteractionPlanner.CanFill(found, RestrictEditingPolicy)) return false;
        field = found;
        start = Math.Clamp(Math.Min(anchor.Offset, caret.Offset), 0, run.Text.Length);
        length = Math.Clamp(Math.Abs(anchor.Offset - caret.Offset), 0, run.Text.Length - start);
        return true;
    }

    private void ApplyProtectedShapeLegacyField(
        (int BlockIndex, int RunIndex, int TextParagraphIndex, int TextRunIndex, int Offset) caret,
        LegacyFormField field, string text, int offset)
    {
        MutationBus.Execute(new SetShapeLegacyFormFieldCommand(caret.BlockIndex, caret.RunIndex,
            caret.TextParagraphIndex, caret.TextRunIndex, text, field, _activeShapeTextChildPath));
        _shapeCaret = (caret.BlockIndex, caret.RunIndex, caret.TextParagraphIndex, caret.TextRunIndex,
            Math.Clamp(offset, 0, text.Length));
        _shapeSelectionAnchor = _shapeCaret;
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
    }

    private bool TryEditProtectedShapeLegacyField(string? text, bool backward, bool delete)
    {
        if (!TryGetProtectedShapeLegacyField(out var run, out var field, out var start, out var length)
            || _shapeCaret is not { } caret) return false;
        if (delete && LegacyFormFieldInteractionPlanner.ApplyDeletion(field, run.Text, start, length, backward) is { } deletion)
            ApplyProtectedShapeLegacyField(caret, field, deletion.Text, deletion.CaretOffset);
        else if (!delete && field.Kind == LegacyFormFieldKind.CheckBox && text == " "
            && LegacyFormFieldInteractionPlanner.ToggleCheckBox(field) is { } toggled)
            ApplyProtectedShapeLegacyField(caret, toggled.Field, toggled.Text, 0);
        else if (!delete && text is not null
            && LegacyFormFieldInteractionPlanner.ApplyTypedText(field, run.Text, start, length, text) is { } edit)
            ApplyProtectedShapeLegacyField(caret, field, edit.Text, edit.CaretOffset);
        return true;
    }

    private bool FinishProtectedShapeLegacyField()
    {
        if (!TryGetProtectedShapeLegacyField(out var run, out var field, out _, out _)
            || _shapeCaret is not { } caret) return true;
        var exit = LegacyFormFieldInteractionPlanner.FormatOnExit(field, run.Text);
        if (!exit.IsValid) return false;
        if (exit.Text != run.Text)
            ApplyProtectedShapeLegacyField(caret, field, exit.Text, exit.Text.Length);
        return true;
    }

    private bool OpenProtectedShapeLegacyMenu()
    {
        if (!TryGetProtectedShapeLegacyField(out var run, out var field, out _, out _)
            || field.Kind != LegacyFormFieldKind.DropDown || _shapeCaret is not { } caret) return false;
        var identity = run.ComplexField;
        var menu = new ContextMenu();
        for (var i = 0; i < field.DropDownEntries.Count; i++)
        {
            var index = i;
            var item = new MenuItem { Header = field.DropDownEntries[i], IsChecked = i == field.SelectedIndex };
            item.Click += (_, _) =>
            {
                if (TryGetShapeTextRun(caret.BlockIndex, caret.RunIndex, caret.TextParagraphIndex, caret.TextRunIndex,
                        out var current, _activeShapeTextChildPath) && ReferenceEquals(current.ComplexField, identity)
                    && LegacyFormFieldInteractionPlanner.CanFill(field, RestrictEditingPolicy)
                    && LegacyFormFieldInteractionPlanner.SelectDropDownEntry(field, index) is { } picked)
                    ApplyProtectedShapeLegacyField(caret, picked.Field, picked.Text, 0);
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count > 0) OpenContextMenu(menu);
        return true;
    }

    private bool EditProtectedShapeControl(string? text, bool backward = false, bool delete = false)
    {
        if (TryEditProtectedShapeLegacyField(text, backward, delete)) return true;
        if (!RestrictEditingPolicy.IsFormFieldEditingOnly || _shapeCaret is not { } caret
            || !TryGetShapeTextTarget(caret.BlockIndex, caret.RunIndex, _activeShapeTextChildPath, out _, out var shape))
            return false;
        var anchor = _shapeSelectionAnchor ?? caret;
        if (anchor.TextParagraphIndex != caret.TextParagraphIndex) return false;
        var paragraph = shape.TextParagraphs[caret.TextParagraphIndex];
        foreach (var span in ContentControlSpans(paragraph))
        {
            var last = span.FirstRunIndex + span.RunCount - 1;
            if (caret.TextRunIndex < span.FirstRunIndex || caret.TextRunIndex > last
                || anchor.TextRunIndex < span.FirstRunIndex || anchor.TextRunIndex > last) continue;
            var run = paragraph.Runs[span.FirstRunIndex];
            if (!ContentControlInteractionPlanner.CanEditContentControlText(run, RestrictEditingPolicy)) return false;
            var start = Math.Min(ShapeTextOffset(shape, anchor), ShapeTextOffset(shape, caret)) - span.Start;
            var end = Math.Max(ShapeTextOffset(shape, anchor), ShapeTextOffset(shape, caret)) - span.Start;
            if (start < 0 || end > span.Length) return false;
            var source = new Paragraph();
            source.Runs.AddRange(paragraph.Runs.GetRange(span.FirstRunIndex, span.RunCount)
                .Select(r => RevisionEditPlanner.CloneRunWithText(r, r.Text)));
            var cells = ParaCells(source);
            var field = new ContentControlTextCaret(default, span.RunCount, run.Control!, run.Formatting,
                span.Start, span.Length, start, end - start);
            if (delete && start == end)
            {
                if (backward && start > 0) start--;
                else if (!backward && end < cells.Count) end++;
                else return true;
            }
            if (end > start) start = DeleteContentControlCells(field, cells, start, end - start);
            if (!delete && !string.IsNullOrEmpty(text))
            {
                var inserted = TypedContentControlCells(field, text, cells, start);
                cells.InsertRange(start, inserted);
                start += inserted.Count;
            }
            var control = run.Control!;
            if (control.WordMetadata is { ShowingPlaceholder: true } metadata)
            {
                var cleared = control with { WordMetadata = metadata with { ShowingPlaceholder = false } };
                for (var i = 0; i < cells.Count; i++) cells[i] = cells[i] with { Control = cleared };
                control = cleared;
            }
            var rebuilt = new Paragraph();
            SetRuns(rebuilt, cells);
            if (rebuilt.Runs.Count == 0) rebuilt.Runs.Add(new Run(string.Empty, run.Formatting) { Control = control });
            MutationBus.Execute(new ReplaceShapeContentControlRunSpanCommand(caret.BlockIndex, caret.RunIndex,
                caret.TextParagraphIndex, span.FirstRunIndex, span.RunCount, rebuilt.Runs, _activeShapeTextChildPath));
            var index = span.FirstRunIndex;
            while (index < span.FirstRunIndex + rebuilt.Runs.Count - 1 && start > rebuilt.Runs[index - span.FirstRunIndex].Text.Length)
                start -= rebuilt.Runs[index++ - span.FirstRunIndex].Text.Length;
            _shapeCaret = (caret.BlockIndex, caret.RunIndex, caret.TextParagraphIndex, index, start);
            _shapeSelectionAnchor = _shapeCaret;
            InvalidateLayoutAndVisual();
            CaretMoved?.Invoke();
            return true;
        }
        return false;
    }
}
