using System.Runtime.CompilerServices;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// The row heights each sheet had when it was loaded from .xlsx. A save restores a row Excel had
/// auto-fitted only while these are all still in place: inserting, deleting or sorting rows moves
/// heights to other row numbers, and a fixed-height row that lands on a source auto-fit row of the
/// same height must stay fixed.
/// </summary>
internal static class XlsxLoadedRowHeights
{
    private static readonly ConditionalWeakTable<Sheet, Dictionary<uint, double>> Loaded = new();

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
