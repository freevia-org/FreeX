using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public static partial class PivotTableRefreshService
{
    private const string DefaultGrandTotalCaption = "Grand Total";
    internal const string DefaultRowHeaderCaption = "Row Labels";
    internal const string DefaultColumnHeaderCaption = "Column Labels";

    internal static string RowHeaderCaption(PivotTableModel pivotTable) =>
        string.IsNullOrWhiteSpace(pivotTable.RowHeaderCaption) ? DefaultRowHeaderCaption : pivotTable.RowHeaderCaption;

    internal static string ColumnHeaderCaption(PivotTableModel pivotTable) =>
        string.IsNullOrWhiteSpace(pivotTable.ColumnHeaderCaption) ? DefaultColumnHeaderCaption : pivotTable.ColumnHeaderCaption;

    private static string GrandTotalCaption(PivotTableModel pivotTable) =>
        string.IsNullOrWhiteSpace(pivotTable.GrandTotalCaption)
            ? DefaultGrandTotalCaption
            : pivotTable.GrandTotalCaption.Trim();

    private static string GrandTotalCaption(PivotTableModel pivotTable, PivotDataFieldModel dataField, bool singleDataField)
    {
        var caption = GrandTotalCaption(pivotTable);
        return singleDataField ? caption : $"{caption} {dataField.Name}";
    }

    /// <summary>
    /// The caption over a grand-total column. With several values Excel writes "Total Sum of Amt"
    /// (not "Grand Total Sum of Amt") unless the pivot has its own grand-total caption.
    /// </summary>
    private static string ColumnGrandTotalCaption(PivotTableModel pivotTable, PivotDataFieldModel dataField, bool singleDataField)
    {
        if (singleDataField)
            return GrandTotalCaption(pivotTable);
        return string.IsNullOrWhiteSpace(pivotTable.GrandTotalCaption)
            ? $"Total {dataField.Name}"
            : $"{pivotTable.GrandTotalCaption.Trim()} {dataField.Name}";
    }

    private static bool IsPivotGrandTotalCaption(PivotTableModel pivotTable, string value)
    {
        var caption = GrandTotalCaption(pivotTable);
        if (string.Equals(value, caption, StringComparison.OrdinalIgnoreCase))
            return true;

        return pivotTable.DataFields.Any(dataField =>
            string.Equals(value, $"{caption} {dataField.Name}", StringComparison.OrdinalIgnoreCase) ||
            (pivotTable.DataFields.Count > 1 &&
             string.Equals(value, $"Total {dataField.Name}", StringComparison.OrdinalIgnoreCase)));
    }
}
