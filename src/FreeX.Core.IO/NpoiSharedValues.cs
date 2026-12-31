using System.Reflection;
using NPOI.HSSF.Record.Aggregates;
using NPOI.HSSF.UserModel;

namespace FreeX.Core.IO;

/// <summary>
/// NPOI gives every sheet it reads without a shared formula, array or data table the same static
/// record list (SharedValueManager.EMPTY). An array formula written to such a sheet was added to
/// that list, so it outlived the save: a later .xls save in the same session, of any workbook,
/// found it at the same cell and wrote its formula in place of the one the user entered.
/// </summary>
internal static class NpoiSharedValues
{
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo? Empty = typeof(SharedValueManager).GetField("EMPTY", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
    private static readonly FieldInfo? RowsAggregate = typeof(NPOI.HSSF.Model.InternalSheet).GetField("_rowsAggregate", Instance);
    private static readonly FieldInfo? Manager = typeof(RowRecordsAggregate).GetField("_sharedValueManager", Instance);

    /// <summary>Gives each sheet that uses the shared static list a list of its own; false when
    /// this NPOI no longer has the fields it is done through, and nothing could be checked.</summary>
    public static bool TryIsolate(HSSFWorkbook workbook)
    {
        if (Empty?.GetValue(null) is not SharedValueManager empty || RowsAggregate is null || Manager is null)
            return false;

        for (var index = 0; index < workbook.NumberOfSheets; index++)
        {
            if (RowsAggregate.GetValue(((HSSFSheet)workbook.GetSheetAt(index)).Sheet) is not RowRecordsAggregate rows)
                return false;
            if (ReferenceEquals(Manager.GetValue(rows), empty))
                Manager.SetValue(rows, SharedValueManager.CreateEmpty());
        }

        return true;
    }

    /// <summary>For a save: stops it when the sheets could not be given lists of their own, since an
    /// array formula written then could take another one's formula.</summary>
    public static void Isolate(HSSFWorkbook workbook)
    {
        if (!TryIsolate(workbook))
            throw new InvalidOperationException("The .xls could not be saved safely with this version of the NPOI library: array formulas might be written with the wrong formula.");
    }
}
