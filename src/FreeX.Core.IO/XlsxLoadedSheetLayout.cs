using System.Runtime.CompilerServices;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Layout each sheet had when it was loaded from .xlsx that a save needs to match Excel, and which
/// loaded row each row came from (<see cref="SourceRows"/>), so Excel's own row attributes follow
/// their row through inserts and deletes and stay in place through a sort.
/// </summary>
internal static class XlsxLoadedSheetLayout
{
    private static readonly ConditionalWeakTable<Sheet, Tuple<double, double>> DefaultColumnFileWidths = new();

    /// <summary>
    /// Remembers the width Excel wrote on the sheet's default-width columns (a grouped or hidden
    /// column), which depends on the default font and the display scaling Excel saved at.
    /// </summary>
    public static void CaptureDefaultColumnFileWidth(Sheet sheet, double fileWidth) =>
        DefaultColumnFileWidths.AddOrUpdate(sheet, Tuple.Create(sheet.DefaultColumnWidth, fileWidth));

    /// <summary>That width, while the sheet's default column width is still the one it was loaded with.</summary>
    public static bool TryGetDefaultColumnFileWidth(Sheet sheet, out double fileWidth)
    {
        fileWidth = 0;
        if (!DefaultColumnFileWidths.TryGetValue(sheet, out var captured) || captured.Item1 != sheet.DefaultColumnWidth)
            return false;
        fileWidth = captured.Item2;
        return true;
    }

    private static readonly ConditionalWeakTable<Sheet, Tuple<double, double>> NaturalDefaultRowHeights = new();

    /// <summary>Remembers the natural default row height Excel wrote, in points.</summary>
    public static void CaptureNaturalDefaultRowHeight(Sheet sheet, double points) =>
        NaturalDefaultRowHeights.AddOrUpdate(sheet, Tuple.Create(sheet.DefaultRowHeight, points));

    /// <summary>That height, while the sheet's default row height is still the one it was loaded with.</summary>
    public static double? TryGetNaturalDefaultRowHeight(Sheet sheet) =>
        NaturalDefaultRowHeights.TryGetValue(sheet, out var captured) && captured.Item1 == sheet.DefaultRowHeight
            ? captured.Item2
            : null;

    /// <summary>
    /// After a save, the saved file is what the next save copies row attributes from, and in it
    /// every row is at its own number.
    /// </summary>
    public static void RebaseLoadedRows(Sheet sheet)
    {
        if (sheet.LoadedRowNumbers.Count == 0)
            return;

        var rows = new HashSet<uint>(sheet.LoadedRowNumbers.Keys);
        rows.UnionWith(sheet.RowHeights.Keys);
        rows.UnionWith(sheet.HiddenRows);
        rows.UnionWith(sheet.RowStyles.Keys);
        rows.UnionWith(sheet.RowOutlineLevels.Keys);
        foreach (var ((row, _), _) in sheet.GetOccupiedCellMap())
            rows.Add(row);

        sheet.LoadedRowNumbers.Clear();
        foreach (var row in rows)
            sheet.LoadedRowNumbers[row] = row;

        sheet.AutoFitHeightLoadedRows.Clear();
        foreach (var row in sheet.AutoFitRowHeights)
            sheet.AutoFitHeightLoadedRows[row] = row;
    }

    /// <summary>
    /// For an auto-fitted row, the loaded row its height came from (<see cref="Sheet.AutoFitHeightLoadedRows"/>),
    /// which a sort moves with the row's contents; null where the height is FreeX's own.
    /// </summary>
    public static Func<uint, uint?>? AutoFitHeightSourceRows(Sheet? sheet)
    {
        if (sheet is null || sheet.LoadedRowNumbers.Count == 0)
            return null;

        var loaded = sheet.AutoFitHeightLoadedRows;
        return row => loaded.TryGetValue(row, out var sourceRow) ? sourceRow : null;
    }

    /// <summary>
    /// The loaded row each row of the sheet came from, for the save to copy Excel's own row
    /// attributes (auto-fit height, thickBot, ph) from: <see cref="Sheet.LoadedRowNumbers"/>, which
    /// row inserts and deletes shift and a sort leaves in place, as Excel does. A row that was not in
    /// the file gets none (null). Null for a sheet that was not loaded from .xlsx.
    /// </summary>
    public static Func<uint, uint?>? SourceRows(Sheet? sheet)
    {
        if (sheet is null || sheet.LoadedRowNumbers.Count == 0)
            return null;

        var loaded = sheet.LoadedRowNumbers;
        return row => loaded.TryGetValue(row, out var sourceRow) ? sourceRow : null;
    }
}
