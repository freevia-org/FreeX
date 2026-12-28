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
        Dictionary<(int Row, int Col), IHyperlink> Links,
        HashSet<(int Row, int Col)> ObservedCells);

    private static LegacyAnnotationSnapshot CaptureLegacyAnnotations(HSSFSheet sheet)
    {
        var comments = new Dictionary<(int, int), HSSFComment>();
        var links = new Dictionary<(int, int), IHyperlink>();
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
        foreach (var link in sheet.GetHyperlinkList())
        {
            if (!string.IsNullOrWhiteSpace(GetHyperlinkTarget(link)))
            {
                links[(link.FirstRow, link.FirstColumn)] = link;
                Observe(link.FirstRow, link.FirstColumn);
            }
        }

        return new(comments, links, observed);
    }

    private static void WriteLegacyAnnotations(
        Sheet model, HSSFSheet sheet, LegacyAnnotationSnapshot source, List<string> warnings)
    {
        var unsupported = false;
        var protectedComments = new HashSet<(int Row, int Col)>();
        var comments = new Dictionary<(int Row, int Col), (string Text, string Author, bool Visible)>();
        foreach (var (address, text) in model.Comments)
        {
            if (address.Row is < 1 or > BiffMaxRows || address.Col is < 1 or > BiffMaxColumns)
            {
                unsupported = true;
                continue;
            }

            if (string.IsNullOrEmpty(text) || text.Length > BiffMaxTextLength)
            {
                unsupported = true;
                protectedComments.Add(((int)address.Row - 1, (int)address.Col - 1));
                continue;
            }

            model.CommentAuthors.TryGetValue(address, out var author);
            comments[((int)address.Row - 1, (int)address.Col - 1)] =
                (text, author ?? "", model.ShownComments.Contains(address));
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
                comment.String = new HSSFRichTextString(desired.Text);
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
            comment.String = new HSSFRichTextString(desired.Text);
            comment.Author = desired.Author;
            comment.Visible = desired.Visible;
            cell.CellComment = comment;
        }

        var links = new Dictionary<(int Row, int Col), (string Target, HyperlinkMetadata Metadata)>();
        foreach (var (address, target) in model.Hyperlinks)
        {
            if (address.Row is < 1 or > BiffMaxRows || address.Col is < 1 or > BiffMaxColumns)
            {
                unsupported = true;
                continue;
            }

            model.HyperlinkMetadata.TryGetValue(address, out var metadata);
            metadata ??= new HyperlinkMetadata();
            var effectiveTarget = metadata.LinkType == HyperlinkTargetKind.PlaceInThisDocument &&
                                  !string.IsNullOrWhiteSpace(metadata.Bookmark)
                ? metadata.Bookmark : target;
            links[((int)address.Row - 1, (int)address.Col - 1)] = (effectiveTarget, metadata);
        }

        var ranges = source.Links.Values.Where(link =>
            link.FirstRow != link.LastRow || link.FirstColumn != link.LastColumn).ToArray();
        foreach (var position in source.Links.Keys.Concat(links.Keys).Distinct())
        {
            source.Links.TryGetValue(position, out var oldLink);
            var hasDesired = links.TryGetValue(position, out var desired);
            // A BIFF hyperlink may cover a range. Do not remove or split that record as if it
            // were a single-cell link. Report edits we cannot represent safely.
            if (!hasDesired && !source.ObservedCells.Contains(position))
                continue;
            var covering = oldLink ?? ranges.FirstOrDefault(link =>
                link.FirstRow <= position.Row && position.Row <= link.LastRow &&
                link.FirstColumn <= position.Col && position.Col <= link.LastColumn);
            if (covering is not null &&
                (covering.FirstRow != covering.LastRow || covering.FirstColumn != covering.LastColumn))
            {
                if (!hasDesired || GetHyperlinkTarget(covering) != desired.Target ||
                    desired.Metadata.LinkType != MapHyperlinkTargetKind(covering.Type) ||
                    !string.IsNullOrEmpty(desired.Metadata.ScreenTip))
                    unsupported = true;
                continue;
            }

            if (hasDesired && (string.IsNullOrWhiteSpace(desired.Target) ||
                desired.Metadata.LinkType == HyperlinkTargetKind.CreateNewDocument ||
                !string.IsNullOrEmpty(desired.Metadata.ScreenTip)))
            {
                unsupported = true;
                continue;
            }

            if (oldLink is not null && hasDesired && GetHyperlinkTarget(oldLink) == desired.Target &&
                MapHyperlinkTargetKind(oldLink.Type) == desired.Metadata.LinkType)
            {
                GetAnnotationCell(sheet, position.Row, position.Col);
                continue;
            }

            HSSFHyperlink? replacement = null;
            if (hasDesired)
            {
                replacement = CreateLegacyHyperlink(desired.Target, desired.Metadata);
                if (replacement is null)
                {
                    unsupported = true;
                    continue;
                }
            }

            var cell = GetAnnotationCell(sheet, position.Row, position.Col);
            // HSSFCell's setter inserts a record; it does not replace the previous one.
            if (oldLink is not null)
                cell.Hyperlink = null;
            if (replacement is not null)
                cell.Hyperlink = replacement;
        }

        if (unsupported)
            warnings.Add("[xls-annotations]: Some notes or hyperlinks could not be written to Excel 97-2003. Existing unsupported links were preserved. Save as .xlsx to keep all changes.");
    }

    private static ICell GetAnnotationCell(HSSFSheet sheet, int row, int col)
    {
        var targetRow = sheet.GetRow(row) ?? sheet.CreateRow(row);
        return targetRow.GetCell(col) ?? targetRow.CreateCell(col, CellType.Blank);
    }

    private static HSSFHyperlink? CreateLegacyHyperlink(string target, HyperlinkMetadata metadata)
    {
        if (metadata.LinkType == HyperlinkTargetKind.PlaceInThisDocument || target.StartsWith('#'))
        {
            var location = target.TrimStart('#');
            if (location.Length == 0 || location.Contains('#'))
                return null;
            return new HSSFHyperlink(HyperlinkType.Document) { TextMark = location };
        }

        var type = metadata.LinkType == HyperlinkTargetKind.EmailAddress ||
                   target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            ? HyperlinkType.Email
            : target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
              target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
              target.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)
                ? HyperlinkType.Url
                : HyperlinkType.File;
        if (type == HyperlinkType.Email && !target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            target = "mailto:" + target;
        return new HSSFHyperlink(type) { Address = target };
    }
}
