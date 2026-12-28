namespace FreeX.Core.Model;

/// <summary>
/// The header rows of a rendered pivot report, laid out as Excel lays them out (read from Excel 365
/// for compact, outline and tabular reports with one or two column fields and one or two values).
/// A report with column fields has a caption row ("Column Labels", or the column field names, and the
/// value name when there is only one), then one row per column field level, then a "Values" row when
/// there are several values. The last header row also holds "Row Labels" (or the row field names).
/// A report without column fields has a single header row.
/// </summary>
public static class PivotHeaderLayout
{
    /// <summary>True when several values sit side by side under each column item (Excel's Values field on columns).</summary>
    public static bool HasValuesColumnLevel(PivotTableModel pivotTable) =>
        pivotTable.DataFields.Count > 1 && pivotTable.ColumnFields.Count > 0;

    /// <summary>The number of column-item rows: one per column field, plus the Values row.</summary>
    public static int ColumnLevelCount(PivotTableModel pivotTable) =>
        pivotTable.ColumnFields.Count + (HasValuesColumnLevel(pivotTable) ? 1 : 0);

    /// <summary>Header rows above the first data row of the report body.</summary>
    public static int HeaderRowCount(PivotTableModel pivotTable) =>
        pivotTable.ColumnFields.Count == 0 ? 1 : 1 + ColumnLevelCount(pivotTable);

    /// <summary>
    /// Columns left of the first value column: the row label columns (one in compact form), or, in a
    /// report with column fields but no row fields and a single value, the column that names the value.
    /// </summary>
    public static int LabelColumnCount(PivotTableModel pivotTable)
    {
        if (pivotTable.RowFields.Count == 0)
            return pivotTable.ColumnFields.Count > 0 && pivotTable.DataFields.Count == 1 ? 1 : 0;
        return pivotTable.ReportLayout == PivotReportLayout.Compact && pivotTable.RowFields.Count > 1
            ? 1
            : pivotTable.RowFields.Count;
    }

    /// <summary>The first row of the report body, below the Filters area and the blank row after it.</summary>
    public static uint BodyStartRow(PivotTableModel pivotTable)
    {
        var start = pivotTable.TargetRange.Start.Row;
        var count = pivotTable.PageFields.Count(field => !field.IsUnplacedFilterField);
        if (count == 0)
            return start;

        var wrap = Math.Max(0, pivotTable.PageWrap);
        var pageRows = pivotTable.PageOverThenDown
            ? (uint)(wrap <= 0 ? 1 : (int)Math.Ceiling(count / (double)wrap))
            : (uint)(wrap <= 0 ? count : Math.Min(count, wrap));
        return start + pageRows + 1;
    }

    /// <summary>Offset of the first column-item row from the top of the report body.</summary>
    public static int FirstColumnItemRowOffset(PivotTableModel pivotTable) =>
        pivotTable.ColumnFields.Count == 0 ? 0 : 1;

    /// <summary>True for a report with no fields on any area, as Clear All leaves it.</summary>
    public static bool IsEmptyReport(PivotTableModel pivotTable) =>
        pivotTable.DataFields.Count == 0 &&
        pivotTable.RowFields.Count == 0 &&
        pivotTable.ColumnFields.Count == 0 &&
        pivotTable.PageFields.Count == 0;

    /// <summary>
    /// The area an empty report holds: Excel keeps three columns by eighteen rows from the report's
    /// top-left cell and saves that as the report's location.
    /// </summary>
    public static GridRange EmptyReportRange(PivotTableModel pivotTable)
    {
        var start = pivotTable.TargetRange.Start;
        return new GridRange(start, new CellAddress(start.Sheet, start.Row + 17, start.Col + 2));
    }
}
