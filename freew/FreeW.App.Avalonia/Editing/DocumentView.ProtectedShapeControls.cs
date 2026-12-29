using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private void NavigateProtectedShapeControl(Shape shape, bool reverse, bool fromStart = false)
    {
        if (_shapeCaret is not { } caret) return;
        var stops = new List<(int Paragraph, int First, int Last)>();
        for (var p = 0; p < shape.TextParagraphs.Count; p++)
        {
            var paragraph = shape.TextParagraphs[p];
            foreach (var span in ContentControlSpans(paragraph))
                if (ContentControlInteractionPlanner.CanEditExistingContentControl(
                        paragraph.Runs[span.FirstRunIndex], RestrictEditingPolicy))
                    stops.Add((p, span.FirstRunIndex, span.FirstRunIndex + span.RunCount - 1));
        }
        if (stops.Count == 0) return;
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

    private bool EditProtectedShapeControl(string? text, bool backward = false, bool delete = false)
    {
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
            _bus.Execute(new ReplaceShapeContentControlRunSpanCommand(caret.BlockIndex, caret.RunIndex,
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
