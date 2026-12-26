namespace FreeW.Core.Model;

/// <summary>
/// One bookmark target in a document. Body bookmarks use their position in
/// <see cref="TextDocument.Blocks"/>; table-cell bookmarks additionally carry an exact logical cell and
/// paragraph address. Pure data, produced by <see cref="Bookmarks"/>, so native hosts do not need to
/// rescan the model to resolve a target.
/// </summary>
/// <param name="Name">The bookmark name (the paragraph's <see cref="Paragraph.BookmarkName"/>).</param>
/// <param name="BlockIndex">Index of the marked paragraph or containing table in <see cref="TextDocument.Blocks"/>.</param>
/// <param name="TableRowIndex">Logical table row for a cell bookmark, or null for a body paragraph.</param>
/// <param name="TableGridColumnIndex">Logical grid column for a cell bookmark, or null for a body paragraph.</param>
/// <param name="TableParagraphIndex">Paragraph index within the cell, or null for a body paragraph.</param>
/// <param name="Offset">Text offset of the authored bookmark start within the target paragraph.</param>
/// <param name="NestedAddress">Physical recursive cell address for a nested-table bookmark, otherwise null.</param>
public readonly record struct BookmarkLocation(
    string Name,
    int BlockIndex,
    int? TableRowIndex = null,
    int? TableGridColumnIndex = null,
    int? TableParagraphIndex = null,
    int Offset = 0,
    TableParagraphAddress? NestedAddress = null)
{
    public bool IsTableLocation =>
        TableRowIndex.HasValue &&
        TableGridColumnIndex.HasValue &&
        TableParagraphIndex.HasValue;
}

/// <summary>
/// Pure, WPF-free helpers over a document's bookmark targets (paragraphs carrying a
/// <see cref="Paragraph.BookmarkName"/>). Lives in the model project so it is unit-testable without any
/// UI: <see cref="List"/> enumerates the named paragraphs in document order, <see cref="FindParagraph"/>
/// resolves a bookmark name directly to its target paragraph, and <see cref="RemoveBookmark"/> clears a
/// bookmark by name. All three walk the same shape — top-level body paragraphs plus paragraphs nested in
/// table cells (nested tables are not walked: the reader does not yet preserve a table inside a cell) —
/// and operate only on the existing <see cref="Paragraph.BookmarkName"/> field, no model-shape or docx I/O
/// changes.
/// </summary>
public static class Bookmarks
{
    public static bool ContainsParagraph(TextDocument doc, Paragraph paragraph) =>
        DocumentBodyParagraphs.Enumerate(doc).Any(location => ReferenceEquals(location.Paragraph, paragraph));

    public static bool IsOrderedRange(TextDocument doc, Paragraph start, Paragraph end)
    {
        var foundStart = false;
        foreach (var location in DocumentBodyParagraphs.Enumerate(doc))
        {
            foundStart |= ReferenceEquals(location.Paragraph, start);
            if (ReferenceEquals(location.Paragraph, end))
                return foundStart;
        }
        return false;
    }

    /// <summary>
    /// Lists the document's bookmark targets in document order: every body paragraph whose
    /// <see cref="Paragraph.BookmarkName"/> is a non-empty name, paired with its block index in
    /// <see cref="TextDocument.Blocks"/>. Descends into table cells (and their rows), so a bookmark placed
    /// inside a table is found too; its <see cref="BookmarkLocation.BlockIndex"/> is then the index of the
    /// containing top-level <see cref="Table"/> block, while logical row/grid-column/cell-paragraph
    /// coordinates provide the exact native-caret target. Returns an empty list for a document with no
    /// bookmarks (or an empty document). Deterministic (preserves block order; does not deduplicate).
    /// </summary>
    public static IReadOnlyList<BookmarkLocation> List(TextDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);

