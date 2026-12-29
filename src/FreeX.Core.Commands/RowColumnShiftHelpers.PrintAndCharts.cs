using Free.Shared.Drawing;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

internal static partial class RowColumnShiftHelpers
{
    internal static void ShiftPrintAreaRowsUp(Sheet sheet, uint start, uint count)
    {
        if (sheet.PrintAreas.Count == 0) return;
        sheet.SetPrintAreas(sheet.PrintAreas.Select(r => ShiftRangeRowsUp(r, start, count)));
    }

    internal static void ShiftPrintAreaRowsDown(Sheet sheet, uint start, uint count)
    {
        if (sheet.PrintAreas.Count == 0) return;
        sheet.SetPrintAreas(sheet.PrintAreas.Select(r => ShiftRangeRowsDown(r, start, count))
            .Where(r => r.HasValue).Select(r => r!.Value));
    }

    internal static void ShiftPrintAreaColumnsUp(Sheet sheet, uint start, uint count)
    {
        if (sheet.PrintAreas.Count == 0) return;
        sheet.SetPrintAreas(sheet.PrintAreas.Select(r => ShiftRangeColumnsUp(r, start, count)));
    }

    internal static void ShiftPrintAreaColumnsDown(Sheet sheet, uint start, uint count)
    {
        if (sheet.PrintAreas.Count == 0) return;
        sheet.SetPrintAreas(sheet.PrintAreas.Select(r => ShiftRangeColumnsDown(r, start, count))
            .Where(r => r.HasValue).Select(r => r!.Value));
    }

    // NOTE: chart hosting is per-sheet (Sheet.Charts) but a chart's DataRange/verbatim
    // formulas may reference a *different* sheet (e.g. a chart on "Dashboard" plotting
    // data on "Data"). All of the Capture/Restore/Shift/Rewrite helpers below therefore
    // iterate every sheet in the workbook — not just the sheet being structurally edited —
    // so a chart hosted anywhere still has its references corrected when the sheet its
    // DataRange/verbatim formulas point at is edited. This mirrors the workbook-wide walk
    // already used by RewriteAllFormulas and ShiftNamedRangeRowsUp/etc.

    /// <summary>
    /// Snapshot of a single sheet's charts' DataRange values, keyed by the hosting sheet
    /// so <see cref="RestoreChartDataRanges(Workbook, List{ChartDataRangeWorkbookSnapshot}?)"/>
    /// can restore each chart on its own sheet.
    /// </summary>
    internal sealed class ChartDataRangeWorkbookSnapshot
    {
        public required SheetId HostSheet { get; init; }
        public required List<GridRange> Ranges { get; init; }
    }

    internal static List<ChartDataRangeWorkbookSnapshot> CaptureChartDataRanges(Workbook workbook)
    {
        var result = new List<ChartDataRangeWorkbookSnapshot>(workbook.Sheets.Count);
        foreach (var s in workbook.Sheets)
        {
            if (s.Charts.Count == 0) continue;
            result.Add(new ChartDataRangeWorkbookSnapshot
            {
                HostSheet = s.Id,
                Ranges = s.Charts.Select(c => c.DataRange).ToList()
            });
        }
        return result;
    }

    internal static void RestoreChartDataRanges(Workbook workbook, List<ChartDataRangeWorkbookSnapshot>? snapshot)
    {
        if (snapshot is null) return;
        foreach (var entry in snapshot)
        {
            var sheet = workbook.GetSheet(entry.HostSheet);
            if (sheet is null) continue;
            for (int i = 0; i < sheet.Charts.Count && i < entry.Ranges.Count; i++)
                sheet.Charts[i].DataRange = entry.Ranges[i];
        }
    }

    internal static void ShiftChartRowsUp(Workbook workbook, SheetId sheetId, uint start, uint count)
    {
        foreach (var s in workbook.Sheets)
            foreach (var chart in s.Charts)
                if (chart.DataRange.Start.Sheet == sheetId)
                    chart.DataRange = ShiftRangeRowsUp(chart.DataRange, start, count);
    }

    internal static void ShiftChartRowsDown(Workbook workbook, SheetId sheetId, uint start, uint count)
    {
        foreach (var s in workbook.Sheets)
            foreach (var chart in s.Charts)
                if (chart.DataRange.Start.Sheet == sheetId)
                {
                    var shifted = ShiftRangeRowsDown(chart.DataRange, start, count);
                    chart.DataRange = shifted ?? CollapseDeletedChartRowRange(chart.DataRange, start);
                }
    }

    /// <summary>
    /// ShiftRangeRowsDown returns <see langword="null"/> only when the deleted rows fully
    /// consumed <paramref name="original"/> (no row of it survives). <see cref="ChartModel.DataRange"/>
    /// is a non-nullable <see cref="GridRange"/> — unlike a cell formula, which can become a
    /// literal <c>#REF!</c> error — so there is no way to express "this chart's source is gone"
    /// in the current model (that would require a model-level change beyond this file's scope).
    /// Leaving <paramref name="original"/> completely unchanged (the prior behavior) is worse
    /// than this: because every row below the deleted band has since shifted up, the stale
    /// multi-row/-column extent would silently alias whatever unrelated data now occupies that
    /// entire coordinate window. Collapsing to a single row at the delete boundary — the first
    /// row now occupying that position after the shift — keeps <c>DataRange</c> valid and
    /// anchored at one deterministic location instead of a whole stale block
    /// (R44-commands-insert-delete-shift-3-3).
    /// </summary>
    private static GridRange CollapseDeletedChartRowRange(GridRange original, uint start)
    {
        var row = Math.Min(start, CellAddress.MaxRow);
        return new GridRange(
            new CellAddress(original.Start.Sheet, row, original.Start.Col),
            new CellAddress(original.End.Sheet,   row, original.End.Col));
    }

    internal static void ShiftChartColumnsUp(Workbook workbook, SheetId sheetId, uint start, uint count)
    {
        foreach (var s in workbook.Sheets)
            foreach (var chart in s.Charts)
                if (chart.DataRange.Start.Sheet == sheetId)
                    chart.DataRange = ShiftRangeColumnsUp(chart.DataRange, start, count);
    }

    internal static void ShiftChartColumnsDown(Workbook workbook, SheetId sheetId, uint start, uint count)
    {
        foreach (var s in workbook.Sheets)
            foreach (var chart in s.Charts)
                if (chart.DataRange.Start.Sheet == sheetId)
                {
                    var shifted = ShiftRangeColumnsDown(chart.DataRange, start, count);
                    chart.DataRange = shifted ?? CollapseDeletedChartColumnRange(chart.DataRange, start);
                }
    }

    /// <summary>
    /// Excel does not drop a chart series whose value column is deleted: the series stays, with its
    /// name and values turned into <c>#REF!</c> (and Excel warns about the broken reference). This
    /// gives each affected column-oriented chart an explicit column mapping for every series (so the
    /// mapping shift drops just the deleted ones and the survivors keep their identities) and a
    /// verbatim <c>#REF!</c> series for each deleted one -- the same shape FreeX loads from an Excel
    /// file saved after such a delete. Charts whose category column is deleted, that lose every
    /// series, or that already carry column mappings or verbatim/embedded series data keep the old
    /// behavior.
    /// </summary>
    internal static List<ChartSeriesBeforeReferenceErrors>? KeepDeletedChartSeriesAsReferenceErrors(Workbook workbook, Sheet dataSheet, uint start, uint count)
    {
        List<ChartSeriesBeforeReferenceErrors>? previous = null;
        var end = start + count - 1;
        var sheetReference = SheetNameFormatter.QuoteIfNeeded(dataSheet.Name);
        foreach (var hostSheet in workbook.Sheets)
        foreach (var chart in hostSheet.Charts)
        {
            var range = chart.DataRange;
            // A chart loaded with each series' column (a combo chart, say) is handled too: its
            // mappings name the series, and the deleted ones are kept the same way.
            if (range.Start.Sheet != dataSheet.Id || chart.SeriesInRows || chart.IsPivotChart ||
                chart.Type is ChartType.Scatter or ChartType.Bubble or ChartType.Stock ||
                chart.VerbatimSeriesFormulas is { Count: > 0 } || chart.EmbeddedSeriesData is { Count: > 0 })
            {
                continue;
            }

            var hasCategoryColumn = chart.FirstColIsCategories && range.End.Col > range.Start.Col;
            if (hasCategoryColumn && range.Start.Col >= start && range.Start.Col <= end)
            {
                // Excel keeps the series whose columns survive and drops only the categories
                // (=SERIES(Data!$C$1,,Data!$C$2:$C$4,1)). Without this the shifted range's first
                // surviving column was taken for categories, leaving no series, so the chart was
                // saved with its stale source ranges.
                if (range.End.Col > end)
                {
                    (previous ??= []).Add(new(chart, chart.SeriesColumnMappings, chart.VerbatimSeriesFormulas, FirstColIsCategories: true));
                    chart.FirstColIsCategories = false;
                }

                continue;
            }

            var dataStart = hasCategoryColumn ? range.Start.Col + 1 : range.Start.Col;
            // Mappings that don't all lie in the series columns don't say which series a column
            // holds, so those charts keep the older handling.
            if (chart.SeriesColumnMappings.Any(mapping => mapping.ValueColumn < dataStart || mapping.ValueColumn > range.End.Col))
                continue;

            var series = ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, dataStart, range.End.Col);
            var deleted = series.Where(item => item.Column >= start && item.Column <= end).ToList();
            if (deleted.Count == 0)
                continue;

            // Every series deleted (a pie of one column, say): Excel still keeps them, with #REF!
            // names and values over the categories that are left, so they name their categories too.
            var firstDataRow = range.Start.Row + (chart.FirstRowIsHeader ? 1u : 0u);
            var categories = deleted.Count == series.Count && hasCategoryColumn && firstDataRow <= range.End.Row
                ? $"{sheetReference}!${CellAddress.NumberToColumnName(range.Start.Col)}${firstDataRow}:${CellAddress.NumberToColumnName(range.Start.Col)}${range.End.Row}"
                : null;
            if (deleted.Count == series.Count && categories is null)
                continue;

            (previous ??= []).Add(new(chart, chart.SeriesColumnMappings, chart.VerbatimSeriesFormulas));
            chart.SeriesColumnMappings = series
                .Select(item => new ChartSeriesColumnMapping(item.SeriesIndex, item.Column))
                .ToList();
            chart.VerbatimSeriesFormulas = deleted
                .Select(item => new ChartSeriesVerbatimFormulas(
                    item.SeriesIndex,
                    ValFormula: sheetReference + "!#REF!",
                    CatFormula: categories,
                    TxFormula: chart.FirstRowIsHeader ? sheetReference + "!#REF!" : null,
                    ValCacheXml: firstDataRow <= range.End.Row ? ChartSeriesCache.Of(dataSheet, new GridRange(new CellAddress(dataSheet.Id, firstDataRow, item.Column), new CellAddress(dataSheet.Id, range.End.Row, item.Column)), numeric: true) : null,
                    TxCacheXml: chart.FirstRowIsHeader ? ChartSeriesCache.Of(dataSheet, new GridRange(new CellAddress(dataSheet.Id, range.Start.Row, item.Column), new CellAddress(dataSheet.Id, range.Start.Row, item.Column)), numeric: false) : null))
                .ToList();
        }

