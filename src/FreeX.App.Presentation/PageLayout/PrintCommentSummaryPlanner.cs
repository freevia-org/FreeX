using System.Globalization;
using FreeX.App.Presentation.Comments;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>One printable comment entry in an at-end worksheet comment summary.</summary>
public sealed record PrintCommentSummaryEntry(CellAddress Address, string Text)
{
    /// <summary>Prewrapped lines for an appendix fragment, including its cell address.</summary>
    public IReadOnlyList<string>? Lines { get; init; }
}

/// <summary>One at-end worksheet comment-summary page after pagination.</summary>
public sealed record PrintCommentSummaryPagePlan(
    int PageIndex,
    IReadOnlyList<PrintCommentSummaryEntry> Entries);

/// <summary>
/// UI-free planning for Excel-style "comments at end" print summaries. Renderers still own text
/// measurement, drawing, and document primitives; this planner owns comment ordering, pagination,
/// and bounded overlay line decisions.
/// </summary>
public static class PrintCommentSummaryPlanner
{
    public const double HeaderHeight = 34.0;
    public const double LineHeight = 24.0;
    public const int MaxOverlayLines = 3;
    public const string Ellipsis = MeasuredTextWrapPlanner.Ellipsis;

    /// <summary>
    /// Returns only notes/threaded comments whose row and column are printed together by at least one
    /// configured print area. This is the shared source-selection rule used by WPF and the Avalonia
    /// Entire Workbook preview for the "Comments: At end of sheet" appendix.
    /// </summary>
    public static (IReadOnlyDictionary<CellAddress, string> Comments, IReadOnlyDictionary<CellAddress, ThreadedComment> ThreadedComments)
        FilterToPrintedCells(Sheet sheet, WorksheetPrintRenderPlan printPlan)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(printPlan);

