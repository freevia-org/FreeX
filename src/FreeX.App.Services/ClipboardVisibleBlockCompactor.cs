using FreeX.App.Presentation.Editing;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>
/// Excel pastes what was copied as one solid block: the rows a filter hides are left out of a
/// copied range, and the areas of a multiple selection (such as Go To Special > Visible cells only)
/// are joined together, instead of leaving gaps at the paste destination. A multiple-selection copy
/// also pastes its formulas as values, as Excel does. A Cut keeps its source addresses, since it
/// moves them.
/// </summary>
public static class ClipboardVisibleBlockCompactor
{
    /// <summary>
    /// Returns the snapshot as the block a cell paste should write. The stored clipboard keeps its
    /// real source addresses (for the marquee, Paste Link, and the other source-address pastes);
    /// only the cell paste itself is compacted. Rows the filter hid at copy time have no captured
    /// cells, which is how they are recognised here.
    /// </summary>
    public static WorkbookClipboardSnapshot Compact(WorkbookClipboardSnapshot snapshot, string hostSheetName)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.IsCut)
            return snapshot;

        var range = snapshot.SourceRange;
        List<uint> rows;
        List<uint> cols;
        var multiArea = snapshot.SourceAreas is { Count: > 1 };
        if (multiArea)
        {
            if (!MultiRangeCopyPlanner.TryPlan(snapshot.SourceAreas!, out var layout) || layout is null)
                return snapshot;

            if (layout.Orientation == MultiRangeCopyOrientation.StackedRows)
            {
                rows = layout.OrderedAreas.SelectMany(area => Span(area.Start.Row, area.End.Row)).ToList();
                cols = Span(layout.OrderedAreas[0].Start.Col, layout.OrderedAreas[0].End.Col).ToList();
            }
            else
            {
                rows = Span(layout.OrderedAreas[0].Start.Row, layout.OrderedAreas[0].End.Row).ToList();
                cols = layout.OrderedAreas.SelectMany(area => Span(area.Start.Col, area.End.Col)).ToList();
            }
        }
        else
        {
            rows = Span(range.Start.Row, range.End.Row).ToList();
            cols = Span(range.Start.Col, range.End.Col).ToList();
        }

        var capturedRows = snapshot.Cells.Select(item => item.Source.Row).ToHashSet();
        var visibleRows = rows.Where(capturedRows.Contains).ToList();
        if (!multiArea && visibleRows.Count == rows.Count)
            return snapshot;
        if (visibleRows.Count == 0 || cols.Count == 0)
            return snapshot;

        var rowIndex = new Dictionary<uint, uint>();
        for (var i = 0; i < visibleRows.Count; i++)
            rowIndex[visibleRows[i]] = range.Start.Row + (uint)i;
        var colIndex = new Dictionary<uint, uint>();
        for (var i = 0; i < cols.Count; i++)
            colIndex[cols[i]] = range.Start.Col + (uint)i;

        CellAddress? Map(CellAddress address) =>
            rowIndex.TryGetValue(address.Row, out var row) && colIndex.TryGetValue(address.Col, out var col)
                ? new CellAddress(address.Sheet, row, col)
                : null;

        var cells = new List<(CellAddress Source, Cell Cell)>(snapshot.Cells.Count);
        foreach (var (source, cell) in snapshot.Cells)
        {
            if (Map(source) is not { } target)
                continue;

            var copy = cell.Clone();
            if (copy.FormulaText is { } formula)
            {
                if (multiArea)
                {
                    copy.FormulaText = null;
                    copy.Value = cell.Value;
                }
                else if (target != source)
                {
                    // Keep the array identity across the rewrite (as
                    // RowColumnShiftHelpers.SetFormulaTextPreservingArrayIdentity does).
                    var (arrayMode, legacyRows, legacyCols) = (copy.ArrayMode, copy.LegacyArrayRows, copy.LegacyArrayCols);
                    copy.FormulaText = FormulaRewriter.Rewrite(
                        formula,
                        new PasteOffsetOp((int)target.Row - (int)source.Row, (int)target.Col - (int)source.Col),
                        hostSheetName) ?? formula;
                    copy.ArrayMode = arrayMode;
                    copy.LegacyArrayRows = legacyRows;
                    copy.LegacyArrayCols = legacyCols;
                }
            }

            cells.Add((target, copy));
        }

        var pictures = snapshot.PictureCells
            .Select(item => (Map(item.Source), item.Snapshot))
            .Where(item => item.Item1 is not null)
            .Select(item => (item.Item1!.Value, item.Snapshot))
            .ToList();

        var compactRange = new GridRange(
            range.Start,
            new CellAddress(range.End.Sheet, range.Start.Row + (uint)visibleRows.Count - 1, range.Start.Col + (uint)cols.Count - 1));

        return snapshot with
        {
            SourceRange = compactRange,
            Cells = cells,
            PictureCells = pictures,
            SourceAreas = null,
            SourceSheet = snapshot.SourceSheet is null ? null : RemapRichContent(snapshot.SourceSheet, Map),
        };
    }

    private static IEnumerable<uint> Span(uint start, uint end)
    {
        for (var value = start; value <= end; value++)
            yield return value;
    }

    private static Sheet RemapRichContent(Sheet source, Func<CellAddress, CellAddress?> map)
    {
        var remapped = new Sheet(source.Id, source.Name);
        foreach (var region in source.MergedRegions)
        {
            if (map(region.Start) is { } start && map(region.End) is { } end &&
                end.Row - start.Row == region.End.Row - region.Start.Row &&
                end.Col - start.Col == region.End.Col - region.Start.Col)
            {
                remapped.AddMergedRegion(new GridRange(start, end));
            }
        }
        foreach (var rule in source.DataValidations)
            remapped.DataValidations.Add(rule);
        foreach (var rule in source.ConditionalFormats)
            remapped.ConditionalFormats.Add(rule);

        foreach (var (address, comment) in source.Comments)
        {
            if (map(address) is not { } target)
                continue;
            remapped.Comments[target] = comment;
            if (source.CommentAuthors.TryGetValue(address, out var author))
                remapped.CommentAuthors[target] = author;
            if (source.ShownComments.Contains(address))
                remapped.ShownComments.Add(target);
        }

        foreach (var (address, comment) in source.ThreadedComments)
            if (map(address) is { } target) remapped.ThreadedComments[target] = comment;
        foreach (var (address, runs) in source.RichTextRuns)
            if (map(address) is { } target) remapped.RichTextRuns[target] = runs;
        foreach (var (address, link) in source.Hyperlinks)
            if (map(address) is { } target) remapped.Hyperlinks[target] = link;
        foreach (var (address, metadata) in source.HyperlinkMetadata)
            if (map(address) is { } target) remapped.HyperlinkMetadata[target] = metadata;
        foreach (var (address, guide) in source.CellPhoneticGuides)
            if (map(address) is { } target) remapped.CellPhoneticGuides[target] = guide;

        return remapped;
    }
}