        return previous;
    }

    /// <summary>
    /// Checked in Excel: each chart series refers to its own cells, so a row inserted inside a chart
    /// whose series run in rows, or a column inserted inside a scatter or bubble chart's data, moves
    /// the series after it and adds none (a bubble chart's sizes move to the next column with it).
    /// FreeX derives those charts' series from the data range, which widened over the inserted cells
    /// and so plotted them as an extra, empty series (or read a bubble's sizes from them). Before such
    /// an insert, the chart is stored as independently referenced series (as editing a single series
    /// already does), whose references the insert's formula rewrite then moves. Charts that already
    /// carry series references are left alone. Undo with <see cref="RestoreChartSeriesReferences"/>.
    /// <para>
    /// Deletes follow the same rule (also checked in Excel): deleting row 3 of that row-series chart
    /// leaves three series, the middle one now =SERIES(...,#REF!,...), and deleting the scatter's
    /// column C keeps its second series as #REF!; a bubble chart whose sizes column is deleted keeps
    /// its series with #REF! sizes. FreeX dropped those series (the bubble chart saved with none);
    /// with explicit references the delete's rewrite turns the deleted ones into #REF! instead.
    /// </para>
    /// </summary>
    internal static List<Action>? GiveChartSeriesReferencesBeforeInteriorEdit(Workbook workbook, Sheet dataSheet, bool rows, uint start, bool deleting = false)
    {
        List<Action>? restores = null;
        foreach (var hostSheet in workbook.Sheets)
        foreach (var chart in hostSheet.Charts)
        {
            var range = chart.DataRange;
            var xy = chart.Type is ChartType.Scatter or ChartType.Bubble;
            if (range.Start.Sheet != dataSheet.Id || chart.IsPivotChart || chart.Type == ChartType.Stock ||
                (!xy && !chart.SeriesInRows) || chart.SeriesColumnMappings.Count > 0 ||
                chart.VerbatimSeriesFormulas is { Count: > 0 } || chart.EmbeddedSeriesData is { Count: > 0 })
            {
                continue;
            }

            // The axis the series run along: an insert there splits the series apart; an insert
            // across it only lengthens every series, which the widened range already describes.
            if (chart.SeriesInRows != rows)
                continue;
            var (first, last) = rows ? (range.Start.Row, range.End.Row) : (range.Start.Col, range.End.Col);
            // An insert at the first row or column only moves the series; deleting it (an XY chart's
            // X values, say) turns that series reference into #REF!, as Excel does.
            if ((deleting ? start < first : start <= first) || start > last)
                continue;

            if (xy)
            {
                var conversion = ChartXySeriesReferenceConversion.Convert(chart, dataSheet, hostSheet);
                (restores ??= []).Add(() => conversion.Restore(chart));
            }
            else
            {
                var conversion = ChartRowSeriesReferenceConversion.Convert(chart, dataSheet, hostSheet);
                (restores ??= []).Add(() => conversion.Restore(chart));
            }
        }

        return restores;
    }

    /// <summary>
    /// Checked in Excel: deleting every column of a chart's data, or every row of its points, keeps
    /// the chart with its series as #REF! (=SERIES(Data!$B$1,Data!#REF!,Data!#REF!,1) for the rows).
    /// A chart described only by its data range has nothing left to describe then: FreeX wrote the
    /// source file's stale chart parts beside it, or none. Before such a delete, the chart is stored
    /// as independently referenced series, which the delete's formula rewrite turns into #REF!.
    /// Charts that already carry such references are left alone. Undo with
    /// <see cref="RestoreChartSeriesReferences"/>.
    /// </summary>
    /// <summary>
    /// Before a delete, stores what each chart series that is its own reference into the deleted
    /// band shows now (values, categories, sizes, name) as that reference's cache. A reference the
    /// delete turns into #REF! keeps showing those, as in Excel; one that still resolves is written
    /// from the cells anyway. Without this, a series whose cache came from the file kept the
    /// file's values, which an earlier delete may already have made stale (a #REF! series with six
    /// values against five categories). Runs before the cells move.
    /// </summary>
    internal static List<Action>? CacheChartSeriesReferencesBeforeDelete(Workbook workbook, Sheet dataSheet, bool rows, uint start, uint count)
    {
        List<Action>? restores = null;
        var end = start + count - 1;
        var sheetIds = workbook.Sheets.ToDictionary(sheet => sheet.Name, sheet => sheet.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var hostSheet in workbook.Sheets)
        foreach (var chart in hostSheet.Charts)
        {
            if (chart.VerbatimSeriesFormulas is not { Count: > 0 } formulas)
                continue;

            for (var i = 0; i < formulas.Count; i++)
            {
                var entry = formulas[i];
                var updated = entry with
                {
                    ValCacheXml = CacheOf(entry.ValFormula, numeric: true) ?? entry.ValCacheXml,
                    CatCacheXml = CacheOf(entry.CatFormula, numeric: null) ?? entry.CatCacheXml,
                    BubbleSizeCacheXml = CacheOf(entry.BubbleSizeFormula, numeric: true) ?? entry.BubbleSizeCacheXml,
                    TxCacheXml = CacheOf(entry.TxFormula, numeric: false) ?? entry.TxCacheXml,
                };
                // A part already #REF! (deleted earlier) keeps one cached value per point of the parts
                // that still resolve: deleting some of their points drops the same points from it,
                // so a #REF! pie keeps a slice per category.
                if ((PointsDeletedFrom(entry.CatFormula) ?? PointsDeletedFrom(entry.ValFormula) ?? PointsDeletedFromDataRange()) is { } dropped)
                {
                    // Without a cache of its own, a #REF! part shows the values the chart last drew.
                    var shown = chart.EmbeddedSeriesData?.FirstOrDefault(series => series.SeriesIndex == entry.SeriesIndex);
                    updated = updated with
                    {
                        ValCacheXml = IsReferenceError(entry.ValFormula)
                            ? ChartSeriesCache.WithoutPoints(updated.ValCacheXml ?? ChartSeriesCache.OfNumbers(shown?.Values), dropped)
                            : updated.ValCacheXml,
                        CatCacheXml = IsReferenceError(entry.CatFormula)
                            ? ChartSeriesCache.WithoutPoints(updated.CatCacheXml ?? ChartSeriesCache.OfCategories(shown?.Categories), dropped)
                            : updated.CatCacheXml,
                        BubbleSizeCacheXml = IsReferenceError(entry.BubbleSizeFormula)
                            ? ChartSeriesCache.WithoutPoints(updated.BubbleSizeCacheXml ?? ChartSeriesCache.OfNumbers(shown?.SizeValues), dropped)
                            : updated.BubbleSizeCacheXml,
                    };
                }
                if (updated == entry)
                    continue;

                formulas[i] = updated;
                (restores ??= []).Add(() =>
                {
                    if (chart.VerbatimSeriesFormulas is not { } current)
                        return;
                    var position = current.FindIndex(item => item.SeriesIndex == entry.SeriesIndex);
                    if (position >= 0)
                    {
                        current[position] = current[position] with
                        {
                            ValCacheXml = entry.ValCacheXml,
                            CatCacheXml = entry.CatCacheXml,
                            BubbleSizeCacheXml = entry.BubbleSizeCacheXml,
                            TxCacheXml = entry.TxCacheXml,
                        };
                    }
                });
            }

            // Which points (offsets into the series) a delete across the points of this
            // reference removes, when it is a single row or column on the data sheet.
            (int Start, int Count, int Total)? PointsDeletedFrom(string? formula) =>
                formula is not null && TryParseSeriesReference(formula, hostSheet.Id, sheetIds, out var range)
                    ? PointsDeletedFromRange(range)
                    : null;

            // A chart whose categories still come from its data range (a series kept as #REF! by an
            // earlier column delete): its points are the rows below the header.
            (int Start, int Count, int Total)? PointsDeletedFromDataRange()
            {
                var range = chart.DataRange;
                if (chart.SeriesInRows || !rows || range.Start.Sheet != dataSheet.Id)
                    return null;
                var firstRow = range.Start.Row + (chart.FirstRowIsHeader ? 1u : 0u);
                return firstRow > range.End.Row
                    ? null
                    : PointsDeletedFromRange(new GridRange(
                        new CellAddress(dataSheet.Id, firstRow, range.Start.Col),
                        new CellAddress(dataSheet.Id, range.End.Row, range.Start.Col)));
            }

            (int Start, int Count, int Total)? PointsDeletedFromRange(GridRange range)
            {
                if (range.Start.Sheet != dataSheet.Id)
                    return null;

                // The points run along the delete only when the reference is one column (rows deleted)
                // or one row (columns deleted).
                if (rows ? range.Start.Col != range.End.Col : range.Start.Row != range.End.Row)
                    return null;

                var (low, high) = rows ? (range.Start.Row, range.End.Row) : (range.Start.Col, range.End.Col);
                if (end < low || start > high)
                    return null;

                var first = Math.Max(start, low);
                var last = Math.Min(end, high);
                return ((int)(first - low), (int)(last - first + 1), (int)(high - low + 1));
            }

            static bool IsReferenceError(string? formula) =>
                formula?.Contains("#REF!", StringComparison.Ordinal) == true;

            // numeric: true for values, false for a name, null for categories (numbers if every
            // filled cell is one, text otherwise).
            string? CacheOf(string? formula, bool? numeric)
            {
                if (formula is null || !TryParseSeriesReference(formula, hostSheet.Id, sheetIds, out var range) ||
                    range.Start.Sheet != dataSheet.Id)
                {
                    return null;
                }

                var (low, high) = rows ? (range.Start.Row, range.End.Row) : (range.Start.Col, range.End.Col);
                if (end < low || start > high)
                    return null;

                return ChartSeriesCache.Of(dataSheet, range, numeric);
            }
        }

        return restores;
    }

    /// <summary>A single-area chart series reference, such as <c>'Data'!$B$2:$B$6</c>.</summary>
    private static bool TryParseSeriesReference(string formula, SheetId hostSheet, Dictionary<string, SheetId> sheetIds, out GridRange range)
    {
        range = default;
        var text = formula.Trim();
        if (text.StartsWith('=')) text = text[1..];
        var bang = text.LastIndexOf('!');
        var sheet = hostSheet;
        if (bang >= 0)
        {
            var name = text[..bang];
            if (name.Length > 1 && name[0] == '\'' && name[^1] == '\'')
                name = name[1..^1].Replace("''", "'", StringComparison.Ordinal);
            if (name.Contains(',') || name.StartsWith('[') || !sheetIds.TryGetValue(name, out sheet))
                return false;
            text = text[(bang + 1)..];
        }

        var parts = text.Replace("$", "", StringComparison.Ordinal).Split(':');
        if (parts.Length is < 1 or > 2 ||
            !CellAddress.TryParse(parts[0], sheet, out var first) ||
            !CellAddress.TryParse(parts[^1], sheet, out var last))
        {
            return false;
        }

        range = new GridRange(first, last);
        return true;
    }

    internal static List<Action>? GiveChartSeriesReferencesBeforeWholeDataDelete(Workbook workbook, Sheet dataSheet, bool rows, uint start, uint count)
    {
        List<Action>? restores = null;
        var end = start + count - 1;
        foreach (var hostSheet in workbook.Sheets)
        foreach (var chart in hostSheet.Charts)
        {
            var range = chart.DataRange;
            if (range.Start.Sheet != dataSheet.Id || chart.IsPivotChart || chart.Type == ChartType.Stock ||
                chart.VerbatimSeriesFormulas is { Count: > 0 } || chart.EmbeddedSeriesData is { Count: > 0 })
            {
                continue;
            }

            // The points run down the rows of a column-series chart (across the columns of a
            // row-series one), after the header.
            var pointsDownRows = !chart.SeriesInRows;
            var (first, last) = rows
                ? (range.Start.Row + (pointsDownRows && chart.FirstRowIsHeader ? 1u : 0u), range.End.Row)
                : (range.Start.Col + (!pointsDownRows && chart.FirstRowIsHeader ? 1u : 0u), range.End.Col);
            if (first > last || start > first || end < last)
                continue;

            if (chart.Type is ChartType.Scatter or ChartType.Bubble)
            {
                var conversion = ChartXySeriesReferenceConversion.Convert(chart, dataSheet, hostSheet);
                (restores ??= []).Add(() => conversion.Restore(chart));
            }
            else if (chart.SeriesInRows)
            {
                var conversion = ChartRowSeriesReferenceConversion.Convert(chart, dataSheet, hostSheet);
                (restores ??= []).Add(() => conversion.Restore(chart));
            }
            else
            {
                var conversion = ChartColumnSeriesReferenceConversion.Convert(chart, dataSheet, hostSheet);
                (restores ??= []).Add(() => conversion.Restore(chart));
            }
        }

        return restores;
    }

    internal static void RestoreChartSeriesReferences(List<Action>? restores)
    {
        if (restores is null)
            return;
        for (var i = restores.Count - 1; i >= 0; i--)
            restores[i]();
    }

    /// <summary>
    /// Cutting and pasting a block that holds a whole series' values (or its categories, or its
    /// name cell) moves that series' reference with it in Excel, even when the chart's other data
    /// stays put: cutting D2:D4 to H2:H4 turns a pie's =SERIES(...,Data!$C$2:$C$4,Data!$D$2:$D$4,1)
    /// into =SERIES(...,Data!$C$2:$C$4,Data!$H$2:$H$4,1). A chart described only by one data range
    /// cannot say that, so this gives each such series an explicit reference to the cells it reads
    /// now; the move's chart-formula rewrite then carries those references to the destination.
    /// Charts whose whole data range moves (handled by translating the range), and charts that
    /// already carry explicit series references, are left alone. Undo with
    /// <see cref="RestoreChartSeriesBeforeReferenceErrors"/>.
    /// </summary>
    internal static List<ChartSeriesBeforeReferenceErrors>? GiveMovedChartSeriesExplicitReferences(Workbook workbook, Sheet dataSheet, GridRange source)
    {
        List<ChartSeriesBeforeReferenceErrors>? previous = null;
        var sheetReference = SheetNameFormatter.QuoteIfNeeded(dataSheet.Name);
        foreach (var hostSheet in workbook.Sheets)
        foreach (var chart in hostSheet.Charts)
        {
            var range = chart.DataRange;
            if (range.Start.Sheet != dataSheet.Id || chart.SeriesInRows || chart.IsPivotChart ||
                chart.Type is ChartType.Scatter or ChartType.Bubble or ChartType.Stock ||
                chart.SeriesColumnMappings.Count > 0 ||
                chart.VerbatimSeriesFormulas is { Count: > 0 } || chart.EmbeddedSeriesData is { Count: > 0 })
            {
                continue;
            }

            if (Covers(range.Start.Col, range.End.Col, range.Start.Row, range.End.Row))
                continue;

            var firstDataRow = range.Start.Row + (chart.FirstRowIsHeader ? 1u : 0u);
            if (firstDataRow > range.End.Row)
                continue;

            var hasCategoryColumn = chart.FirstColIsCategories && range.End.Col > range.Start.Col;
            var categoriesMove = hasCategoryColumn && Covers(range.Start.Col, range.Start.Col, firstDataRow, range.End.Row);
            var dataStart = hasCategoryColumn ? range.Start.Col + 1 : range.Start.Col;
            var series = ChartSeriesColumnPolicy.GetCurrentSeriesColumns(chart, dataStart, range.End.Col);
            var formulas = new List<ChartSeriesVerbatimFormulas>();
            foreach (var item in series)
            {
                var valuesMove = Covers(item.Column, item.Column, firstDataRow, range.End.Row);
                var nameMoves = chart.FirstRowIsHeader && Covers(item.Column, item.Column, range.Start.Row, range.Start.Row);
                if (!valuesMove && !nameMoves && !categoriesMove)
                    continue;

                formulas.Add(new ChartSeriesVerbatimFormulas(
                    item.SeriesIndex,
                    ValFormula: valuesMove ? Reference(item.Column, firstDataRow, item.Column, range.End.Row) : null,
                    CatFormula: categoriesMove ? Reference(range.Start.Col, firstDataRow, range.Start.Col, range.End.Row) : null,
                    TxFormula: nameMoves ? Reference(item.Column, range.Start.Row, item.Column, range.Start.Row) : null));
            }

            if (formulas.Count == 0)
                continue;

            (previous ??= []).Add(new(chart, chart.SeriesColumnMappings, chart.VerbatimSeriesFormulas));
            chart.SeriesColumnMappings = series
                .Select(item => new ChartSeriesColumnMapping(item.SeriesIndex, item.Column))
                .ToList();
            chart.VerbatimSeriesFormulas = formulas;
        }

        return previous;

        bool Covers(uint firstCol, uint lastCol, uint firstRow, uint lastRow) =>
            source.Start.Sheet == dataSheet.Id &&
            source.Start.Col <= firstCol && lastCol <= source.End.Col &&
            source.Start.Row <= firstRow && lastRow <= source.End.Row;

        string Reference(uint firstCol, uint firstRow, uint lastCol, uint lastRow)
        {
            var start = $"${CellAddress.NumberToColumnName(firstCol)}${firstRow}";
            var end = $"${CellAddress.NumberToColumnName(lastCol)}${lastRow}";
            return sheetReference + "!" + (start == end ? start : start + ":" + end);
        }
    }

    internal sealed record ChartSeriesBeforeReferenceErrors(
        ChartModel Chart,
        List<ChartSeriesColumnMapping> SeriesColumnMappings,
        List<ChartSeriesVerbatimFormulas>? VerbatimSeriesFormulas,
        bool? FirstColIsCategories = null);

    /// <summary>Undo for <see cref="KeepDeletedChartSeriesAsReferenceErrors"/>.</summary>
    internal static void RestoreChartSeriesBeforeReferenceErrors(List<ChartSeriesBeforeReferenceErrors>? previous)
    {
        foreach (var entry in previous ?? [])
        {
            entry.Chart.SeriesColumnMappings = entry.SeriesColumnMappings;
            entry.Chart.VerbatimSeriesFormulas = entry.VerbatimSeriesFormulas;
            if (entry.FirstColIsCategories is { } firstColIsCategories)
                entry.Chart.FirstColIsCategories = firstColIsCategories;
        }
    }

    /// <summary>Column analogue of <see cref="CollapseDeletedChartRowRange"/>.</summary>
    private static GridRange CollapseDeletedChartColumnRange(GridRange original, uint start)
    {
        var col = Math.Min(start, CellAddress.MaxCol);
        return new GridRange(
            new CellAddress(original.Start.Sheet, original.Start.Row, col),
            new CellAddress(original.End.Sheet,   original.End.Row,   col));
    }

    // ── Chart drawing-position shifting (R86-commands-insert-move-refadjust-5-1) ─────────────────
    // Unlike DataRange (a cell reference, shifted above), ChartModel.Left/Top are absolute pixel
    // coordinates on the chart's OWN hosting sheet's canvas (see XlsxWorksheetChartWriter.ToAnchorMarker,
    // which converts them into a from-cell+offset marker by walking cumulative row/column sizes from
    // the sheet origin at SAVE time). Before this fix, no insert/delete command ever touched
    // Left/Top, so a chart anchored below/right of an inserted or deleted row/column band stayed
    // fixed on the canvas while the data it plots moved underneath it. A chart whose
    // DrawingAnchorKind is Absolute ("Don't move or size with cells") is deliberately excluded —
    // Excel keeps that kind fixed to the page, not to the underlying cells.
    // Only the chart's OWN hosting sheet matters here (unlike DataRange, Left/Top cannot reference
    // another sheet), so callers pass the single already-resolved Sheet, not the whole Workbook.

    internal sealed class ChartPositionSnapshot
    {
        public required ChartModel Chart { get; init; }
        public required double Left { get; init; }
        public required double Top { get; init; }
        public double Width { get; init; }
        public double Height { get; init; }
    }

    /// <summary>
    /// Cumulative pixel size of every row/column strictly before <paramref name="index"/> (1-based),
    /// mirroring XlsxWorksheetChartWriter.ToAnchorMarker's cumulative walk closely enough to locate a
    /// chart relative to a structural-edit boundary (hidden-row/column zeroing is intentionally not
    /// modeled here — a documented simplification for this position-only shift, distinct from the
    /// writer's own save-time marker computation).
    /// </summary>
    private static double CumulativeSize(IEnumerable<KeyValuePair<uint, double>> customSizes, double defaultSize, uint index)
    {
        if (index <= 1) return 0;
        var total = (double)(index - 1) * defaultSize;
        foreach (var (i, size) in customSizes)
            if (i < index) total += size - defaultSize;
        return Math.Max(0, total);
    }

    /// <summary>Cumulative pixel height of every row strictly before <paramref name="row"/> (1-based) —
    /// the row's own top edge. Shared by ResizeSpanForShift (RowColumnShiftHelpers.AddressState.cs) for
    /// picture/shape/textbox "size with cells" resizing.</summary>
    private static double CumulativeRowTop(Sheet sheet, uint row) =>
        CumulativeSize(sheet.RowHeights, sheet.DefaultRowHeight, row);

    /// <summary>Column analogue of <see cref="CumulativeRowTop"/> — the column's own left edge, in the
    /// same pixel unit (Excel's width * 7 + 5) as ChartModel.Left.</summary>
    private static double CumulativeColumnLeft(Sheet sheet, uint col) =>
        CumulativeSize(
            sheet.ColumnWidths.Select(kv => new KeyValuePair<uint, double>(kv.Key, ExcelColumnWidthConverter.ColumnWidthToPixels(kv.Value))),
            ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.DefaultColumnWidth), col);

    // A two-cell anchor can explicitly request absolute positioning through editAs. Its
    // physical XML element remains twoCellAnchor even though it must not move with cells.
    // "Move and size with cells": a two-cell anchor whose editAs is omitted or twoCell.
    private static bool ChartSizesWithCells(ChartModel chart) =>
        chart.DrawingAnchorKind == ChartDrawingAnchorKind.TwoCell &&
        chart.DrawingAnchorEditAs is null or ChartDrawingAnchorEditAs.TwoCell;

    // A sized chart loses the part of the deleted band that lay inside it (its original span is
    // [start, end)); Excel keeps a chart at least one point tall or wide.
    private static double ShrinkSpan(double start, double end, double bandStart, double bandEnd, double size)
    {
        var overlap = Math.Min(end, bandEnd) - Math.Max(start, bandStart);
        return overlap <= 0 ? size : Math.Max(1.0, size - overlap);
    }

    private static bool ChartMovesWithCells(ChartModel chart) =>
        chart.DrawingAnchorKind != ChartDrawingAnchorKind.Absolute &&
        !(chart.DrawingAnchorKind == ChartDrawingAnchorKind.TwoCell &&
          chart.DrawingAnchorEditAs == ChartDrawingAnchorEditAs.Absolute);

    /// <summary>
    /// Row insert: a chart anchored at/below <paramref name="start"/> (using the row heights as they
    /// stand at call time — rows before <paramref name="start"/> are untouched by a row insert, so
    /// this is safe to call either before or after sheet.RowHeights itself has been re-keyed) has its
    /// Top pushed down by the inserted band's height so it stays visually below the data that moved
    /// under it, matching Excel's "move and size with cells" twoCellAnchor behavior.
    /// </summary>
    internal static void ShiftChartPositionRowsUp(Sheet sheet, uint start, uint count)
    {
        if (sheet.Charts.Count == 0) return;
        var insertedHeight = count * sheet.DefaultRowHeight;
        if (insertedHeight <= 0) return;
        var boundary = CumulativeSize(sheet.RowHeights, sheet.DefaultRowHeight, start);
        foreach (var chart in sheet.Charts)
        {
            if (ChartMovesWithCells(chart) && chart.Top >= boundary)
                chart.Top += insertedHeight;
            else if (ChartSizesWithCells(chart) && chart.Top < boundary && boundary < chart.Top + chart.Height)
                chart.Height += insertedHeight; // rows inserted inside the chart stretch it, as in Excel
        }
    }

    /// <summary>
    /// Row delete: analogous to <see cref="ShiftChartPositionRowsUp"/>, but the deleted band's height
    /// must be measured from <paramref name="originalRowHeights"/>/<paramref name="originalDefaultRowHeight"/>
    /// captured BEFORE sheet.RowHeights was re-keyed for the delete (the deleted rows' own heights are
    /// gone from the live dictionary by the time callers can reach this). A chart anchored inside the
    /// deleted band collapses to the delete boundary — mirroring <see cref="CollapseDeletedChartRowRange"/>'s
    /// #REF!-vs-drop rationale, since Left/Top has no way to express "this chart's anchor is gone".
    /// </summary>
    internal static void ShiftChartPositionRowsDown(
        Sheet sheet, uint start, uint count,
        IEnumerable<KeyValuePair<uint, double>> originalRowHeights, double originalDefaultRowHeight)
    {
        if (sheet.Charts.Count == 0) return;
        var bandTop = CumulativeSize(originalRowHeights, originalDefaultRowHeight, start);
        var bandBottom = CumulativeSize(originalRowHeights, originalDefaultRowHeight, start + count);
        var removedHeight = bandBottom - bandTop;
        if (removedHeight <= 0) return;
        foreach (var chart in sheet.Charts)
        {
            if (!ChartMovesWithCells(chart)) continue;
            var top = chart.Top;
            var bottom = top + chart.Height;
            if (chart.Top >= bandBottom)
                chart.Top -= removedHeight;
            else if (chart.Top >= bandTop)
                chart.Top = bandTop;
            if (ChartSizesWithCells(chart))
                chart.Height = ShrinkSpan(top, bottom, bandTop, bandBottom, chart.Height);
        }
    }

    /// <summary>Column analogue of <see cref="ShiftChartPositionRowsUp"/>. Widths use the same Excel pixel rule
    /// character-to-pixel factor as XlsxWorksheetChartWriter.ToAnchorMarker so the comparison against
    /// Left (already in that pixel unit) is consistent.</summary>
    internal static void ShiftChartPositionColumnsUp(Sheet sheet, uint start, uint count)
    {
        if (sheet.Charts.Count == 0) return;
        var insertedWidth = count * ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.DefaultColumnWidth);
        if (insertedWidth <= 0) return;
        var boundary = CumulativeSize(
            sheet.ColumnWidths.Select(kv => new KeyValuePair<uint, double>(kv.Key, ExcelColumnWidthConverter.ColumnWidthToPixels(kv.Value))),
            ExcelColumnWidthConverter.ColumnWidthToPixels(sheet.DefaultColumnWidth), start);
        foreach (var chart in sheet.Charts)
        {
            if (ChartMovesWithCells(chart) && chart.Left >= boundary)
                chart.Left += insertedWidth;
            else if (ChartSizesWithCells(chart) && chart.Left < boundary && boundary < chart.Left + chart.Width)
                chart.Width += insertedWidth; // columns inserted inside the chart widen it, as in Excel
        }
    }

    /// <summary>Column analogue of <see cref="ShiftChartPositionRowsDown"/>.</summary>
    internal static void ShiftChartPositionColumnsDown(
        Sheet sheet, uint start, uint count,
        IEnumerable<KeyValuePair<uint, double>> originalColumnWidths, double originalDefaultColumnWidth)
    {
        if (sheet.Charts.Count == 0) return;
        var scaledWidths = originalColumnWidths.Select(kv => new KeyValuePair<uint, double>(kv.Key, ExcelColumnWidthConverter.ColumnWidthToPixels(kv.Value)));
        var defaultWidth = ExcelColumnWidthConverter.ColumnWidthToPixels(originalDefaultColumnWidth);
        var bandLeft = CumulativeSize(scaledWidths, defaultWidth, start);
        var bandRight = CumulativeSize(scaledWidths, defaultWidth, start + count);
        var removedWidth = bandRight - bandLeft;
        if (removedWidth <= 0) return;
        foreach (var chart in sheet.Charts)
        {
            if (!ChartMovesWithCells(chart)) continue;
            var left = chart.Left;
            var right = left + chart.Width;
            if (chart.Left >= bandRight)
                chart.Left -= removedWidth;
            else if (chart.Left >= bandLeft)
                chart.Left = bandLeft;
            if (ChartSizesWithCells(chart))
                chart.Width = ShrinkSpan(left, right, bandLeft, bandRight, chart.Width);
        }
    }

    // ── Chart series-column-mapping shifting ──────────────────────────────────
    // ChartSeriesColumnMapping.ValueColumn is an ABSOLUTE worksheet column index (see
    // ChartModel.Support.cs), parsed once at load time from each series' <c:val> range so the
    // renderer can plot exactly the mapped columns (combo charts that skip columns, or list
    // series out of column order — see ChartRenderer.SeriesFormatting.cs HasAuthoritativeSeriesColumns).
    // It must be shifted in lockstep with DataRange on column insert/delete, or a mapping silently
    // keeps pointing at its old absolute column while the underlying data physically moved,
    // rendering a phantom/blank series in the inserted gap and dropping the real series that moved
    // into the mapped column's old slot (R14-chart-editing-1). Row insert/delete does not touch
    // this — the mapping is column-only — so there is no corresponding row-shift variant.

    /// <summary>
    /// Checked in Excel: each chart series refers to its own columns, so a column inserted inside a
    /// chart's data (a pie on A:B with a column inserted at B) moves the series after it (values now
    /// on C) and adds no series. FreeX derives series from the chart's DataRange, which widens over
    /// the inserted column and so plotted it as an extra, empty series while the old series kept
    /// pointing at the inserted column. Before such an insert, a chart without explicit series
    /// columns is given one mapping per plotted column, which the insert then moves like any other.
    /// Must run before the DataRange and formatting shifts, which read the pre-insert range.
    /// </summary>
    internal static void PinChartSeriesColumnsBeforeInteriorInsert(Workbook workbook, SheetId sheetId, uint start)
    {
        foreach (var s in workbook.Sheets)
            foreach (var chart in s.Charts)
            {
                if (chart.DataRange.Start.Sheet != sheetId || chart.SeriesColumnMappings.Count > 0 ||
                    chart.SeriesInRows || chart.Type is ChartType.Bubble or ChartType.Scatter ||
                    chart.VerbatimSeriesFormulas is { Count: > 0 })
                {
                    continue;
                }

                var startCol = chart.DataRange.Start.Col;
                var endCol = chart.DataRange.End.Col;
                var dataStartCol = chart.FirstColIsCategories && endCol > startCol ? startCol + 1 : startCol;
                if (dataStartCol > endCol || start <= startCol || start > endCol)
                    continue;

                var mappings = new List<ChartSeriesColumnMapping>();
                for (var col = dataStartCol; col <= endCol; col++)
                    mappings.Add(new ChartSeriesColumnMapping(checked((int)(col - dataStartCol)), col));
                chart.SeriesColumnMappings = mappings;
            }
    }

    /// <summary>
    /// Shifts every mapped value column at or after <paramref name="start"/> up by
    /// <paramref name="count"/>, mirroring <see cref="ShiftRangeColumnsUp"/> for the chart's
    /// DataRange so a mapping still points at the same (now relocated) worksheet column.
    /// </summary>
    internal static void ShiftChartSeriesColumnMappingsUp(Workbook workbook, SheetId sheetId, uint start, uint count)
    {
        foreach (var s in workbook.Sheets)
            foreach (var chart in s.Charts)
            {
                if (chart.DataRange.Start.Sheet != sheetId || chart.SeriesColumnMappings.Count == 0)
                    continue;

                for (int i = 0; i < chart.SeriesColumnMappings.Count; i++)
                {
                    var mapping = chart.SeriesColumnMappings[i];
                    if (mapping.ValueColumn >= start)
                        chart.SeriesColumnMappings[i] = mapping with
                        {
                            ValueColumn = Math.Min(mapping.ValueColumn + count, CellAddress.MaxCol)
                        };
                }
            }
    }

    /// <summary>
    /// Shifts every mapped value column after the deleted span down by <paramref name="count"/>,
    /// mirroring <see cref="ShiftRangeColumnsDown"/>. A mapping whose column falls inside the
    /// deleted span itself is dropped (the worksheet column it named no longer exists), matching
    /// how an overlapping DataRange shrinks rather than keeping a stale column reference.
    /// </summary>
    internal static void ShiftChartSeriesColumnMappingsDown(Workbook workbook, SheetId sheetId, uint start, uint count)
    {
        var end = start + count - 1;
        foreach (var s in workbook.Sheets)
            foreach (var chart in s.Charts)
            {
                if (chart.DataRange.Start.Sheet != sheetId || chart.SeriesColumnMappings.Count == 0)
                    continue;

                var shifted = new List<ChartSeriesColumnMapping>(chart.SeriesColumnMappings.Count);
                foreach (var mapping in chart.SeriesColumnMappings)
                {
                    if (mapping.ValueColumn > end)
                        shifted.Add(mapping with { ValueColumn = mapping.ValueColumn - count });
                    else if (mapping.ValueColumn < start)
                        shifted.Add(mapping);
                    // else: the mapped column itself was deleted — drop the mapping.
                }
                chart.SeriesColumnMappings = shifted;
            }
    }

    // ── Chart per-series formatting/override remap (R102: column insert/delete strictly inside a
    // chart's plotted range must not mis-attribute per-series formatting to the wrong series) ────
    // ChartModel.SeriesColumnMappings (shifted above) gives every series a COLUMN-INDEPENDENT
    // identity (the chart-XML <c:idx>, ChartSeriesColumnMapping.SeriesXmlIndex) whenever it is
    // populated -- SeriesFormats/PointFillColors/etc. already stay correctly attached in that case
    // because their SeriesIndex keys never needed to change.
    // But the common case (every freshly-created FreeX chart, and any Excel-authored chart with no
    // column gaps) leaves SeriesColumnMappings EMPTY, and both the live renderer
    // (ChartRenderer.SeriesFormatting.cs's GetSeriesIndex) and the XLSX writer
    // (XlsxChartXmlWriter.Series.cs's GetChartSeriesStripSequence) then derive a series' index
    // purely from its ORDINAL POSITION among the columns currently inside DataRange. Inserting or
    // deleting a column strictly inside that plotted span therefore creates/removes a series slot
    // in the middle and silently re-numbers every series after it -- exactly the class of bug
    // RemoveChartSeriesCommand (see its own precise per-list SeriesIndex remap) was hardened
    // against, but which a plain whole-column Insert/Delete never triggered.
    // Scoped like RemoveChartSeriesCommand: row-major charts (SeriesInRows) have no column-derived
    // series position to remap, and Bubble/Scatter's non-1-series-per-column layout is deliberately
    // out of scope (same exclusion RemoveChartSeriesCommand applies).

    /// <summary>Snapshot of a single chart's SeriesIndex-keyed formatting/override state for undo.</summary>
    internal sealed class ChartSeriesFormattingSnapshot
    {
        public required List<ChartSeriesOrderOverride> SeriesOrderOverrides { get; init; }
        public required List<ChartPointMarkerFormat> PointMarkerFormats { get; init; }
        public required List<int> SecondaryAxisSeriesIndexes { get; init; }
        public required List<int> ComboLineSeriesIndexes { get; init; }
        public required List<int> ComboScatterSeriesIndexes { get; init; }
        public required List<int> ComboAreaSeriesIndexes { get; init; }
        public required int TrendlineSeriesIndex { get; init; }
        public required int ErrorBarSeriesIndex { get; init; }
        public required bool ShowLinearTrendline { get; init; }
        public required bool ShowErrorBars { get; init; }
        public required List<ChartSeriesFormat> SeriesFormats { get; init; }
        public required List<ChartPointFillFormat> PointFillColors { get; init; }
        public required List<ChartSeriesDataLabelFormat> SeriesDataLabelFormats { get; init; }
        public required List<ChartPointDataLabelFormat> PointDataLabelFormats { get; init; }
        public required List<int> SeriesPlotOrder { get; init; }
        public required List<ChartLegendEntryModel> LegendEntries { get; init; }
        // R102: both the row-axis remap (ShiftChartSeriesFormattingRowsUp/Down) and the column-axis
        // remap (ShiftChartSeriesFormattingColumnsUp/Down) touch these -- captured/restored here so
        // BOTH axes' undo covers the full SeriesIndex-keyed set.
        public required List<ChartSeriesRawXmlEntry> MultiLevelCategoryXml { get; init; }
        public required List<ChartPointExplosion> ExplodedSlices { get; init; }
        public required List<ChartRangeDataLabel> RangeDataLabels { get; init; }
        public required List<ChartSeriesRangeDataLabels> SeriesRangeDataLabels { get; init; }
        public required List<ChartSeriesRawXmlEntry> AdditionalSeriesErrorBarsXml { get; init; }
        public required List<ChartSeriesRawXmlEntry> AdditionalSeriesTrendlinesXml { get; init; }
        public required List<ChartSeriesTrendline> SeriesTrendlines { get; init; }
        public required List<ChartSeriesErrorBars> SeriesErrorBars { get; init; }
    }

    private static ChartSeriesFormattingSnapshot CaptureChartSeriesFormatting(ChartModel chart) => new()
    {
        SeriesOrderOverrides          = new List<ChartSeriesOrderOverride>(chart.SeriesOrderOverrides),
        PointMarkerFormats            = new List<ChartPointMarkerFormat>(chart.PointMarkerFormats),
        SecondaryAxisSeriesIndexes    = new List<int>(chart.SecondaryAxisSeriesIndexes),
        ComboLineSeriesIndexes        = new List<int>(chart.ComboLineSeriesIndexes),
        ComboScatterSeriesIndexes     = new List<int>(chart.ComboScatterSeriesIndexes),
        ComboAreaSeriesIndexes        = new List<int>(chart.ComboAreaSeriesIndexes),
        TrendlineSeriesIndex          = chart.TrendlineSeriesIndex,
        ErrorBarSeriesIndex           = chart.ErrorBarSeriesIndex,
        ShowLinearTrendline           = chart.ShowLinearTrendline,
        ShowErrorBars                 = chart.ShowErrorBars,
        SeriesFormats                 = new List<ChartSeriesFormat>(chart.SeriesFormats),
        PointFillColors               = new List<ChartPointFillFormat>(chart.PointFillColors),
        SeriesDataLabelFormats        = new List<ChartSeriesDataLabelFormat>(chart.SeriesDataLabelFormats),
        PointDataLabelFormats         = new List<ChartPointDataLabelFormat>(chart.PointDataLabelFormats),
        SeriesPlotOrder               = new List<int>(chart.SeriesPlotOrder),
        LegendEntries                 = new List<ChartLegendEntryModel>(chart.LegendEntries),
        MultiLevelCategoryXml         = new List<ChartSeriesRawXmlEntry>(chart.MultiLevelCategoryXml),
        ExplodedSlices                = new List<ChartPointExplosion>(chart.ExplodedSlices),
        RangeDataLabels               = new List<ChartRangeDataLabel>(chart.RangeDataLabels),
        SeriesRangeDataLabels         = new List<ChartSeriesRangeDataLabels>(chart.SeriesRangeDataLabels),
        AdditionalSeriesErrorBarsXml  = new List<ChartSeriesRawXmlEntry>(chart.AdditionalSeriesErrorBarsXml),
        AdditionalSeriesTrendlinesXml = new List<ChartSeriesRawXmlEntry>(chart.AdditionalSeriesTrendlinesXml),
        SeriesTrendlines              = new List<ChartSeriesTrendline>(chart.SeriesTrendlines),
        SeriesErrorBars               = new List<ChartSeriesErrorBars>(chart.SeriesErrorBars)
    };

    private static void RestoreChartSeriesFormatting(ChartModel chart, ChartSeriesFormattingSnapshot snapshot)
    {
        chart.SeriesOrderOverrides          = snapshot.SeriesOrderOverrides;
        chart.PointMarkerFormats            = snapshot.PointMarkerFormats;
        chart.SecondaryAxisSeriesIndexes    = snapshot.SecondaryAxisSeriesIndexes;
        chart.ComboLineSeriesIndexes        = snapshot.ComboLineSeriesIndexes;
        chart.ComboScatterSeriesIndexes     = snapshot.ComboScatterSeriesIndexes;
        chart.ComboAreaSeriesIndexes        = snapshot.ComboAreaSeriesIndexes;
        chart.TrendlineSeriesIndex          = snapshot.TrendlineSeriesIndex;
        chart.ErrorBarSeriesIndex           = snapshot.ErrorBarSeriesIndex;
        chart.ShowLinearTrendline           = snapshot.ShowLinearTrendline;
        chart.ShowErrorBars                 = snapshot.ShowErrorBars;
        chart.SeriesFormats                 = snapshot.SeriesFormats;
        chart.PointFillColors               = snapshot.PointFillColors;
        chart.SeriesDataLabelFormats        = snapshot.SeriesDataLabelFormats;
        chart.PointDataLabelFormats         = snapshot.PointDataLabelFormats;
        chart.SeriesPlotOrder               = snapshot.SeriesPlotOrder;
        chart.LegendEntries                 = snapshot.LegendEntries;
        chart.MultiLevelCategoryXml         = snapshot.MultiLevelCategoryXml;
        chart.ExplodedSlices                = snapshot.ExplodedSlices;
        chart.RangeDataLabels               = snapshot.RangeDataLabels;
        chart.SeriesRangeDataLabels         = snapshot.SeriesRangeDataLabels;
        chart.AdditionalSeriesErrorBarsXml  = snapshot.AdditionalSeriesErrorBarsXml;
        chart.AdditionalSeriesTrendlinesXml = snapshot.AdditionalSeriesTrendlinesXml;
        chart.SeriesTrendlines              = snapshot.SeriesTrendlines;
        chart.SeriesErrorBars               = snapshot.SeriesErrorBars;
    }

    /// <summary>
    /// Column insert: remaps every SeriesIndex-keyed collection on every chart hosted anywhere in
    /// the workbook whose plotted DataRange lives on <paramref name="sheetId"/> and whose insertion
    /// point at <paramref name="start"/> falls STRICTLY INSIDE the chart's plotted data-column span
    /// (not merely before/after it) -- the case that creates a brand-new series slot in the middle
    /// of the existing series instead of uniformly shifting the whole plotted block.
    /// Must be called with each chart's DataRange still at its PRE-insert value (i.e. before
    /// <see cref="ShiftChartColumnsUp"/> has run for this same edit).
    /// </summary>
    internal static void ShiftChartSeriesFormattingColumnsUp(Workbook workbook, SheetId sheetId, uint start, uint count)
    {
        foreach (var s in workbook.Sheets)
            foreach (var chart in s.Charts)
            {
                RemapChartSeriesFormattingForColumnInsert(chart, sheetId, start, count);
                RemapChartPointFormattingForColumnInsert(chart, sheetId, start, count);
            }
    }

    // chart-binding F1 follow-up: widened from private to internal so InsertDeleteCellsCommand's
    // band-scoped Insert/Delete Cells path can drive this same remap under its own band-containment
    // check (see InsertCellsCommand.ShiftChartSeriesFormattingInBandRight) -- logic unchanged.
    internal static void RemapChartSeriesFormattingForColumnInsert(ChartModel chart, SheetId sheetId, uint start, uint count)
    {
        if (chart.DataRange.Start.Sheet != sheetId) return;
        if (chart.SeriesColumnMappings.Count > 0) return; // authoritative mapping already keeps SeriesIndex column-independent
        if (chart.SeriesInRows || chart.Type is ChartType.Bubble or ChartType.Scatter) return;

        var startCol = chart.DataRange.Start.Col;
        var endCol = chart.DataRange.End.Col;
        var dataStartCol = chart.FirstColIsCategories && endCol > startCol ? startCol + 1 : startCol;
        if (dataStartCol > endCol) return; // no plotted series at all

        if (start <= startCol || start > endCol) return; // lands at/before the whole range or strictly after it -- not interior

        var boundary = (int)(start - dataStartCol);
        var delta = (int)count;
        RemapChartSeriesIndexedCollectionsForInsert(chart, boundary, delta);
    }

    /// <summary>Column delete counterpart of <see cref="ShiftChartSeriesFormattingColumnsUp"/>. Any
    /// series whose plotted column falls entirely inside the deleted band has its formatting/
    /// override entries DROPPED (the series itself no longer exists); every surviving series after
    /// the deleted band has its SeriesIndex shifted down. Must be called with each chart's DataRange
    /// still at its PRE-delete value (i.e. before <see cref="ShiftChartColumnsDown"/> has run).</summary>
    internal static void ShiftChartSeriesFormattingColumnsDown(Workbook workbook, SheetId sheetId, uint start, uint count)
    {
        foreach (var s in workbook.Sheets)
            foreach (var chart in s.Charts)
            {
                RemapChartSeriesFormattingForColumnDelete(chart, sheetId, start, count);
                RemapChartPointFormattingForColumnDelete(chart, sheetId, start, count);
            }
    }

    // chart-binding F1 follow-up: widened from private to internal (see the Insert counterpart above).
    internal static void RemapChartSeriesFormattingForColumnDelete(ChartModel chart, SheetId sheetId, uint start, uint count)
    {
        if (chart.DataRange.Start.Sheet != sheetId) return;
        // A chart whose series are independent references (data on another sheet, say) keeps a
        // series whose cells are deleted, as #REF! (checked in Excel); the formula rewrite does that,
        // so its series and their formatting keep their indexes.
        if (chart.EmbeddedSeriesData is { Count: > 0 }) return;
        if (chart.SeriesColumnMappings.Count > 0) return;
        if (chart.SeriesInRows || chart.Type is ChartType.Bubble or ChartType.Scatter) return;

        var startCol = chart.DataRange.Start.Col;
        var endCol = chart.DataRange.End.Col;
        var dataStartCol = chart.FirstColIsCategories && endCol > startCol ? startCol + 1 : startCol;
        if (dataStartCol > endCol) return;

        var deleteStart = start;
        var deleteEnd = start + count - 1;
        var overlapStart = Math.Max(deleteStart, dataStartCol);
        var overlapEnd = Math.Min(deleteEnd, endCol);
        if (overlapStart > overlapEnd) return; // deletion never touches a plotted series column

        var posLo = (int)(overlapStart - dataStartCol);
        var posHi = (int)(overlapEnd - dataStartCol);
        var removedCount = posHi - posLo + 1;
        RemapChartSeriesIndexedCollectionsForDelete(chart, posLo, posHi, removedCount);
    }

    private static void RemapChartSeriesIndexedCollectionsForInsert(ChartModel chart, int boundary, int delta)
    {
        chart.SeriesOrderOverrides = RemapIndexedItemsForInsert(chart.SeriesOrderOverrides, o => o.SeriesIndex, (o, v) => o with { SeriesIndex = v }, boundary, delta);
        chart.PointMarkerFormats = RemapIndexedItemsForInsert(chart.PointMarkerFormats, f => f.SeriesIndex, (f, v) => f with { SeriesIndex = v }, boundary, delta);
        chart.SeriesFormats = RemapIndexedItemsForInsert(chart.SeriesFormats, f => f.SeriesIndex, (f, v) => f with { SeriesIndex = v }, boundary, delta);
        chart.PointFillColors = RemapIndexedItemsForInsert(chart.PointFillColors, p => p.SeriesIndex, (p, v) => p with { SeriesIndex = v }, boundary, delta);
        chart.SeriesDataLabelFormats = RemapIndexedItemsForInsert(chart.SeriesDataLabelFormats, f => f.SeriesIndex, (f, v) => f with { SeriesIndex = v }, boundary, delta);
        chart.PointDataLabelFormats = RemapIndexedItemsForInsert(chart.PointDataLabelFormats, f => f.SeriesIndex, (f, v) => f with { SeriesIndex = v }, boundary, delta);
        chart.SecondaryAxisSeriesIndexes = RemapIndexListForInsert(chart.SecondaryAxisSeriesIndexes, boundary, delta);
        chart.ComboLineSeriesIndexes = RemapIndexListForInsert(chart.ComboLineSeriesIndexes, boundary, delta);
        chart.ComboScatterSeriesIndexes = RemapIndexListForInsert(chart.ComboScatterSeriesIndexes, boundary, delta);
        chart.ComboAreaSeriesIndexes = RemapIndexListForInsert(chart.ComboAreaSeriesIndexes, boundary, delta);
        chart.MultiLevelCategoryXml = RemapIndexedItemsForInsert(chart.MultiLevelCategoryXml, x => x.SeriesIndex, (x, v) => x with { SeriesIndex = v }, boundary, delta);
        chart.ExplodedSlices = RemapIndexedItemsForInsert(chart.ExplodedSlices, s => s.SeriesIndex, (s, v) => s with { SeriesIndex = v }, boundary, delta);
        chart.RangeDataLabels = RemapIndexedItemsForInsert(chart.RangeDataLabels, l => l.SeriesIndex, (l, v) => l with { SeriesIndex = v }, boundary, delta);
        chart.SeriesRangeDataLabels = RemapIndexedItemsForInsert(chart.SeriesRangeDataLabels, l => l.SeriesIndex, (l, v) => l with { SeriesIndex = v }, boundary, delta);
        chart.AdditionalSeriesErrorBarsXml = RemapIndexedItemsForInsert(chart.AdditionalSeriesErrorBarsXml, x => x.SeriesIndex, (x, v) => x with { SeriesIndex = v }, boundary, delta);
        chart.AdditionalSeriesTrendlinesXml = RemapIndexedItemsForInsert(chart.AdditionalSeriesTrendlinesXml, x => x.SeriesIndex, (x, v) => x with { SeriesIndex = v }, boundary, delta);
        chart.SeriesTrendlines = RemapIndexedItemsForInsert(chart.SeriesTrendlines, x => x.SeriesIndex, (x, v) => x with { SeriesIndex = v }, boundary, delta);
        chart.SeriesErrorBars = RemapIndexedItemsForInsert(chart.SeriesErrorBars, x => x.SeriesIndex, (x, v) => x with { SeriesIndex = v }, boundary, delta);

        if (chart.TrendlineSeriesIndex >= boundary)
            chart.TrendlineSeriesIndex += delta;
        if (chart.ErrorBarSeriesIndex >= boundary)
            chart.ErrorBarSeriesIndex += delta;

        if (chart.VerbatimSeriesFormulas is { Count: > 0 } vf)
        {
            for (var i = 0; i < vf.Count; i++)
            {
                var entry = vf[i];
                if (entry.SeriesIndex >= boundary)
                    vf[i] = entry with { SeriesIndex = entry.SeriesIndex + delta };
            }
        }

        if (chart.SeriesPlotOrder.Count == 0)
        {
            chart.LegendEntries = RemapIndexedItemsForInsert(
                chart.LegendEntries, e => e.Index, (e, v) => e with { Index = v }, boundary, delta);
        }
        else
        {
            chart.SeriesPlotOrder = RemapIndexListForInsert(chart.SeriesPlotOrder, boundary, delta);
        }
    }

    private static void RemapChartSeriesIndexedCollectionsForDelete(
        ChartModel chart,
        int posLo,
        int posHi,
        int removedCount)
    {
        chart.SeriesOrderOverrides = RemapIndexedItemsForDelete(chart.SeriesOrderOverrides, o => o.SeriesIndex, (o, v) => o with { SeriesIndex = v }, posLo, posHi, removedCount);
        chart.PointMarkerFormats = RemapIndexedItemsForDelete(chart.PointMarkerFormats, f => f.SeriesIndex, (f, v) => f with { SeriesIndex = v }, posLo, posHi, removedCount);
        chart.SeriesFormats = RemapIndexedItemsForDelete(chart.SeriesFormats, f => f.SeriesIndex, (f, v) => f with { SeriesIndex = v }, posLo, posHi, removedCount);
        chart.PointFillColors = RemapIndexedItemsForDelete(chart.PointFillColors, p => p.SeriesIndex, (p, v) => p with { SeriesIndex = v }, posLo, posHi, removedCount);
        chart.SeriesDataLabelFormats = RemapIndexedItemsForDelete(chart.SeriesDataLabelFormats, f => f.SeriesIndex, (f, v) => f with { SeriesIndex = v }, posLo, posHi, removedCount);
        chart.PointDataLabelFormats = RemapIndexedItemsForDelete(chart.PointDataLabelFormats, f => f.SeriesIndex, (f, v) => f with { SeriesIndex = v }, posLo, posHi, removedCount);
        chart.SecondaryAxisSeriesIndexes = RemapIndexListForDelete(chart.SecondaryAxisSeriesIndexes, posLo, posHi, removedCount);
        chart.ComboLineSeriesIndexes = RemapIndexListForDelete(chart.ComboLineSeriesIndexes, posLo, posHi, removedCount);
        chart.ComboScatterSeriesIndexes = RemapIndexListForDelete(chart.ComboScatterSeriesIndexes, posLo, posHi, removedCount);
        chart.ComboAreaSeriesIndexes = RemapIndexListForDelete(chart.ComboAreaSeriesIndexes, posLo, posHi, removedCount);
        chart.MultiLevelCategoryXml = RemapIndexedItemsForDelete(chart.MultiLevelCategoryXml, x => x.SeriesIndex, (x, v) => x with { SeriesIndex = v }, posLo, posHi, removedCount);
        chart.ExplodedSlices = RemapIndexedItemsForDelete(chart.ExplodedSlices, s => s.SeriesIndex, (s, v) => s with { SeriesIndex = v }, posLo, posHi, removedCount);
        chart.RangeDataLabels = RemapIndexedItemsForDelete(chart.RangeDataLabels, l => l.SeriesIndex, (l, v) => l with { SeriesIndex = v }, posLo, posHi, removedCount);
        chart.SeriesRangeDataLabels = RemapIndexedItemsForDelete(chart.SeriesRangeDataLabels, l => l.SeriesIndex, (l, v) => l with { SeriesIndex = v }, posLo, posHi, removedCount);
        chart.AdditionalSeriesErrorBarsXml = RemapIndexedItemsForDelete(chart.AdditionalSeriesErrorBarsXml, x => x.SeriesIndex, (x, v) => x with { SeriesIndex = v }, posLo, posHi, removedCount);
        chart.AdditionalSeriesTrendlinesXml = RemapIndexedItemsForDelete(chart.AdditionalSeriesTrendlinesXml, x => x.SeriesIndex, (x, v) => x with { SeriesIndex = v }, posLo, posHi, removedCount);
        var hadSeriesTrendlines = chart.SeriesTrendlines.Count > 0;
        var hadSeriesErrorBars = chart.SeriesErrorBars.Count > 0;
        chart.SeriesTrendlines = RemapIndexedItemsForDelete(chart.SeriesTrendlines, x => x.SeriesIndex, (x, v) => x with { SeriesIndex = v }, posLo, posHi, removedCount);
        chart.SeriesErrorBars = RemapIndexedItemsForDelete(chart.SeriesErrorBars, x => x.SeriesIndex, (x, v) => x with { SeriesIndex = v }, posLo, posHi, removedCount);
        if (hadSeriesTrendlines && chart.SeriesTrendlines.Count == 0)
            chart.ShowLinearTrendline = false;
        if (hadSeriesErrorBars && chart.SeriesErrorBars.Count == 0)
            chart.ShowErrorBars = false;

        // Per-series entries decide for themselves (above); the chart-wide primary index only needs to keep
        // pointing at the same series. Without entries the legacy single-series bookkeeping applies.
        if (chart.TrendlineSeriesIndex >= posLo && chart.TrendlineSeriesIndex <= posHi)
        {
            if (!hadSeriesTrendlines)
                chart.ShowLinearTrendline = false;
        }
        else if (chart.TrendlineSeriesIndex > posHi)
            chart.TrendlineSeriesIndex -= removedCount;

        if (chart.ErrorBarSeriesIndex >= posLo && chart.ErrorBarSeriesIndex <= posHi)
        {
            if (!hadSeriesErrorBars)
                chart.ShowErrorBars = false;
        }
        else if (chart.ErrorBarSeriesIndex > posHi)
            chart.ErrorBarSeriesIndex -= removedCount;

        if (chart.VerbatimSeriesFormulas is { Count: > 0 } vf)
            chart.VerbatimSeriesFormulas = RemapIndexedItemsForDelete(
                vf, v => v.SeriesIndex, (v, index) => v with { SeriesIndex = index }, posLo, posHi, removedCount);

        if (chart.SeriesPlotOrder.Count == 0)
        {
            chart.LegendEntries = RemapIndexedItemsForDelete(chart.LegendEntries, e => e.Index, (e, v) => e with { Index = v }, posLo, posHi, removedCount);
        }
        else
        {
            var oldPlotOrder = chart.SeriesPlotOrder;
            var newPlotOrder = RemapIndexListForDelete(oldPlotOrder, posLo, posHi, removedCount);
            if (ReferenceEquals(oldPlotOrder, newPlotOrder))
                return;

            int[]? positionRemap = null;
            for (var oldPos = 0; oldPos < oldPlotOrder.Count; oldPos++)
            {
                var seriesIdx = oldPlotOrder[oldPos];
                if (seriesIdx >= posLo && seriesIdx <= posHi)
                {
                    positionRemap ??= CreateIdentityPositionRemap(oldPlotOrder.Count);
                    positionRemap[oldPos] = -1;
                }
            }

            chart.SeriesPlotOrder = newPlotOrder;
            if (positionRemap is not null)
            {
                var nextPosition = 0;
                for (var oldPos = 0; oldPos < positionRemap.Length; oldPos++)
                    if (positionRemap[oldPos] >= 0)
                        positionRemap[oldPos] = nextPosition++;
                chart.LegendEntries = RemapLegendEntriesForPlotOrderDelete(chart.LegendEntries, positionRemap);
            }
        }
    }

    private static List<T> RemapIndexedItemsForInsert<T>(
        List<T> items, Func<T, int> getIndex, Func<T, int, T> withIndex, int boundary, int delta) =>
        TryRemapIndexedItemsForInsert(items, getIndex, withIndex, boundary, delta) ?? items;

    private static IReadOnlyList<T> RemapIndexedItemsForInsert<T>(
        IReadOnlyList<T> items, Func<T, int> getIndex, Func<T, int, T> withIndex, int boundary, int delta) =>
        TryRemapIndexedItemsForInsert(items, getIndex, withIndex, boundary, delta) ?? items;

    private static List<T>? TryRemapIndexedItemsForInsert<T>(
        IReadOnlyList<T> items, Func<T, int> getIndex, Func<T, int, T> withIndex, int boundary, int delta)
    {
        if (delta == 0)
            return null;

        List<T>? result = null;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var index = getIndex(item);
            if (index >= boundary)
            {
                result ??= CopyPrefix(items, i);
                result.Add(withIndex(item, index + delta));
            }
            else
            {
                result?.Add(item);
            }
        }

        return result;
    }

    private static List<T> RemapIndexedItemsForDelete<T>(
        List<T> items, Func<T, int> getIndex, Func<T, int, T> withIndex, int posLo, int posHi, int removedCount) =>
        TryRemapIndexedItemsForDelete(items, getIndex, withIndex, posLo, posHi, removedCount) ?? items;

    private static IReadOnlyList<T> RemapIndexedItemsForDelete<T>(
        IReadOnlyList<T> items, Func<T, int> getIndex, Func<T, int, T> withIndex, int posLo, int posHi, int removedCount) =>
        TryRemapIndexedItemsForDelete(items, getIndex, withIndex, posLo, posHi, removedCount) ?? items;

    private static List<T>? TryRemapIndexedItemsForDelete<T>(
        IReadOnlyList<T> items, Func<T, int> getIndex, Func<T, int, T> withIndex, int posLo, int posHi, int removedCount)
    {
        if (removedCount <= 0)
            return null;

        List<T>? result = null;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var index = getIndex(item);
            if (index >= posLo && index <= posHi)
            {
                result ??= CopyPrefix(items, i);
                continue;
            }

            if (index > posHi)
            {
                result ??= CopyPrefix(items, i);
                result.Add(withIndex(item, index - removedCount));
            }
            else
            {
                result?.Add(item);
            }
        }

        return result;
    }

    private static List<T> CopyPrefix<T>(IReadOnlyList<T> items, int count)
    {
        var result = new List<T>(items.Count);
        for (var i = 0; i < count; i++)
            result.Add(items[i]);
        return result;
    }

    private static List<int> RemapIndexListForInsert(List<int> indexes, int boundary, int delta) =>
        RemapIndexedItemsForInsert(indexes, static index => index, static (_, index) => index, boundary, delta);

    private static List<int> RemapIndexListForDelete(List<int> indexes, int posLo, int posHi, int removedCount) =>
        RemapIndexedItemsForDelete(indexes, static index => index, static (_, index) => index, posLo, posHi, removedCount);

    private static int[] CreateIdentityPositionRemap(int count)
    {
        var result = new int[count];
        for (var i = 0; i < count; i++)
            result[i] = i;
        return result;
    }

    private static List<ChartLegendEntryModel> RemapLegendEntriesForPlotOrderDelete(
        List<ChartLegendEntryModel> entries, int[] positionRemap)
    {
        List<ChartLegendEntryModel>? result = null;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if ((uint)entry.Index >= (uint)positionRemap.Length)
            {
                result?.Add(entry);
                continue;
            }

            var newPosition = positionRemap[entry.Index];
            if (newPosition < 0)
            {
                result ??= CopyPrefix(entries, i);
            }
            else if (newPosition != entry.Index)
            {
                result ??= CopyPrefix(entries, i);
                result.Add(entry with { Index = newPosition });
            }
            else
            {
                result?.Add(entry);
            }
        }

        return result ?? entries;
    }

    /// <summary>
    /// Row insert: the ROW-axis twin of <see cref="ShiftChartSeriesFormattingColumnsUp"/>, for a
    /// Excel "Switch Row/Column" chart (<see cref="ChartModel.SeriesInRows"/> == true), whose ROWS
    /// -- not columns -- are the plotted series. Remaps every SeriesIndex-keyed collection on every
    /// chart hosted anywhere in the workbook whose plotted DataRange lives on <paramref name="sheetId"/>
    /// and whose insertion point at <paramref name="start"/> falls STRICTLY INSIDE the chart's
    /// plotted data-row span. Must be called with each chart's DataRange still at its PRE-insert
    /// value (i.e. before <see cref="ShiftChartRowsUp"/> has run for this same edit).
    /// <para>
    /// This enumerates the FULL set of SeriesIndex-keyed members on <see cref="ChartModel"/> --
    /// including <see cref="ChartModel.MultiLevelCategoryXml"/>, <see cref="ChartModel.ExplodedSlices"/>,
    /// <see cref="ChartModel.RangeDataLabels"/>, <see cref="ChartModel.SeriesRangeDataLabels"/>,
    /// <see cref="ChartModel.AdditionalSeriesErrorBarsXml"/> and
    /// <see cref="ChartModel.AdditionalSeriesTrendlinesXml"/>, which <see cref="RemoveChartSeriesCommand"/>
    /// already treats as SeriesIndex-keyed (see its per-series remap). The sibling column-insert/
    /// delete remap (<see cref="RemapChartSeriesFormattingForColumnInsert"/> /
    /// <see cref="RemapChartSeriesFormattingForColumnDelete"/>) now covers this same full set too
    /// (R102 follow-up) -- both axes are kept in lockstep against RemoveChartSeriesCommand's
    /// authoritative enumeration rather than against each other. <see cref="ChartModel.SeriesColumnMappings"/> is
    /// column-based and documented as ignored while <see cref="ChartModel.SeriesInRows"/> is set, so
    /// it needs no guard or remap here. <see cref="ChartModel.EmbeddedSeriesData"/> is deliberately
    /// left untouched (see the comment above <see cref="ShiftChartColumnsUp"/>'s verbatim-formula
    /// section) -- it is opaque cached numCache/strCache data with no reference string, and every
    /// other command in this codebase (including RemoveChartSeriesCommand) leaves it alone too.
    /// <see cref="ChartModel.AdditionalPlotGroupDataLabels"/> is keyed by plot-GROUP index (a combo
    /// chart's declared type sub-groups), not by series identity, so a series-count change does not
    /// predictably move it either -- left untouched, matching the column-axis precedent.
    /// </para>
    /// </summary>
    internal static void ShiftChartSeriesFormattingRowsUp(Workbook workbook, SheetId sheetId, uint start, uint count)
    {
        foreach (var s in workbook.Sheets)
            foreach (var chart in s.Charts)
            {
                RemapChartSeriesFormattingForRowInsert(chart, sheetId, start, count);
                RemapChartPointFormattingForRowInsert(chart, sheetId, start, count);
            }
    }

    // chart-binding F1 follow-up: widened from private to internal (see RemapChartSeriesFormattingForColumnInsert above).
    internal static void RemapChartSeriesFormattingForRowInsert(ChartModel chart, SheetId sheetId, uint start, uint count)
    {
        if (chart.DataRange.Start.Sheet != sheetId) return;
        if (!chart.SeriesInRows) return; // rows are only the series axis for a Switch-Row/Column chart
        if (chart.Type is ChartType.Bubble or ChartType.Scatter) return;

        var startRow = chart.DataRange.Start.Row;
        var endRow = chart.DataRange.End.Row;
        // ChartModel.SeriesInRows's doc comment: with the flag set, series names come from the
        // first COLUMN and category labels from the first ROW -- i.e. FirstColIsCategories (not
        // FirstRowIsHeader) is the flag that ends up gating the first ROW once ChartRenderer.
        // BuildPlotModel transposes the cell lookup (TransposeChartCellLookup keeps the DataRange
        // corner anchored, so FirstColIsCategories's post-transpose column-skip lands on the
        // original ROW axis). This mirrors the column function's dataStartCol computation exactly,
        // just off the orthogonal axis and flag.
        var dataStartRow = chart.FirstColIsCategories && endRow > startRow ? startRow + 1 : startRow;
        if (dataStartRow > endRow) return; // no plotted series at all

        if (start <= startRow || start > endRow) return; // lands at/before the whole range or strictly after it -- not interior

        var boundary = (int)(start - dataStartRow);
        var delta = (int)count;
        RemapChartSeriesIndexedCollectionsForInsert(chart, boundary, delta);
    }

    /// <summary>Row delete counterpart of <see cref="ShiftChartSeriesFormattingRowsUp"/>. Any series
    /// whose plotted row falls entirely inside the deleted band has its formatting/override entries
    /// DROPPED (the series itself no longer exists); every surviving series after the deleted band
    /// has its SeriesIndex shifted down. Must be called with each chart's DataRange still at its
    /// PRE-delete value (i.e. before <see cref="ShiftChartRowsDown"/> has run). See
    /// <see cref="ShiftChartSeriesFormattingRowsUp"/> for the full enumerated set of SeriesIndex-keyed
    /// collections this covers (including the ones the sibling column-delete remap does not yet).</summary>
    internal static void ShiftChartSeriesFormattingRowsDown(Workbook workbook, SheetId sheetId, uint start, uint count)
    {
        foreach (var s in workbook.Sheets)
            foreach (var chart in s.Charts)
            {
                RemapChartSeriesFormattingForRowDelete(chart, sheetId, start, count);
                RemapChartPointFormattingForRowDelete(chart, sheetId, start, count);
            }
    }

    // chart-binding F1 follow-up: widened from private to internal (see RemapChartSeriesFormattingForColumnInsert above).
    internal static void RemapChartSeriesFormattingForRowDelete(ChartModel chart, SheetId sheetId, uint start, uint count)
    {
        if (chart.DataRange.Start.Sheet != sheetId) return;
        // A chart whose series are independent references (data on another sheet, say) keeps a
        // series whose cells are deleted, as #REF! (checked in Excel); the formula rewrite does that,
        // so its series and their formatting keep their indexes.
        if (chart.EmbeddedSeriesData is { Count: > 0 }) return;
        if (!chart.SeriesInRows) return;
        if (chart.Type is ChartType.Bubble or ChartType.Scatter) return;

        var startRow = chart.DataRange.Start.Row;
        var endRow = chart.DataRange.End.Row;
        var dataStartRow = chart.FirstColIsCategories && endRow > startRow ? startRow + 1 : startRow;
        if (dataStartRow > endRow) return;

        var deleteStart = start;
        var deleteEnd = start + count - 1;
        var overlapStart = Math.Max(deleteStart, dataStartRow);
        var overlapEnd = Math.Min(deleteEnd, endRow);
        if (overlapStart > overlapEnd) return; // deletion never touches a plotted series row

        var posLo = (int)(overlapStart - dataStartRow);
        var posHi = (int)(overlapEnd - dataStartRow);
        var removedCount = posHi - posLo + 1;
        RemapChartSeriesIndexedCollectionsForDelete(chart, posLo, posHi, removedCount);
    }

    // ── Per-POINT (PointIndex) chart formatting shifting ───────────────────────
    // The functions above only ever touch SeriesIndex -- they remap the axis that carries
    // *series* identity (columns by default, rows when SeriesInRows is set). PointIndex is
    // the point's 0-based position along the ORTHOGONAL (category) axis: literally
    // `row - dataStartRow` in the default orientation (see ChartRenderer.cs's
    // `var row = dataStartRow + (uint)pointIndex;`) or `col - dataStartCol` once SeriesInRows
    // transposes the plotted grid. A row insert/delete on a default (SeriesInRows == false)
    // chart therefore edits the POINT axis, not the series axis -- and vice versa for a
    // Switch-Row/Column (SeriesInRows == true) chart, where a COLUMN insert/delete is the point-
    // axis edit. Without this, ChartPointFillFormat/ChartPointMarkerFormat/
    // ChartPointDataLabelFormat/ChartPointExplosion/ChartRangeDataLabel/
    // ChartSeriesRangeDataLabels.Points stay pinned to their old numeric PointIndex and silently
    // reattach to the wrong data point after the shift.
    private static void RemapChartPointIndexedCollectionsForInsert(ChartModel chart, int boundary, int delta)
    {
        chart.PointFillColors = RemapIndexedItemsForInsert(chart.PointFillColors, p => p.PointIndex, (p, v) => p with { PointIndex = v }, boundary, delta);
        chart.PointMarkerFormats = RemapIndexedItemsForInsert(chart.PointMarkerFormats, f => f.PointIndex, (f, v) => f with { PointIndex = v }, boundary, delta);
        chart.PointDataLabelFormats = RemapIndexedItemsForInsert(chart.PointDataLabelFormats, f => f.PointIndex, (f, v) => f with { PointIndex = v }, boundary, delta);
        chart.ExplodedSlices = RemapIndexedItemsForInsert(chart.ExplodedSlices, s => s.PointIndex, (s, v) => s with { PointIndex = v }, boundary, delta);
        chart.RangeDataLabels = RemapIndexedItemsForInsert(chart.RangeDataLabels, l => l.PointIndex, (l, v) => l with { PointIndex = v }, boundary, delta);
        chart.SeriesRangeDataLabels = RemapSeriesRangeDataLabelsForPointInsert(
            chart.SeriesRangeDataLabels, boundary, delta);
    }

    /// <summary>Delete counterpart of <see cref="RemapChartPointIndexedCollectionsForInsert"/>. Any
    /// point-level override whose PointIndex falls inside the deleted band [posLo, posHi] is DROPPED
    /// (that data point no longer exists); every surviving point after the deleted band has its
    /// PointIndex shifted down by removedCount.</summary>
    private static void RemapChartPointIndexedCollectionsForDelete(ChartModel chart, int posLo, int posHi, int removedCount)
    {
        chart.PointFillColors = RemapIndexedItemsForDelete(chart.PointFillColors, p => p.PointIndex, (p, v) => p with { PointIndex = v }, posLo, posHi, removedCount);
        chart.PointMarkerFormats = RemapIndexedItemsForDelete(chart.PointMarkerFormats, f => f.PointIndex, (f, v) => f with { PointIndex = v }, posLo, posHi, removedCount);
        chart.PointDataLabelFormats = RemapIndexedItemsForDelete(chart.PointDataLabelFormats, f => f.PointIndex, (f, v) => f with { PointIndex = v }, posLo, posHi, removedCount);
        chart.ExplodedSlices = RemapIndexedItemsForDelete(chart.ExplodedSlices, s => s.PointIndex, (s, v) => s with { PointIndex = v }, posLo, posHi, removedCount);
        chart.RangeDataLabels = RemapIndexedItemsForDelete(chart.RangeDataLabels, l => l.PointIndex, (l, v) => l with { PointIndex = v }, posLo, posHi, removedCount);
        chart.SeriesRangeDataLabels = RemapSeriesRangeDataLabelsForPointDelete(
            chart.SeriesRangeDataLabels, posLo, posHi, removedCount);
    }

    private static List<ChartSeriesRangeDataLabels> RemapSeriesRangeDataLabelsForPointInsert(
        List<ChartSeriesRangeDataLabels> entries, int boundary, int delta)
    {
        List<ChartSeriesRangeDataLabels>? result = null;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var points = RemapIndexedItemsForInsert(
                entry.Points, p => p.PointIndex, (p, v) => p with { PointIndex = v }, boundary, delta);
            var pointCount = entry.PointCount is int count ? count + delta : entry.PointCount;
            var changed = !ReferenceEquals(points, entry.Points) || pointCount != entry.PointCount;
            if (changed)
            {
                result ??= CopyPrefix(entries, i);
                result.Add(entry with { PointCount = pointCount, Points = points });
            }
            else
            {
                result?.Add(entry);
            }
        }

        return result ?? entries;
    }

    private static List<ChartSeriesRangeDataLabels> RemapSeriesRangeDataLabelsForPointDelete(
        List<ChartSeriesRangeDataLabels> entries, int posLo, int posHi, int removedCount)
    {
        List<ChartSeriesRangeDataLabels>? result = null;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var points = RemapIndexedItemsForDelete(
                entry.Points, p => p.PointIndex, (p, v) => p with { PointIndex = v }, posLo, posHi, removedCount);
            var pointCount = entry.PointCount is int count ? Math.Max(0, count - removedCount) : entry.PointCount;
            var changed = !ReferenceEquals(points, entry.Points) || pointCount != entry.PointCount;
            if (changed)
            {
                result ??= CopyPrefix(entries, i);
                result.Add(entry with { PointCount = pointCount, Points = points });
            }
            else
            {
                result?.Add(entry);
            }
        }

        return result ?? entries;
    }

    /// <summary>
    /// Row insert on a DEFAULT-orientation chart (SeriesInRows == false): rows are the POINT axis,
    /// so a row inserted strictly inside the plotted point span shifts every point-level override at
    /// or after it. Mirrors <see cref="RemapChartSeriesFormattingForColumnInsert"/>'s dataStartCol
    /// computation but off the row axis and gated on FirstRowIsHeader (the flag that gates the
    /// category-header ROW in the un-transposed, default orientation -- see ChartRenderer.cs:116).
    /// </summary>
    // chart-binding F1 follow-up: widened from private to internal (see RemapChartSeriesFormattingForColumnInsert above).
    internal static void RemapChartPointFormattingForRowInsert(ChartModel chart, SheetId sheetId, uint start, uint count)
    {
        if (chart.DataRange.Start.Sheet != sheetId) return;
        if (chart.SeriesInRows) return; // rows are the point axis only for the default orientation
        if (chart.Type is ChartType.Bubble or ChartType.Scatter) return;

        var startRow = chart.DataRange.Start.Row;
        var endRow = chart.DataRange.End.Row;
        var dataStartRow = chart.FirstRowIsHeader && endRow > startRow ? startRow + 1 : startRow;
        if (dataStartRow > endRow) return; // no plotted points at all

        if (start <= startRow || start > endRow) return; // not interior to the plotted point span

        var boundary = (int)(start - dataStartRow);
        RemapChartPointIndexedCollectionsForInsert(chart, boundary, (int)count);
    }

    /// <summary>Row delete counterpart of <see cref="RemapChartPointFormattingForRowInsert"/>.</summary>
    // chart-binding F1 follow-up: widened from private to internal (see RemapChartSeriesFormattingForColumnInsert above).
    internal static void RemapChartPointFormattingForRowDelete(ChartModel chart, SheetId sheetId, uint start, uint count)
    {
        if (chart.DataRange.Start.Sheet != sheetId) return;
        if (chart.SeriesInRows) return;
        if (chart.Type is ChartType.Bubble or ChartType.Scatter) return;

        var startRow = chart.DataRange.Start.Row;
        var endRow = chart.DataRange.End.Row;
        var dataStartRow = chart.FirstRowIsHeader && endRow > startRow ? startRow + 1 : startRow;
        if (dataStartRow > endRow) return;

        var deleteStart = start;
        var deleteEnd = start + count - 1;
        var overlapStart = Math.Max(deleteStart, dataStartRow);
        var overlapEnd = Math.Min(deleteEnd, endRow);
        if (overlapStart > overlapEnd) return; // deletion never touches a plotted point row

        var posLo = (int)(overlapStart - dataStartRow);
        var posHi = (int)(overlapEnd - dataStartRow);
        RemapChartPointIndexedCollectionsForDelete(chart, posLo, posHi, posHi - posLo + 1);
    }

    /// <summary>
    /// Column insert on a Switch-Row/Column chart (SeriesInRows == true): once
    /// <see cref="ChartRenderer"/> transposes the plotted grid (TransposeCoordinate keeps the
    /// DataRange corner anchored and swaps row/column offsets), columns become the POINT axis and
    /// FirstRowIsHeader -- not FirstColIsCategories -- is the flag that ends up gating the first
    /// COLUMN (symmetric to how <see cref="RemapChartSeriesFormattingForRowInsert"/> documents
    /// FirstColIsCategories gating the first ROW for that function's series axis). Mirrors
    /// <see cref="RemapChartPointFormattingForRowInsert"/> off the orthogonal axis.
    /// </summary>
    // chart-binding F1 follow-up: widened from private to internal (see RemapChartSeriesFormattingForColumnInsert above).
    internal static void RemapChartPointFormattingForColumnInsert(ChartModel chart, SheetId sheetId, uint start, uint count)
    {
        if (chart.DataRange.Start.Sheet != sheetId) return;
        if (!chart.SeriesInRows) return; // columns are the point axis only for a Switch-Row/Column chart
        if (chart.Type is ChartType.Bubble or ChartType.Scatter) return;

        var startCol = chart.DataRange.Start.Col;
        var endCol = chart.DataRange.End.Col;
        var dataStartCol = chart.FirstRowIsHeader && endCol > startCol ? startCol + 1 : startCol;
        if (dataStartCol > endCol) return;

        if (start <= startCol || start > endCol) return;

        var boundary = (int)(start - dataStartCol);
        RemapChartPointIndexedCollectionsForInsert(chart, boundary, (int)count);
    }

    /// <summary>Column delete counterpart of <see cref="RemapChartPointFormattingForColumnInsert"/>.</summary>
    // chart-binding F1 follow-up: widened from private to internal (see RemapChartSeriesFormattingForColumnInsert above).
    internal static void RemapChartPointFormattingForColumnDelete(ChartModel chart, SheetId sheetId, uint start, uint count)
    {
        if (chart.DataRange.Start.Sheet != sheetId) return;
        if (!chart.SeriesInRows) return;
        if (chart.Type is ChartType.Bubble or ChartType.Scatter) return;

        var startCol = chart.DataRange.Start.Col;
        var endCol = chart.DataRange.End.Col;
        var dataStartCol = chart.FirstRowIsHeader && endCol > startCol ? startCol + 1 : startCol;
        if (dataStartCol > endCol) return;

        var deleteStart = start;
        var deleteEnd = start + count - 1;
        var overlapStart = Math.Max(deleteStart, dataStartCol);
        var overlapEnd = Math.Min(deleteEnd, endCol);
        if (overlapStart > overlapEnd) return; // deletion never touches a plotted point column

        var posLo = (int)(overlapStart - dataStartCol);
        var posHi = (int)(overlapEnd - dataStartCol);
        RemapChartPointIndexedCollectionsForDelete(chart, posLo, posHi, posHi - posLo + 1);
    }

    // ── Verbatim series formula / data-label formula shifting ─────────────────
    // VerbatimSeriesFormulas holds multi-area or non-rectangular series formula
    // strings that cannot be expressed as a single GridRange. They must also be
    // shifted on structural edits so the chart source references stay correct.
    // SeriesRangeDataLabels.Formula holds the c15:f source formula for "value
    // from cells" data labels and likewise needs shifting.
    //
    // EmbeddedSeriesData is purely cached numeric/string data (numCache/strCache)
    // with no reference strings — leave it untouched.

    /// <summary>
    /// Snapshot of a chart's reference-bearing formula fields and raw category XML for undo.
    /// Keyed by chart index within <see cref="Sheet.Charts"/>.
    /// </summary>
    internal sealed class ChartVerbatimSnapshot
    {
        public List<ChartSeriesVerbatimFormulas>? VerbatimSeriesFormulas { get; init; }
        public List<ChartSeriesNameOverride>? SeriesNameOverrides { get; init; }
        public string? StockVolumeNameFormula { get; init; }
        public List<ChartStockDataReference>? StockDataReferences { get; init; }
        // Per-series data-label formula snapshot: (SeriesIndex, Formula?)
        public List<(int SeriesIndex, string? Formula)>? DataLabelFormulas { get; init; }
        // R100: snapshot of the verbatim multi-level category <c:cat> raw-XML entries so a
        // structural-edit undo restores the pre-edit <c:f> formula text alongside the other
        // verbatim collections (see ChartFormulaFieldTransformer.TransformRawFormulaXml).
        public List<ChartSeriesRawXmlEntry>? MultiLevelCategoryXml { get; init; }
        // Per-series error-bar formulas and extra <c:errBars> XML may also contain source ranges.
        public List<ChartSeriesErrorBars>? SeriesErrorBars { get; init; }
        public List<ChartSeriesRawXmlEntry>? AdditionalSeriesErrorBarsXml { get; init; }
        // Custom error-bar plus/minus range-source formulas (R16-chart-datasource-editing-1).
        // ErrorBarsCaptured distinguishes "chart had error-bar formulas" from "not captured".
        public bool ErrorBarsCaptured { get; init; }
        public string? ErrorBarPlusRangeFormula { get; init; }
        public string? ErrorBarMinusRangeFormula { get; init; }
    }

    /// <summary>
    /// Workbook-wide snapshot of <see cref="ChartVerbatimSnapshot"/>s, keyed by the
    /// hosting sheet so <see cref="RestoreChartVerbatimFormulas(Workbook, List{ChartVerbatimWorkbookSnapshot}?)"/>
    /// can restore each chart on its own sheet regardless of which sheet triggered the edit.
    /// </summary>
    internal sealed class ChartVerbatimWorkbookSnapshot
    {
        public required SheetId HostSheet { get; init; }
        public required List<ChartVerbatimSnapshot?> Charts { get; init; }
    }

    /// <summary>
    /// Captures the verbatim series formulas and data-label source formulas for
    /// all charts on the sheet so they can be restored on undo.
    /// </summary>
    internal static List<ChartVerbatimSnapshot?> CaptureChartVerbatimFormulas(Sheet sheet)
    {
        var result = new List<ChartVerbatimSnapshot?>(sheet.Charts.Count);
        foreach (var chart in sheet.Charts)
            result.Add(CaptureChartVerbatimFormulas(chart));
        return result;
    }

    private static ChartVerbatimSnapshot? CaptureChartVerbatimFormulas(ChartModel chart)
    {
        List<ChartSeriesVerbatimFormulas>? verbatim = null;
        if (chart.VerbatimSeriesFormulas is { Count: > 0 } vf)
        {
            verbatim = new List<ChartSeriesVerbatimFormulas>(vf.Count);
            foreach (var f in vf)
                verbatim.Add(f); // records are immutable — safe to share
        }

        List<ChartSeriesNameOverride>? seriesNameOverrides = null;
        if (chart.SeriesNameOverrides is { Count: > 0 } names)
            seriesNameOverrides = new List<ChartSeriesNameOverride>(names);

        List<(int, string?)>? dlFormulas = null;
        if (chart.SeriesRangeDataLabels is { Count: > 0 } dl)
        {
            dlFormulas = new List<(int, string?)>(dl.Count);
            foreach (var d in dl)
                dlFormulas.Add((d.SeriesIndex, d.Formula));
        }

        var hasErrorBars = chart.ErrorBarPlusRangeFormula is not null || chart.ErrorBarMinusRangeFormula is not null;

        List<ChartSeriesRawXmlEntry>? multiLevelCategory = null;
        if (chart.MultiLevelCategoryXml is { Count: > 0 } mlc)
            multiLevelCategory = new List<ChartSeriesRawXmlEntry>(mlc); // records are immutable — safe to share

        List<ChartSeriesErrorBars>? seriesErrorBars = null;
        if (chart.SeriesErrorBars is { Count: > 0 } perSeriesErrorBars)
            seriesErrorBars = new List<ChartSeriesErrorBars>(perSeriesErrorBars);

        List<ChartSeriesRawXmlEntry>? additionalSeriesErrorBars = null;
        if (chart.AdditionalSeriesErrorBarsXml is { Count: > 0 } additionalErrorBars)
            additionalSeriesErrorBars = new List<ChartSeriesRawXmlEntry>(additionalErrorBars);

        return verbatim is not null || seriesNameOverrides is not null || chart.StockVolumeNameFormula is not null || chart.StockDataReferences.Count > 0 || dlFormulas is not null || hasErrorBars ||
               multiLevelCategory is not null || seriesErrorBars is not null || additionalSeriesErrorBars is not null
            ? new ChartVerbatimSnapshot
            {
                VerbatimSeriesFormulas    = verbatim,
                SeriesNameOverrides      = seriesNameOverrides,
                StockVolumeNameFormula   = chart.StockVolumeNameFormula,
                StockDataReferences = chart.StockDataReferences.ToList(),
                DataLabelFormulas         = dlFormulas,
                ErrorBarsCaptured         = hasErrorBars,
                ErrorBarPlusRangeFormula  = chart.ErrorBarPlusRangeFormula,
                ErrorBarMinusRangeFormula = chart.ErrorBarMinusRangeFormula,
                MultiLevelCategoryXml     = multiLevelCategory,
                SeriesErrorBars           = seriesErrorBars,
                AdditionalSeriesErrorBarsXml = additionalSeriesErrorBars
            }
            : null;
    }

    /// <summary>
    /// Captures the verbatim series/data-label formulas for every chart on every sheet
    /// in the workbook (see <see cref="CaptureChartVerbatimFormulas(Sheet)"/>).
    /// </summary>
    internal static List<ChartVerbatimWorkbookSnapshot> CaptureChartVerbatimFormulas(Workbook workbook)
    {
        var result = new List<ChartVerbatimWorkbookSnapshot>(workbook.Sheets.Count);
        foreach (var s in workbook.Sheets)
        {
            if (s.Charts.Count == 0) continue;
            result.Add(new ChartVerbatimWorkbookSnapshot
            {
                HostSheet = s.Id,
                Charts    = CaptureChartVerbatimFormulas(s)
            });
        }
        return result;
    }

    [Flags]
    internal enum ChartStructuralSnapshotFeatures
    {
        None = 0,
        SeriesColumnMappings = 1,
        Positions = 2
    }

    internal sealed class ChartStructuralSnapshot
    {
        public required GridRange DataRange { get; init; }
        public List<ChartSeriesColumnMapping>? SeriesColumnMappings { get; init; }
        public required ChartSeriesFormattingSnapshot SeriesFormatting { get; init; }
        public ChartVerbatimSnapshot? VerbatimFormulas { get; init; }
        public ChartPositionSnapshot? Position { get; init; }
    }

    internal sealed class ChartStructuralSheetSnapshot
    {
        public required SheetId HostSheet { get; init; }
        public required List<ChartStructuralSnapshot> Charts { get; init; }
    }

    internal sealed class ChartStructuralWorkbookSnapshot
    {
        public required List<ChartStructuralSheetSnapshot> Sheets { get; init; }
    }

    /// <summary>
    /// Captures all chart state shared by structural row, column, and band-cell commands in one
    /// workbook traversal. A null mapping/position means that optional component was not requested;
    /// an empty non-null mapping is a captured empty list and must be restored as such.
    /// </summary>
    internal static ChartStructuralWorkbookSnapshot CaptureChartStructuralState(
        Workbook workbook,
        Sheet positionHostSheet,
        ChartStructuralSnapshotFeatures features)
    {
        var sheets = new List<ChartStructuralSheetSnapshot>(workbook.Sheets.Count);
        var captureMappings = features.HasFlag(ChartStructuralSnapshotFeatures.SeriesColumnMappings);
        var capturePositions = features.HasFlag(ChartStructuralSnapshotFeatures.Positions);

        foreach (var sheet in workbook.Sheets)
        {
            if (sheet.Charts.Count == 0)
                continue;

            var charts = new List<ChartStructuralSnapshot>(sheet.Charts.Count);
            foreach (var chart in sheet.Charts)
            {
                charts.Add(new ChartStructuralSnapshot
                {
                    DataRange = chart.DataRange,
                    SeriesColumnMappings = captureMappings
                        ? new List<ChartSeriesColumnMapping>(chart.SeriesColumnMappings)
                        : null,
                    SeriesFormatting = CaptureChartSeriesFormatting(chart),
                    VerbatimFormulas = CaptureChartVerbatimFormulas(chart),
                    Position = capturePositions && sheet.Id == positionHostSheet.Id
                        ? new ChartPositionSnapshot { Chart = chart, Left = chart.Left, Top = chart.Top, Width = chart.Width, Height = chart.Height }
                        : null
                });
            }

            sheets.Add(new ChartStructuralSheetSnapshot
            {
                HostSheet = sheet.Id,
                Charts = charts
            });
        }

        return new ChartStructuralWorkbookSnapshot { Sheets = sheets };
    }

    internal static void RestoreChartStructuralVerbatimFormulas(
        Workbook workbook,
        ChartStructuralWorkbookSnapshot snapshot)
    {
        foreach (var entry in snapshot.Sheets)
        {
            var sheet = workbook.GetSheet(entry.HostSheet);
            if (sheet is null)
                continue;

            for (var i = 0; i < sheet.Charts.Count && i < entry.Charts.Count; i++)
            {
                if (entry.Charts[i].VerbatimFormulas is { } verbatim)
                    RestoreChartVerbatimFormulas(sheet.Charts[i], verbatim);
            }
        }
    }

    /// <summary>
    /// Restores the non-verbatim chart phase in the same component order as the former standalone
    /// helpers: DataRange, optional column mappings, series formatting, then drawing position.
    /// </summary>
    internal static void RestoreChartStructuralState(
        Workbook workbook,
        ChartStructuralWorkbookSnapshot snapshot)
    {
        foreach (var entry in snapshot.Sheets)
        {
            var sheet = workbook.GetSheet(entry.HostSheet);
            if (sheet is null)
                continue;

            for (var i = 0; i < sheet.Charts.Count && i < entry.Charts.Count; i++)
            {
                var chart = sheet.Charts[i];
                var chartSnapshot = entry.Charts[i];
                chart.DataRange = chartSnapshot.DataRange;
                if (chartSnapshot.SeriesColumnMappings is { } mappings)
                    chart.SeriesColumnMappings = mappings;
                RestoreChartSeriesFormatting(chart, chartSnapshot.SeriesFormatting);
                if (chartSnapshot.Position is { } position)
                {
                    position.Chart.Left = position.Left;
                    position.Chart.Top = position.Top;
                    if (position.Width > 0) position.Chart.Width = position.Width;
                    if (position.Height > 0) position.Chart.Height = position.Height;
                }
            }
        }
    }

    /// <summary>
    /// Rewrites cell references inside verbatim series formulas and data-label
    /// source formulas for all charts on the sheet, using the same
    /// <see cref="FormulaRewriter"/> path used for cell formulas.
    /// </summary>
    internal static void RewriteChartVerbatimFormulas(
        Sheet sheet, RewriteOperation op, string hostSheetName)
    {
        foreach (var chart in sheet.Charts)
        {
            if (chart.VerbatimSeriesFormulas is { Count: > 0 } vf)
            {
                for (int i = 0; i < vf.Count; i++)
                {
                    var entry = vf[i];
                    var newVal = RewriteVerbatimFormula(entry.ValFormula, op, hostSheetName);
                    var newCat = RewriteVerbatimFormula(entry.CatFormula, op, hostSheetName);
                    var newTx  = RewriteVerbatimFormula(entry.TxFormula,  op, hostSheetName);
                    // A bubble chart's sizes are a reference like its values: Excel moves them too.
                    var newSize = RewriteVerbatimFormula(entry.BubbleSizeFormula, op, hostSheetName);
                    if (!ReferenceEquals(newVal, entry.ValFormula) ||
                        !ReferenceEquals(newCat, entry.CatFormula) ||
                        !ReferenceEquals(newTx,  entry.TxFormula) ||
                        !ReferenceEquals(newSize, entry.BubbleSizeFormula))
                    {
                        vf[i] = entry with
                        {
                            ValFormula = newVal,
                            CatFormula = newCat,
                            TxFormula  = newTx,
                            BubbleSizeFormula = newSize
                        };
                    }
                }
            }

            chart.StockVolumeNameFormula = RewriteVerbatimFormula(chart.StockVolumeNameFormula, op, hostSheetName);
            chart.StockDataReferences = chart.StockDataReferences.Select(entry => entry with
            {
                ValuesFormula = RewriteVerbatimFormula(entry.ValuesFormula, op, hostSheetName) ?? entry.ValuesFormula,
                NameFormula = RewriteVerbatimFormula(entry.NameFormula, op, hostSheetName),
                CategoryFormula = RewriteVerbatimFormula(entry.CategoryFormula, op, hostSheetName)
            }).ToList();
            if (chart.SeriesNameOverrides is { Count: > 0 } nameOverrides)
            {
                for (int i = 0; i < nameOverrides.Count; i++)
                {
                    var entry = nameOverrides[i];
                    var rewritten = RewriteVerbatimFormula(entry.Formula, op, hostSheetName);
                    if (!ReferenceEquals(rewritten, entry.Formula) && rewritten is not null)
                        nameOverrides[i] = entry with { Formula = rewritten };
                }
            }

            if (chart.SeriesRangeDataLabels is { Count: > 0 } dl)
            {
                for (int i = 0; i < dl.Count; i++)
                {
                    var entry = dl[i];
                    if (entry.Formula is not { } formula)
                        continue;
                    var rewritten = FormulaRewriter.Rewrite(formula, op, hostSheetName);
                    if (rewritten is not null && rewritten != formula)
                        dl[i] = entry with { Formula = rewritten };
                }
            }

            // R16-chart-datasource-editing-1: custom error-bar +/- range formulas track
            // structural edits just like the series value/category formulas above.
            var newPlus  = RewriteVerbatimFormula(chart.ErrorBarPlusRangeFormula,  op, hostSheetName);
            var newMinus = RewriteVerbatimFormula(chart.ErrorBarMinusRangeFormula, op, hostSheetName);
            if (!ReferenceEquals(newPlus, chart.ErrorBarPlusRangeFormula))
                chart.ErrorBarPlusRangeFormula = newPlus;
            if (!ReferenceEquals(newMinus, chart.ErrorBarMinusRangeFormula))
                chart.ErrorBarMinusRangeFormula = newMinus;

            if (chart.SeriesErrorBars is { Count: > 0 } seriesErrorBars)
            {
                for (int i = 0; i < seriesErrorBars.Count; i++)
                {
                    var entry = seriesErrorBars[i];
                    var plus = RewriteVerbatimFormula(entry.PlusRangeFormula, op, hostSheetName);
                    var minus = RewriteVerbatimFormula(entry.MinusRangeFormula, op, hostSheetName);
                    if (!ReferenceEquals(plus, entry.PlusRangeFormula) || !ReferenceEquals(minus, entry.MinusRangeFormula))
                        seriesErrorBars[i] = entry with { PlusRangeFormula = plus, MinusRangeFormula = minus };
                }
            }

            ChartFormulaFieldTransformer.TransformRawFormulaXml(
                chart.MultiLevelCategoryXml,
                formula => RewriteVerbatimFormula(formula, op, hostSheetName));
            ChartFormulaFieldTransformer.TransformRawFormulaXml(
                chart.AdditionalSeriesErrorBarsXml,
                formula => RewriteVerbatimFormula(formula, op, hostSheetName));
        }
    }

    /// <summary>
    /// Rewrites verbatim series/data-label formulas for every chart on every sheet in the
    /// workbook for a structural operation on <paramref name="op"/>'s sheet. Each chart's
    /// own hosting sheet name (not necessarily the edited sheet) is passed as the
    /// <c>hostSheetName</c> so unqualified refs inside a chart's verbatim formula — if any —
    /// resolve relative to the sheet the chart actually lives on, matching how
    /// <see cref="RewriteAllFormulas"/> uses each cell's own sheet.
    /// </summary>
    internal static void RewriteChartVerbatimFormulas(Workbook workbook, RewriteOperation op)
    {
        foreach (var s in workbook.Sheets)
            RewriteChartVerbatimFormulas(s, op, s.Name);
    }

    /// <summary>
    /// Restores verbatim series formulas and data-label source formulas from a
    /// snapshot captured by <see cref="CaptureChartVerbatimFormulas(Sheet)"/>.
    /// </summary>
    internal static void RestoreChartVerbatimFormulas(
        Sheet sheet, List<ChartVerbatimSnapshot?>? snapshot)
    {
        if (snapshot is null) return;
        for (int i = 0; i < sheet.Charts.Count && i < snapshot.Count; i++)
        {
            if (snapshot[i] is { } chartSnapshot)
                RestoreChartVerbatimFormulas(sheet.Charts[i], chartSnapshot);
        }
    }

    private static void RestoreChartVerbatimFormulas(ChartModel chart, ChartVerbatimSnapshot snapshot)
    {
        if (snapshot.VerbatimSeriesFormulas is not null)
        {
            if (chart.VerbatimSeriesFormulas is null)
                chart.VerbatimSeriesFormulas = new List<ChartSeriesVerbatimFormulas>(snapshot.VerbatimSeriesFormulas.Count);
            else
                chart.VerbatimSeriesFormulas.Clear();
            chart.VerbatimSeriesFormulas.AddRange(snapshot.VerbatimSeriesFormulas);
        }

        chart.StockVolumeNameFormula = snapshot.StockVolumeNameFormula;
        chart.StockDataReferences = snapshot.StockDataReferences?.ToList() ?? [];
        if (snapshot.SeriesNameOverrides is not null)
        {
            chart.SeriesNameOverrides.Clear();
            chart.SeriesNameOverrides.AddRange(snapshot.SeriesNameOverrides);
        }

        if (snapshot.DataLabelFormulas is not null)
        {
            // Restore only the Formula field of each snapshotted entry; leave
            // PointCount and Points (cached display strings) untouched because
            // they are derived from data, not from cell references.
            var dlIndex = chart.SeriesRangeDataLabels
                .Select((d, idx) => (d, idx))
                .ToDictionary(t => t.d.SeriesIndex, t => t.idx);
            foreach (var (seriesIndex, formula) in snapshot.DataLabelFormulas)
            {
                if (dlIndex.TryGetValue(seriesIndex, out var listIdx))
                {
                    var entry = chart.SeriesRangeDataLabels[listIdx];
                    chart.SeriesRangeDataLabels[listIdx] = entry with { Formula = formula };
                }
            }
        }

        // R16-chart-datasource-editing-1: undo restores the pre-edit error-bar range formulas.
        if (snapshot.ErrorBarsCaptured)
        {
            chart.ErrorBarPlusRangeFormula = snapshot.ErrorBarPlusRangeFormula;
            chart.ErrorBarMinusRangeFormula = snapshot.ErrorBarMinusRangeFormula;
        }

        // R100: undo restores the pre-edit multi-level category <c:cat> raw XML.
        if (snapshot.MultiLevelCategoryXml is not null)
        {
            chart.MultiLevelCategoryXml.Clear();
            chart.MultiLevelCategoryXml.AddRange(snapshot.MultiLevelCategoryXml);
        }

        if (snapshot.SeriesErrorBars is not null)
        {
            chart.SeriesErrorBars.Clear();
            chart.SeriesErrorBars.AddRange(snapshot.SeriesErrorBars);
        }

        if (snapshot.AdditionalSeriesErrorBarsXml is not null)
        {
            chart.AdditionalSeriesErrorBarsXml.Clear();
            chart.AdditionalSeriesErrorBarsXml.AddRange(snapshot.AdditionalSeriesErrorBarsXml);
        }
    }

    /// <summary>
    /// Restores verbatim series/data-label formulas for every chart on every sheet from
    /// a snapshot captured by <see cref="CaptureChartVerbatimFormulas(Workbook)"/>.
    /// </summary>
    internal static void RestoreChartVerbatimFormulas(Workbook workbook, List<ChartVerbatimWorkbookSnapshot>? snapshot)
    {
        if (snapshot is null) return;
        foreach (var entry in snapshot)
        {
            var sheet = workbook.GetSheet(entry.HostSheet);
            if (sheet is null) continue;
            RestoreChartVerbatimFormulas(sheet, entry.Charts);
        }
    }

    // Rewrites a single verbatim formula string that may contain a '=' prefix and/or
    // surrounding parentheses and/or a comma-separated multi-area union.
    //
    // The REAL OOXML <c:f> format for multi-area unions is:
    //   (Sheet1!$A$1:$A$5,Sheet1!$C$1:$C$5)   — parentheses, NO leading '='
    // This parenthesised form is exactly why these formulas land on the verbatim path:
    // the leading '(' makes TryParseFormulaRange fail.  A formula that also happens to
    // carry a '=' prefix (an edge-case form) is handled too.
    //
    // FormulaRewriter handles single range/cell expressions but not top-level comma unions,
    // so we strip the wrapper characters, split on unquoted commas, rewrite each area
    // individually, then re-wrap with the original wrapper characters.
    private static string? RewriteVerbatimFormula(
        string? formula, RewriteOperation op, string hostSheetName)
    {
        if (formula is null) return null;

        // Strip optional leading '=' (not present in the <c:f> form, but kept for safety).
        bool hasPrefix = formula.Length > 0 && formula[0] == '=';
        var body = hasPrefix ? formula[1..] : formula;

        // Strip balanced surrounding parentheses — the OOXML multi-area form is
        // "(Area1,Area2,...)" with NO '='.  We detect this so SplitOnUnquotedCommas
        // receives clean area strings without unbalanced '(' or ')' fragments.
        bool hasParens = body.Length >= 2 && body[0] == '(' && body[^1] == ')';
        if (hasParens)
            body = body[1..^1];

        // Split on unquoted commas to handle multi-area unions.
        var areas = SplitOnUnquotedCommas(body);
        bool anyChanged = false;
        var rewrittenAreas = new string[areas.Length];
        for (int i = 0; i < areas.Length; i++)
        {
            var area = areas[i];
            var rw = FormulaRewriter.Rewrite(area, op, hostSheetName);
            if (rw is not null && rw != area)
            {
                rewrittenAreas[i] = rw;
                anyChanged = true;
            }
            else
            {
                rewrittenAreas[i] = area;
            }
        }

        if (!anyChanged)
            return formula; // no change — return original (same reference for caller)

        var newBody = string.Join(",", rewrittenAreas);
        if (hasParens)
            newBody = "(" + newBody + ")";
        return hasPrefix ? "=" + newBody : newBody;
    }

    // Splits a comma-separated area-union string on commas that are not inside
    // single-quoted sheet names (e.g. 'Sheet, Name'!A1 must not be split on the
    // comma inside the quotes).
    private static string[] SplitOnUnquotedCommas(string text)
    {
        var parts = new List<string>();
        int start = 0;
        bool inQuote = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\'')
            {
                // Two consecutive single-quotes inside a quoted name are an escape.
                if (inQuote && i + 1 < text.Length && text[i + 1] == '\'')
                    i++; // skip escaped quote
                else
                    inQuote = !inQuote;
            }
            else if (c == ',' && !inQuote)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }
        parts.Add(text[start..]);
        return parts.ToArray();
    }

    /// <summary>
    /// R100: rewrites every chart on every sheet in the workbook whose verbatim series
    /// formulas (Val/Cat/Tx/BubbleSize), series-range data-label source formulas, or
    /// error-bar range formulas reference the table <paramref name="op"/> is renaming --
    /// the chart-formula counterpart of <see cref="RewriteRuleFormulas"/> for CF/DV rules,
    /// used by <c>RenameStructuredTableCommand</c> so a table rename fixes every chart in
    /// the workbook, not just cell formulas and CF/DV rules.
    /// <para>
    /// Deliberately does NOT reuse <see cref="RewriteChartVerbatimFormulas(Sheet, RewriteOperation, string)"/>
    /// / <see cref="RewriteVerbatimFormula"/>: those pre-split each formula on every
    /// unquoted top-level comma to support OOXML's parenthesised multi-area range union
    /// syntax (e.g. <c>(Sheet1!$A$1:$A$5,Sheet1!$C$1:$C$5)</c>), but a structured reference
    /// like <c>Table1[[#Headers],[Values]]</c> contains an unquoted comma INSIDE its own
    /// bracket pair -- that splitter would corrupt it into two bogus fragments. A table-name
    /// rename can never touch a multi-area union in the first place (unions are plain cell
    /// ranges, never structured references), so this instead runs each formula through
    /// <see cref="FormulaRewriter.Rewrite"/> whole, with no pre-splitting -- mirroring how
    /// <c>DuplicateSheetDrawingCloner.RewriteClonedChartTableReferences</c> hit and solved
    /// the exact same trap for the single-sheet duplicate-sheet path. Revert is handled by
    /// the existing <see cref="CaptureChartVerbatimFormulas(Workbook)"/> /
    /// <see cref="RestoreChartVerbatimFormulas(Workbook, List{ChartVerbatimWorkbookSnapshot})"/>
    /// pair (they snapshot/restore whole records, so BubbleSizeFormula and error bars are
    /// covered automatically).
    /// </para>
    /// </summary>
    internal static void RewriteAllChartFormulasForTableRename(Workbook workbook, RenameTableOp op)
    {
        foreach (var sheet in workbook.Sheets)
        {
            foreach (var chart in sheet.Charts)
                ChartFormulaFieldTransformer.Transform(
                    chart,
                    formula => RewriteWholeChartFormula(formula, op));
        }
    }

    /// <summary>
    /// Runs a single chart verbatim-formula string through <see cref="FormulaRewriter.Rewrite"/>
    /// whole (no comma pre-splitting -- see <see cref="RewriteAllChartFormulasForTableRename"/>).
    /// The host-sheet-name parameter ordinary structural rewrites need is irrelevant for a
    /// <see cref="RenameTableOp"/>: it matches purely by table name, with no
    /// sheet-qualification concept, so any non-null placeholder is safe to pass (mirrors
    /// <c>DuplicateSheetCommand.RewriteFormulaForTableRenames</c>).
    /// </summary>
    private static string? RewriteWholeChartFormula(string? formulaText, RenameTableOp op)
    {
        if (string.IsNullOrWhiteSpace(formulaText))
            return formulaText;

        return FormulaRewriter.Rewrite(formulaText, op, string.Empty) ?? formulaText;
    }
}