        return FilterToPrintedCells(
            sheet,
            printPlan.AreaPlans.Select(area => (
                area.Pages.SelectMany(page => page.Rows),
                area.Pages.SelectMany(page => page.Columns))));
    }

    public static (IReadOnlyDictionary<CellAddress, string> Comments, IReadOnlyDictionary<CellAddress, ThreadedComment> ThreadedComments)
        FilterToPrintedCells(Sheet sheet, IEnumerable<(IEnumerable<uint> Rows, IEnumerable<uint> Columns)> areas)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(areas);

        if (sheet.Comments.Count == 0 && sheet.ThreadedComments.Count == 0)
            return (sheet.Comments, sheet.ThreadedComments);

        var areaCellSets = areas
            .Select(area => (Rows: area.Rows.ToHashSet(), Columns: area.Columns.ToHashSet()))
            .ToArray();

        bool IsPrinted(CellAddress address) =>
            areaCellSets.Any(area => area.Rows.Contains(address.Row) && area.Columns.Contains(address.Col));

        var comments = sheet.Comments.Count == 0
            ? sheet.Comments
            : sheet.Comments
                .Where(pair => IsPrinted(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value);
        var threadedComments = sheet.ThreadedComments.Count == 0
            ? sheet.ThreadedComments
            : sheet.ThreadedComments
                .Where(pair => IsPrinted(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value);

        return (comments, threadedComments);
    }

    public static IReadOnlyList<PrintCommentSummaryPagePlan> BuildPages(
        IReadOnlyDictionary<CellAddress, string> comments,
        IReadOnlyDictionary<CellAddress, ThreadedComment> threadedComments,
        double pageHeight,
        double marginTop,
        double pageWidth = 816,
        double marginLeft = 72)
    {
        var entries = BuildEntries(comments, threadedComments);
        if (entries.Count == 0)
            return [];

        var bodyHeight = Math.Max(LineHeight, pageHeight - marginTop * 2 - HeaderHeight);
        var textWidth = Math.Max(1, pageWidth - marginLeft * 2);
        var pages = new List<PrintCommentSummaryPagePlan>();
        var current = new List<PrintCommentSummaryEntry>();
        var usedHeight = 0d;

        foreach (var entry in entries)
        {
            foreach (var fragment in WrapEntry(entry, textWidth))
            {
                var height = Math.Max(LineHeight, fragment.Lines!.Count * 16 + 6);
                if (current.Count > 0 && usedHeight + height > bodyHeight)
                {
                    pages.Add(new PrintCommentSummaryPagePlan(pages.Count, current.ToArray()));
                    current.Clear();
                    usedHeight = 0;
                }

                current.Add(fragment);
                usedHeight += height;
            }
        }

        if (current.Count > 0)
            pages.Add(new PrintCommentSummaryPagePlan(pages.Count, current.ToArray()));

        return pages;
    }

    private static IEnumerable<PrintCommentSummaryEntry> WrapEntry(PrintCommentSummaryEntry entry, double textWidth)
    {
        // Use a conservative width before a host font is available. Each fragment repeats the
        // address, and the original text slices retain all whitespace and Unicode characters.
        var prefix = entry.Address.ToA1() + ": ";
        var maxCharacters = Math.Max(prefix.Length + 1,
            (int)Math.Min(int.MaxValue, Math.Floor(textWidth / PageContentRenderModelBuilder.PrintFontSize)));
        var offset = 0;
        do
        {
            var limit = (int)Math.Min(entry.Text.Length - offset, (long)maxCharacters * MaxOverlayLines + 2);
            var take = 0;
            while (take < limit)
                take += StringInfo.GetNextTextElementLength(entry.Text.AsSpan(offset + take));
            var source = prefix + entry.Text.Substring(offset, take);
            var lines = new List<string>(MaxOverlayLines);
            var position = 0;
            while (position < source.Length && lines.Count < MaxOverlayLines)
            {
                var end = position;
                while (end < source.Length)
                {
                    var elementLength = StringInfo.GetNextTextElementLength(source.AsSpan(end));
                    if (end > position && end + elementLength - position > maxCharacters)
                        break;
                    end += elementLength;
                    if (end - position >= maxCharacters)
                        break;
                }
                var hardBreak = source.IndexOfAny(['\r', '\n'], position, end - position);
                var next = end;
                if (hardBreak >= 0)
                {
                    end = hardBreak;
                    next = hardBreak + 1;
                    if (source[hardBreak] == '\r' && next < source.Length && source[next] == '\n')
                        next++;
                }
                else if (end < source.Length)
                {
                    var boundary = end;
                    while (boundary > position && !char.IsWhiteSpace(source[boundary - 1]))
                        boundary--;
                    if (boundary > position)
                    {
                        end = boundary;
                        next = boundary;
                    }
                }

                lines.Add(source[position..end].TrimEnd());
                position = next;
            }

            var consumed = Math.Max(0, position - prefix.Length);
            yield return new PrintCommentSummaryEntry(entry.Address, entry.Text.Substring(offset, consumed))
            {
                Lines = lines
            };
            offset += consumed;
        }
        while (offset < entry.Text.Length);
    }

    public static IReadOnlyList<PrintCommentSummaryEntry> BuildEntries(
        IReadOnlyDictionary<CellAddress, string> comments,
        IReadOnlyDictionary<CellAddress, ThreadedComment> threadedComments)
    {
        ArgumentNullException.ThrowIfNull(comments);
        ArgumentNullException.ThrowIfNull(threadedComments);

        var result = new List<PrintCommentSummaryEntry>(comments.Count + threadedComments.Count);
        foreach (var pair in comments)
        {
            var text = threadedComments.TryGetValue(pair.Key, out var thread)
                ? string.Concat(
                    "Note: ", pair.Value,
                    Environment.NewLine,
                    CommentNavigationPlanner.FormatThreadedComment(thread))
                : pair.Value;
            result.Add(new PrintCommentSummaryEntry(pair.Key, text));
        }

        foreach (var pair in threadedComments)
        {
            if (comments.ContainsKey(pair.Key))
                continue;

            result.Add(new PrintCommentSummaryEntry(
                pair.Key,
                CommentNavigationPlanner.FormatThreadedComment(pair.Value)));
        }

        result.Sort(static (left, right) =>
        {
            var rowComparison = left.Address.Row.CompareTo(right.Address.Row);
            return rowComparison != 0
                ? rowComparison
                : left.Address.Col.CompareTo(right.Address.Col);
        });
        return result;
    }

    public static IReadOnlyList<string> WrapOverlayText(
        string text,
        double maxWidth,
        Func<string, double> measureWidth,
        int maxLines = MaxOverlayLines) =>
        MeasuredTextWrapPlanner.WrapWithCharacterEllipsis(text, maxWidth, measureWidth, maxLines);
}