        var locations = new List<BookmarkLocation>();
        var blocks = doc.Blocks;
        for (var i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case Paragraph paragraph:
                    AddLocations(paragraph, i, locations);
                    break;
                case Table table:
                    foreach (var (paragraph, address) in DocumentBodyParagraphs.EnumerateTableLocations(table))
                    {
                        var column = TableGridProjection.StartColumn(table.Rows[address.RowIndex], address.CellIndex);
                        var leaf = address;
                        while (leaf.NestedParagraph is { } child)
                            leaf = child;
                        AddLocations(paragraph, i, locations, address.RowIndex, column, leaf.ParagraphIndex,
                            address.NestedParagraph is null ? null : address);
                    }

                    break;
            }
        }
        return locations;
    }

    /// <summary>
    /// Resolves <paramref name="name"/> to the first exact bookmark target in document order. The returned
    /// location is suitable for either renderer: body bookmarks carry a block index, while table-cell
    /// bookmarks also carry their logical row, grid column, and paragraph. Matching is ordinal; a null or
    /// empty name resolves to no target.
    /// </summary>
    public static BookmarkLocation? FindLocation(TextDocument doc, string? name)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (string.IsNullOrEmpty(name))
            return null;

        foreach (var location in List(doc))
        {
            if (string.Equals(location.Name, name, StringComparison.Ordinal))
                return location;
        }

        return null;
    }

    private static void AddLocations(
        Paragraph paragraph,
        int blockIndex,
        List<BookmarkLocation> locations,
        int? tableRowIndex = null,
        int? tableGridColumnIndex = null,
        int? tableParagraphIndex = null,
        TableParagraphAddress? nestedAddress = null)
    {
        foreach (var name in paragraph.BookmarkNames)
        {
            if (!string.IsNullOrEmpty(name))
            {
                var start = paragraph.BookmarkBoundaries.FirstOrDefault(boundary =>
                    boundary.Kind == BookmarkBoundaryKind.Start && boundary.Name == name);
                var offset = paragraph.Runs.Take(Math.Clamp(start?.RunIndex ?? 0, 0, paragraph.Runs.Count))
                    .Sum(run => run.Text.Length);
                locations.Add(new BookmarkLocation(
                    name,
                    blockIndex,
                    tableRowIndex,
                    tableGridColumnIndex,
                    tableParagraphIndex, offset, nestedAddress));
            }
        }
    }

    /// <summary>
    /// Finds the body paragraph carrying the bookmark named <paramref name="name"/> — the actual target
    /// paragraph, not just its containing block index. Needed because a bookmark nested in a table cell has
    /// no standalone <see cref="TextDocument.Blocks"/> index (<see cref="List"/> reports the containing
    /// table for those). Walks the same shape as <see cref="List"/> (top-level paragraphs, then each table's
    /// cells in row order) and returns the first match in document order, or null when no paragraph carries
    /// that bookmark (including a null/empty <paramref name="name"/>).
    /// </summary>
    public static Paragraph? FindParagraph(TextDocument doc, string name)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (string.IsNullOrEmpty(name))
            return null;

        return FindLocation(doc, name) is { } location ? ResolveLocation(doc, location) : null;
    }

    /// <summary>
    /// Clears the bookmark named <paramref name="name"/> from the document: sets
    /// <see cref="Paragraph.BookmarkName"/> to null on every body paragraph carrying that name (an
    /// ordinal match) — top-level or nested in a table cell — leaving all other paragraphs untouched. A
    /// null/empty name matches nothing. The paragraph and its text are preserved — only the bookmark
    /// marker is removed.
    /// </summary>
    public static void RemoveBookmark(TextDocument doc, string name)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (string.IsNullOrEmpty(name))
            return;

        RemoveFromParagraphs(doc, DocumentBodyParagraphs.Enumerate(doc)
            .Select(location => location.Paragraph).Where(paragraph => paragraph.BookmarkNames.Contains(name)), name);
    }

    internal static IReadOnlyList<Paragraph> AffectedByRemoval(TextDocument doc, IEnumerable<Paragraph> targets, string name)
    {
        var selected = targets.ToHashSet();
        var keys = selected.SelectMany(paragraph => paragraph.BookmarkBoundaries)
            .Where(boundary => boundary.Kind == BookmarkBoundaryKind.Start && boundary.Name == name)
            .Select(boundary => boundary.PairKey).ToHashSet(StringComparer.Ordinal);
        return DocumentBodyParagraphs.Enumerate(doc).Select(location => location.Paragraph)
            .Where(paragraph => selected.Contains(paragraph) || paragraph.BookmarkBoundaries.Any(boundary => keys.Contains(boundary.PairKey)))
            .ToList();
    }

    private static void RemoveFromParagraphs(TextDocument doc, IEnumerable<Paragraph> targets, string name)
    {
        var selected = targets.ToHashSet();
        var keys = selected.SelectMany(paragraph => paragraph.BookmarkBoundaries)
            .Where(boundary => boundary.Kind == BookmarkBoundaryKind.Start && boundary.Name == name)
            .Select(boundary => boundary.PairKey).ToHashSet(StringComparer.Ordinal);
        foreach (var paragraph in selected)
            paragraph.BookmarkNames.RemoveAll(n => string.Equals(n, name, StringComparison.Ordinal));
        foreach (var (_, paragraph, _) in DocumentBodyParagraphs.Enumerate(doc))
            paragraph.BookmarkBoundaries.RemoveAll(boundary => keys.Contains(boundary.PairKey));
    }

    /// <summary>
    /// Resolves a <see cref="BookmarkLocation"/> (as produced by <see cref="List"/>) back to its exact
    /// target paragraph: a body paragraph directly for a non-table location, or — for a table-cell
    /// location — the specific cell paragraph identified by logical row, grid column, and paragraph index
    /// (walking the same <see cref="TableGridProjection"/> shape as <see cref="List"/>). Returns null when
    /// the location no longer resolves (stale index, row/column out of range, etc.).
    /// </summary>
    public static Paragraph? ResolveLocation(TextDocument doc, BookmarkLocation location)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (location.BlockIndex < 0 || location.BlockIndex >= doc.Blocks.Count)
            return null;

        var block = doc.Blocks[location.BlockIndex];
        if (!location.IsTableLocation)
            return block as Paragraph;

        if (block is not Table table
            || location.TableRowIndex is not { } rowIndex
            || rowIndex < 0 || rowIndex >= table.Rows.Count)
        {
            return null;
        }

        if (location.NestedAddress is { } nested)
        {
            var address = nested;
            while (true)
            {
                if (address.RowIndex < 0 || address.RowIndex >= table.Rows.Count
                    || address.CellIndex < 0 || address.CellIndex >= table.Rows[address.RowIndex].Cells.Count)
                    return null;
                var cell = table.Rows[address.RowIndex].Cells[address.CellIndex];
                if (address.NestedParagraph is not { } child)
                    return address.ParagraphIndex >= 0 && address.ParagraphIndex < cell.Paragraphs.Count
                        ? cell.Paragraphs[address.ParagraphIndex] : null;
                if (address.NestedTableIndex is not { } index || index < 0 || index >= cell.NestedTables.Count)
                    return null;
                table = cell.NestedTables[index];
                address = child;
            }
        }

        foreach (var projectedCell in TableGridProjection.ProjectRow(table.Rows[rowIndex]))
        {
            if (projectedCell.StartColumn != location.TableGridColumnIndex)
                continue;

            var paragraphIndex = location.TableParagraphIndex!.Value;
            return paragraphIndex >= 0 && paragraphIndex < projectedCell.Cell.Paragraphs.Count
                ? projectedCell.Cell.Paragraphs[paragraphIndex]
                : null;
        }

        return null;
    }

    /// <summary>
    /// Removes exactly the bookmark <em>instance</em> at <paramref name="location"/> — the one specific
    /// paragraph it targets — leaving any other paragraph that happens to carry the same name (a document
    /// can have duplicate bookmark names, e.g. imported from a source that didn't enforce uniqueness)
    /// untouched. Contrast with <see cref="RemoveBookmark"/>, which clears every paragraph sharing that
    /// name document-wide. Used by the Bookmark Manager's Delete action so removing one duplicate-named
    /// entry never silently destroys a different one. A null/empty name, or a location that no longer
    /// resolves, is a no-op.
    /// </summary>
    public static void RemoveBookmarkAt(TextDocument doc, BookmarkLocation location)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (string.IsNullOrEmpty(location.Name))
            return;

        if (ResolveLocation(doc, location) is { } paragraph)
            RemoveFromParagraphs(doc, [paragraph], location.Name);
    }
}
