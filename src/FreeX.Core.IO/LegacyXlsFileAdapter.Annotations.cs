using FreeX.Core.Model;
using NPOI.HSSF.UserModel;
using NPOI.SS.UserModel;
using CellAddress = FreeX.Core.Model.CellAddress;

namespace FreeX.Core.IO;

public sealed partial class LegacyXlsFileAdapter
{
    // BIFF notes live in the drawing patriarch and hyperlinks in sheet records, independently of
    // cell records. Capture their positions before the writer rebuilds the rows.
    private sealed record LegacyAnnotationSnapshot(
        Dictionary<(int Row, int Col), HSSFComment> Comments,
        List<LegacyLink> Links,
        HashSet<(int Row, int Col)> ObservedCells,
        bool DrawingKept = false);

    private static LegacyAnnotationSnapshot CaptureLegacyAnnotations(HSSFSheet sheet, bool drawingKept = false)
    {
        // The drawing is not read at all: reading it is what makes NPOI rewrite it.
        if (drawingKept)
            return new([], ReadLegacyLinks(sheet), [], DrawingKept: true);

        var comments = new Dictionary<(int, int), HSSFComment>();
        var observed = new HashSet<(int, int)>();
        void Observe(int row, int col)
        {
            if (sheet.GetRow(row)?.GetCell(col) is not null)
                observed.Add((row, col));
        }

        // Enumerate annotation records once; querying every cell scans BIFF records repeatedly.
        foreach (var comment in (sheet.DrawingPatriarch is null
                     ? Enumerable.Empty<HSSFComment>()
                     : sheet.GetCellComments().Values.OfType<HSSFComment>()))
        {
            if (!string.IsNullOrWhiteSpace(comment.String?.String))
            {
                comments[(comment.Row, comment.Column)] = comment;
                Observe(comment.Row, comment.Column);
            }
        }
        return new(comments, ReadLegacyLinks(sheet), observed);
    }

    private static void WriteLegacyAnnotations(
        Sheet model, HSSFSheet sheet, LegacyAnnotationSnapshot source, List<string> warnings,
        Func<Sheet, CellAddress, string, HSSFRichTextString> commentString)
    {
        var lost = new List<string>();
        var protectedComments = new HashSet<(int Row, int Col)>();
        var comments = new Dictionary<(int Row, int Col), (string Text, string Author, bool Visible, CellAddress Address)>();
        foreach (var (address, text) in source.DrawingKept ? [] : model.Comments)
        {
            if (address.Row is < 1 or > BiffMaxRows || address.Col is < 1 or > BiffMaxColumns)
            {
                lost.Add($"the note in {address.ToA1()} (outside the Excel 97-2003 grid)");
                continue;
            }

            if (string.IsNullOrEmpty(text) || text.Length > BiffMaxTextLength)
            {
                lost.Add(string.IsNullOrEmpty(text)
                    ? $"the note in {address.ToA1()} (it has no text)"
                    : $"the note in {address.ToA1()} (longer than {BiffMaxTextLength:N0} characters)");
                protectedComments.Add(((int)address.Row - 1, (int)address.Col - 1));
                continue;
            }

            model.CommentAuthors.TryGetValue(address, out var author);
            comments[((int)address.Row - 1, (int)address.Col - 1)] =
                (text, author ?? "", model.ShownComments.Contains(address), address);
        }

        foreach (var (position, comment) in source.Comments)
        {
            if (protectedComments.Contains(position) ||
                (!source.ObservedCells.Contains(position) && !comments.ContainsKey(position)))
                continue;
            if (!comments.TryGetValue(position, out var desired))
            {
                if (sheet.CreateDrawingPatriarch() is HSSFPatriarch drawing)
                    drawing.RemoveShape(comment);
                continue;
            }

            if (comment.String?.String != desired.Text)
                comment.String = commentString(model, desired.Address, desired.Text);
            if ((comment.Author ?? "") != desired.Author)
                comment.Author = desired.Author;
            if (comment.Visible != desired.Visible)
                comment.Visible = desired.Visible;
        }

        foreach (var (position, desired) in comments)
        {
            var cell = GetAnnotationCell(sheet, position.Row, position.Col);
            if (source.Comments.ContainsKey(position))
                continue;

            var drawing = (HSSFPatriarch)sheet.CreateDrawingPatriarch();
            // The note box must remain inside the BIFF8 grid, even at its bottom-right corner.
            var left = Math.Min(position.Col + 1, BiffMaxColumns - 2);
            var top = Math.Min(position.Row, BiffMaxRows - 3);
            var anchor = new HSSFClientAnchor(0, 0, 0, 0,
                (short)left, top, (short)(left + 1), top + 2);
            var comment = (HSSFComment)drawing.CreateCellComment(anchor);
            comment.String = commentString(model, desired.Address, desired.Text);
            comment.Author = desired.Author;
            comment.Visible = desired.Visible;
            cell.CellComment = comment;
        }

        WriteLegacyHyperlinks(model, sheet, source.Links, lost);

        if (lost.Count > 0)
        {
            var shown = lost.Count <= 10 ? lost : [.. lost.Take(10), $"{lost.Count - 10} more"];
            warnings.Add($"[xls-annotations]: Excel 97-2003 can't hold these on sheet '{model.Name}', so they weren't saved: " +
                         string.Join("; ", shown) + ". Save as .xlsx to keep them.");
        }
    }

    private static ICell GetAnnotationCell(HSSFSheet sheet, int row, int col)
    {
        var targetRow = sheet.GetRow(row) ?? sheet.CreateRow(row);
        return targetRow.GetCell(col) ?? targetRow.CreateCell(col, CellType.Blank);
    }
}
