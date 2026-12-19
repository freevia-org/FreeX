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
            if (glyph.Sentinel || glyph.W <= 0 || glyph.Fmt.Hidden
                || !new Rect(glyph.X, glyph.Y, glyph.W, glyph.LineHeight).Contains(point)) continue;
            var paragraph = glyph.IsCell
                ? GetCellParagraph(glyph.Block, glyph.CellRow, glyph.CellCol, glyph.CellParaIdx)
                : glyph.Block >= 0 && glyph.Block < _doc.Blocks.Count ? _doc.Blocks[glyph.Block] as Paragraph : null;
            if (paragraph is not null && NoteAtOffset(paragraph, glyph.IsCell ? glyph.CellParaOffset : glyph.Offset,
                    out footnote, out id)) return true;
        }

        for (var index = 0; index + 1 < _nestedCaretStops.Count; index++)
        {
            var start = _nestedCaretStops[index];
            var end = _nestedCaretStops[index + 1];
            if (!ReferenceEquals(start.Paragraph, end.Paragraph) || start.Block != end.Block
                || start.Caret.Y != end.Caret.Y || end.Caret.X <= start.Caret.X || !start.Cell.Contains(point)
                || !new Rect(start.Caret.X, start.Caret.Y, end.Caret.X - start.Caret.X, start.Caret.Height).Contains(point)) continue;
            if (NoteAtOffset(start.Paragraph, start.Offset, out footnote, out id)) return true;
        }
        footnote = false;
        id = 0;
        return false;
    }

    private static bool NoteAtOffset(Paragraph paragraph, int offset, out bool footnote, out int id)
    {
        var start = 0;
        foreach (var run in paragraph.Runs)
        {
            var end = start + run.Text.Length;
            if (offset >= start && offset < end)
            {
                if (run.FootnoteId is { } footnoteId) { footnote = true; id = footnoteId; return true; }
                if (run.EndnoteId is { } endnoteId) { footnote = false; id = endnoteId; return true; }
                break;
            }
            start = end;
        }
        footnote = false;
        id = 0;
        return false;
    }
}
