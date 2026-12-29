using Avalonia;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    public event Action<bool, int>? NoteReferenceActivated;

    internal bool TryGetNoteReferenceAt(Point point, out bool footnote, out int id)
    {
        foreach (var glyph in _placed)
        {
            if (glyph.Sentinel || glyph.W <= 0 || IsTextHiddenInCurrentView(glyph.Fmt)
                || !CurrentReviewDisplayPolicy.RevisionDecision(glyph.Revision).IsTextVisible
                || !new Rect(glyph.X, glyph.Y, glyph.W, glyph.LineHeight).Contains(point)) continue;
            // Rendered offsets can differ from cached model offsets after fields are resolved.
            if (glyph.FootnoteId is { } footnoteId) { footnote = true; id = footnoteId; return true; }
            if (glyph.EndnoteId is { } endnoteId) { footnote = false; id = endnoteId; return true; }
        }

        foreach (var hit in ShapeNoteReferenceRegions())
        {
            var local = RotateAround(point, hit.Center, -hit.Rotation);
            if (!hit.Bounds.Contains(local)) continue;
            footnote = hit.Footnote;
            id = hit.Id;
            return true;
        }

        foreach (var visual in _nestedBidiVisuals)
        {
            var top = visual.Clip?.Top ?? 0;
            var bottom = visual.Clip?.Bottom ?? visual.Height;
            foreach (var element in visual.Line.Elements)
            {
                if (!new Rect(visual.X + element.X, visual.Y + Math.Max(0, top), element.Width,
                        Math.Max(0, Math.Min(visual.Height, bottom) - Math.Max(0, top))).Contains(point)) continue;
                var cell = visual.Cells[element.Start];
                if (IsTextHiddenInCurrentView(cell.Fmt) || !CurrentReviewDisplayPolicy.RevisionDecision(cell.Revision).IsTextVisible) continue;
                if (cell.FootnoteId is { } footnoteId) { footnote = true; id = footnoteId; return true; }
                if (cell.EndnoteId is { } endnoteId) { footnote = false; id = endnoteId; return true; }
            }
        }

        for (var index = 0; index + 1 < _nestedCaretStops.Count; index++)
        {
            var start = _nestedCaretStops[index];
            var end = _nestedCaretStops[index + 1];
            if (start.Bidi || end.Bidi || !ReferenceEquals(start.Paragraph, end.Paragraph) || start.Block != end.Block
                || start.Caret.Y != end.Caret.Y || end.Caret.X <= start.Caret.X || !start.Cell.Contains(point)
                || !new Rect(start.Caret.X, start.Caret.Y, end.Caret.X - start.Caret.X, start.Caret.Height).Contains(point)) continue;
            if (NoteAtOffset(start.Paragraph, start.Offset, out footnote, out id)) return true;
        }
        footnote = false;
        id = 0;
        return false;
    }

    private IEnumerable<(Rect Bounds, Point Center, double Rotation, bool Footnote, int Id)> ShapeNoteReferenceRegions()
    {
        for (var i = 0; i + 1 < _shapeTextCaretStops.Count; i++)
        {
            var start = _shapeTextCaretStops[i];
            var end = _shapeTextCaretStops[i + 1];
            if (start.BlockIndex != end.BlockIndex || start.RunIndex != end.RunIndex
                || start.TextParagraphIndex != end.TextParagraphIndex || start.LineIndex != end.LineIndex
                || !(start.ChildPath ?? Array.Empty<int>()).SequenceEqual(end.ChildPath ?? Array.Empty<int>())
                || !TryGetShapeTextTarget(start.BlockIndex, start.RunIndex, start.ChildPath ?? Array.Empty<int>(), out _, out var shape)
                || start.TextParagraphIndex < 0 || start.TextParagraphIndex >= shape.TextParagraphs.Count) continue;
            var paragraph = shape.TextParagraphs[start.TextParagraphIndex];
            if (start.TextRunIndex < 0 || start.TextRunIndex >= paragraph.Runs.Count) continue;
            // At a run boundary the shared layout can retain the previous run's end stop.
            // The interval after it belongs to the next run, not to that previous run.
            var runIndex = start.TextRunIndex;
            if (start.Offset == paragraph.Runs[runIndex].Text.Length
                && end.TextRunIndex == runIndex + 1 && end.Offset > 0) runIndex++;
            var run = paragraph.Runs[runIndex];
            if (runIndex == start.TextRunIndex && start.Offset >= run.Text.Length
                || IsTextHiddenInCurrentView(ResolveRunFmt(run, paragraph))
                || !CurrentReviewDisplayPolicy.RevisionDecision(run.Revision).IsTextVisible) continue;
            var id = run.FootnoteId ?? run.EndnoteId;
            var width = Math.Abs(end.X - start.X);
            if (id is null || width <= 0 || start.Height <= 0) continue;
            yield return (new Rect(Math.Min(start.X, end.X), start.Y, width, start.Height),
                new Point(start.RotationCenterX, start.RotationCenterY), start.RotationRadians, run.FootnoteId is not null, id.Value);
        }
    }

    private bool NoteAtOffset(Paragraph paragraph, int offset, out bool footnote, out int id)
    {
        var start = 0;
        foreach (var run in paragraph.Runs)
        {
            var end = start + run.Text.Length;
            if (offset >= start && (offset < end || start == end && offset == start)
                && !IsTextHiddenInCurrentView(ResolveRunFmt(run, paragraph))
                && CurrentReviewDisplayPolicy.RevisionDecision(run.Revision).IsTextVisible)
            {
                if (run.FootnoteId is { } footnoteId) { footnote = true; id = footnoteId; return true; }
                if (run.EndnoteId is { } endnoteId) { footnote = false; id = endnoteId; return true; }
                if (offset < end) break;
            }
            start = end;
        }
        footnote = false;
        id = 0;
        return false;
    }
}
