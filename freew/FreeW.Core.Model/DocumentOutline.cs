using System.Globalization;

namespace FreeW.Core.Model;

/// <summary>
/// One entry in a document-aware heading outline: the body block index of the heading paragraph,
/// its resolved <see cref="Level"/> (1..9), plain text, and declared <see cref="StyleId"/>. Pure data,
/// produced by <see cref="DocumentOutline"/>; a bare style name does not author an outline level.
/// </summary>
/// <param name="BlockIndex">Index of the paragraph in <see cref="TextDocument.Blocks"/> (document order).</param>
/// <param name="Level">Resolved heading depth, 1..9. Effective native outline9 is body text and yields no entry.</param>
/// <param name="Text">The heading paragraph's plain text (may be empty for a blank heading).</param>
/// <param name="StyleId">The paragraph's declared style id, or empty when omitted. Direct/default metadata can also classify it.</param>
/// <param name="TableCellAddress">
/// Null for a top-level heading. For a heading styled inside a table cell (see
/// <see cref="DocumentOutline.OfIncludingTableCells"/>), the address of the paragraph within its
/// containing <see cref="Table"/> (the same <see cref="BlockIndex"/> the table itself occupies), so a
/// consumer can tell apart two entries that share that BlockIndex because they came from the same
/// table's different rows/cells.
/// </param>
public readonly record struct OutlineEntry(
    int BlockIndex,
    int Level,
    string Text,
    string StyleId,
    TableParagraphAddress? TableCellAddress = null);

/// <summary>
/// Pure, WPF-free extraction of a document's heading outline (the navigation-pane model). The
/// document-aware APIs use <see cref="ParagraphOutlineResolver"/> to resolve direct paragraph,
/// named/based-on style and document-default metadata, including Word's exact Heading1..Heading9
/// identity exception. Effective native outline0..8 produces semantic heading levels1..9; effective
/// native9 is body text. Bare Title, Heading10 or other custom names do not author an outline level.
/// <see cref="Of"/> walks top-level body paragraphs; <see cref="OfIncludingTableCells"/> also includes
/// table-cell paragraphs. Entries remain in document order and carry the containing body block index.
/// The separate string-only <c>TryGetLevel(string?, out int)</c> overload retains its legacy name
/// classification for compatibility; it is not the document-aware classification policy.
/// </summary>
public static class DocumentOutline
{
    private const string TitleStyleId = "Title";
    private const string HeadingPrefix = "Heading";

    /// <summary>The deepest heading level exposed by Word's navigation and outline surfaces.</summary>
    public const int MaxOutlineLevel = 9;

    /// <summary>
    /// Builds the outline of top-level body paragraphs using actual outline metadata and the exact
    /// built-in identity exception, in document order. Includes headings without an explicit style id
    /// when their direct/default formatting supplies an outline level. Returns an empty list when no
    /// paragraph resolves to a heading; table-cell paragraphs are handled by OfIncludingTableCells.
    /// </summary>
    public static IReadOnlyList<OutlineEntry> Of(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var entries = new List<OutlineEntry>();
        var blocks = document.Blocks;
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is not Paragraph paragraph)
                continue;
            if (TryGetLevel(document, paragraph, out var level))
                entries.Add(new OutlineEntry(i, level, paragraph.PlainText, paragraph.StyleId ?? string.Empty));
        }
        return entries;
    }

    /// <summary>
    /// Builds the heading outline the same way as <see cref="Of"/>, but also descends into table cells
    /// (and nested tables, and nested cells) via <see cref="DocumentBodyParagraphs"/> so a paragraph
    /// resolving to a heading inside a table cell is not silently omitted. For a table-cell heading, <see cref="OutlineEntry.BlockIndex"/>
    /// is the index of the containing <see cref="Table"/> block in <see cref="TextDocument.Blocks"/> — the
    /// same block-locating convention <see cref="DocumentBodyParagraphs"/> uses elsewhere (e.g. for the
    /// INDEX feature) — since a cell paragraph has no index of its own in that top-level list. Two headings
    /// in different cells of the same table therefore share a <see cref="OutlineEntry.BlockIndex"/>, which
    /// makes this method unsuitable for anything that promotes/demotes/moves/collapses a heading by block
    /// index (the navigation pane and outline view use <see cref="Of"/> for that). Each such entry's
    /// <see cref="OutlineEntry.TableCellAddress"/> carries the paragraph's exact row/cell (and, for a
    /// nested table, its recursive address) so a consumer that needs to tell the entries apart — such as
    /// <see cref="TableOfContents"/>, when approximating a distinct page per row — still can. This method
    /// is meant for generators that only need every heading's text, level, and an approximate
    /// document-order anchor.
    /// </summary>
    public static IReadOnlyList<OutlineEntry> OfIncludingTableCells(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var entries = new List<OutlineEntry>();
        foreach (var location in DocumentBodyParagraphs.Enumerate(document))
        {
            if (TryGetLevel(document, location.Paragraph, out var level))
            {
                entries.Add(new OutlineEntry(
                    location.BlockIndex,
                    level,
                    location.Paragraph.PlainText,
                    location.Paragraph.StyleId ?? string.Empty,
                    location.TableParagraph));
            }
        }
        return entries;
    }

    /// <summary>Classifies a paragraph through direct/style/default data and Word's built-in exception.</summary>
    public static bool TryGetLevel(TextDocument document, Paragraph paragraph, out int level) =>
        ParagraphOutlineResolver.TryGetLevel(paragraph, document, out level);

    /// <summary>
    /// Returns true and the outline level when <paramref name="styleId"/> names a heading/title style:
    /// <c>Title</c> → 0, and <c>HeadingN</c> → N for a positive integer N. Any other (or null) style id
    /// is not an outline heading.
    /// </summary>
    public static bool TryGetLevel(string? styleId, out int level)
    {
        level = 0;
        if (string.IsNullOrEmpty(styleId))
            return false;

        if (string.Equals(styleId, TitleStyleId, StringComparison.Ordinal))
            return true; // Title sits at the top of the outline (level 0).

        if (styleId.StartsWith(HeadingPrefix, StringComparison.Ordinal)
            && int.TryParse(
                styleId.AsSpan(HeadingPrefix.Length),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var headingNumber)
            && headingNumber > 0)
        {
            level = Math.Min(headingNumber, MaxOutlineLevel);
            return true;
        }

        return false;
    }
}
