using System.Runtime.CompilerServices;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Layout each sheet had when it was loaded from .xlsx that a save needs to match Excel.
/// Row heights: a save restores a row Excel had
/// auto-fitted only while these are all still in place: inserting, deleting or sorting rows moves
/// heights to other row numbers, and a fixed-height row that lands on a source auto-fit row of the
/// same height must stay fixed.
/// </summary>
internal static class XlsxLoadedSheetLayout
{
    private static readonly ConditionalWeakTable<Sheet, Dictionary<uint, double>> Loaded = new();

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

    public static void Capture(Sheet sheet) =>
        Loaded.AddOrUpdate(sheet, new Dictionary<uint, double>(sheet.RowHeights));

    /// <summary>
    /// True when every height the sheet was loaded with is still on the same row. Heights added
    /// since (a row resized in FreeX, or fitted to a larger font on open) don't count.
    /// </summary>
    public static bool AreInPlace(Sheet? sheet)
    {
        if (sheet is null || !Loaded.TryGetValue(sheet, out var loaded))
            return false;

        foreach (var (row, height) in loaded)
        {
            if (!sheet.RowHeights.TryGetValue(row, out var current) || current != height)
                return false;
        }

        return true;
    }
}
