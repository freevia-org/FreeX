using System.Globalization;

using FreeX.App.Presentation;
using FreeX.App.Presentation.SlicerTimeline;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PivotUI;

/// <summary>
/// Resolves the data the pivot field pane and header dropdowns need from a worksheet: the active pivot for a
/// given cell, the pivot's source-range column headers (indexed by source field index), and which source
/// columns hold numeric data (so the drag validator defaults a freshly-dropped values field to sum vs.
/// count). Mirrors the desktop host's <c>ReadPivotSourceHeaders</c> while staying UI-free and testable.
/// </summary>
public static class PivotSourceContext
{
    /// <summary>
    /// The pivot whose rendered (or target) range contains <paramref name="activeCell"/>, or null when the
    /// cell is not inside any pivot. Compared by row/column only so a pivot range loaded with a placeholder
    /// sheet id still matches the live active cell (mirrors <c>RibbonContextStateMapper.IsActiveCellInPivot</c>).
    /// </summary>
    public static PivotTableModel? FindActivePivot(Sheet sheet, CellAddress activeCell)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        foreach (var pivot in sheet.PivotTables)
        {
            var range = pivot.LastRenderedRange ?? pivot.TargetRange;
            if (RangeContains(range, activeCell))
                return pivot;
        }

        return null;
    }

    /// <summary>
    /// The header text of each source column, indexed by source field index (column 0 of the source range is
    /// index 0). Returns an empty list when the source sheet is unavailable.
    /// </summary>
    public static IReadOnlyList<string> ReadHeaders(
        Workbook workbook,
        PivotTableModel pivotTable,
        Sheet? fallbackSheet = null)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(pivotTable);

        var sourceSheet = workbook.GetSheet(pivotTable.SourceRange.Start.Sheet) ?? fallbackSheet;
        if (sourceSheet is null)
            return PivotSourceHeaderResolver.Resolve(workbook, pivotTable, []);

        var headers = new List<string>();
        for (var col = pivotTable.SourceRange.Start.Col; col <= pivotTable.SourceRange.End.Col; col++)
        {
            var caption = SpreadsheetDisplayFormatter
                .FormatCellValue(sourceSheet.GetCell(pivotTable.SourceRange.Start.Row, col)?.Value)
                .Trim();
            headers.Add(string.IsNullOrWhiteSpace(caption) ? $"Column {headers.Count + 1}" : caption);
        }

        return PivotSourceHeaderResolver.Resolve(workbook, pivotTable, headers);
    }

    /// <summary>
    /// True when the source column at <paramref name="sourceFieldIndex"/> holds numeric data in its first
    /// data row (the row immediately below the header). Used as the numeric predicate for
    /// <see cref="Presentation.PivotUI.PivotFieldDragValidator"/>.
    /// </summary>
    public static bool IsNumericSourceColumn(
        Workbook workbook,
        PivotTableModel pivotTable,
        int sourceFieldIndex)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(pivotTable);

        var sourceSheet = workbook.GetSheet(pivotTable.SourceRange.Start.Sheet);
        return sourceSheet is not null &&
               sourceFieldIndex >= 0 &&
               PivotUiPlanner.IsNumericSourceField(sourceSheet, pivotTable, sourceFieldIndex);
    }

    public static IReadOnlyList<string> ReadItems(
        Workbook workbook,
        Sheet fallbackSheet,
        PivotTableModel pivotTable,
        int sourceFieldIndex)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(fallbackSheet);
        ArgumentNullException.ThrowIfNull(pivotTable);

        if (TryReadCachedItems(workbook, pivotTable, sourceFieldIndex) is { } cachedItems)
            return cachedItems;

        var sourceSheet = workbook.GetSheet(pivotTable.SourceRange.Start.Sheet) ?? fallbackSheet;
        return PivotFieldItemsReader.ReadItems(
            sourceSheet,
            pivotTable,
            sourceFieldIndex,
            value => SpreadsheetDisplayFormatter.FormatCellValue(value).Trim());
    }

    private static IReadOnlyList<string>? TryReadCachedItems(
        Workbook workbook,
        PivotTableModel pivotTable,
        int sourceFieldIndex)
    {
        if (sourceFieldIndex < 0)
            return null;

        var cache = workbook.PivotCaches.FirstOrDefault(candidate => candidate.CacheId == pivotTable.CacheId);
        if (cache is null || sourceFieldIndex >= cache.Fields.Count)
            return null;

        var field = cache.Fields[sourceFieldIndex];
        if (field.GroupItems is { Count: > 0 } groupItems)
        {
            return groupItems
                .Where(static value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        if (field.SharedItems is not { Count: > 0 } sharedItems)
            return null;

        var items = Enumerable.Range(0, sharedItems.Count)
            .Select(index => field.Grouping == PivotFieldGrouping.None
                ? PivotSharedItemCaptionResolver.Resolve(field, index)
                : PivotTableRefreshService.ResolveFieldItemCaption(ReadCachedScalar(field, index), field))
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .ToList();
        if (field.ContainsBlank && !items.Contains("(blank)", StringComparer.OrdinalIgnoreCase))
            items.Add("(blank)");

        return items
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static value => value, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    private static ScalarValue ReadCachedScalar(PivotCacheFieldModel field, int itemIndex)
    {
        var raw = field.SharedItems![itemIndex];
        var kind = field.SharedItemKinds is { } kinds && itemIndex < kinds.Count
            ? kinds[itemIndex]
            : (char?)null;

        if (kind == 'd' && DateTime.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var date))
        {
            return DateTimeValue.FromDateTime(date);
        }

        if ((kind == 'n' || kind is null) &&
            double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return field.ContainsDate && !field.ContainsNumber
                ? new DateTimeValue(number)
                : new NumberValue(number);
        }

        if (kind == 'b')
        {
            if (bool.TryParse(raw, out var boolean))
                return new BoolValue(boolean);
            if (raw is "1" or "0")
                return new BoolValue(raw == "1");
        }

        return new TextValue(raw);
    }

    private static bool RangeContains(GridRange range, CellAddress addr) =>
        addr.Row >= range.Start.Row && addr.Row <= range.End.Row &&
        addr.Col >= range.Start.Col && addr.Col <= range.End.Col;
}
