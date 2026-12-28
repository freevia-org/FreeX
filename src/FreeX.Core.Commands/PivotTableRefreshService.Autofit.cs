using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public static partial class PivotTableRefreshService
{
    /// <summary>Width of a field button (the drop-down arrow), in column-width units.</summary>
    private const double PivotFieldButtonWidth = 2.56;

    /// <summary>Pixels Excel adds around a number when it fits a column to it.</summary>
    private const double PivotNumberPaddingPixels = 4.0;

    /// <summary>The width of one digit in the default font, in pixels.</summary>
    private const double PivotDigitPixels = 7.0;

    /// <summary>
    /// "Autofit column widths on update", as Excel applies it to the columns a report covers: each
    /// column fits its widest displayed value; a cell holding a field button also makes room for the
    /// button; narrow columns are not widened to the standard width; and in outline and tabular form
    /// the item columns under one column-axis row all fit the widest item on that row. Checked against
    /// Excel through COM. Returns the columns changed, or null when the pivot has nothing rendered.
    /// </summary>
    public static GridRange? AutofitColumns(Workbook workbook, Sheet sheet, PivotTableModel pivotTable)
    {
        if (pivotTable.LastRenderedRange is not { } range)
            return null;

        var buttonCells = PivotFieldButtonCells(sheet, pivotTable);
        var equalizedRows = PivotEqualizedHeaderRowWidths(workbook, sheet, pivotTable, range);
        var valueStartCol = GetPivotBodyStart(pivotTable).Col + (uint)PivotHeaderLayout.LabelColumnCount(pivotTable);
        for (var col = range.Start.Col; col <= range.End.Col; col++)
        {
            var width = 0.0;
            for (var row = range.Start.Row; row <= range.End.Row; row++)
            {
                if (sheet.GetCell(row, col) is not { } cell || cell.Value is null or BlankValue)
                    continue;

                var cellWidth = PivotCellFitWidth(workbook, cell);
                if (buttonCells.Contains((row, col)))
                    cellWidth += PivotFieldButtonWidth;
                if (col >= valueStartCol &&
                    equalizedRows.TryGetValue(row, out var rowWidth) &&
                    !IsPivotTotalColumn(sheet, pivotTable, col))
                    cellWidth = Math.Max(cellWidth, rowWidth);
                width = Math.Max(width, cellWidth);
            }

            if (width > 0)
                sheet.ColumnWidths[col] = Math.Round(Math.Clamp(width, AutoFitSizingService.MinimumColumnWidth, AutoFitSizingService.MaximumColumnWidth), 2);
        }

        return range;
    }

    private static double PivotCellFitWidth(Workbook workbook, Cell cell)
    {
        var style = workbook.GetStyle(cell.StyleId);
        string text;
        try
        {
            text = cell.Value is TextValue textValue
                ? textValue.Value
                : NumberFormatter.Format(cell.Value!, style.NumberFormat, workbook.Uses1904DateSystem);
        }
        catch (Exception)
        {
            text = cell.Value?.ToString() ?? "";
        }

        if (text.Length == 0)
            return 0;

        if (cell.Value is NumberValue)
        {
            // Excel sets digits at the font's whole-pixel digit width, not the outline advance.
            var digits = text.Count(char.IsAsciiDigit);
            var rest = new string(text.Where(ch => !char.IsAsciiDigit(ch)).ToArray());
            var pixels = digits * PivotDigitPixels +
                (rest.Length == 0 ? 0 : AutoFitSizingService.MeasureTextWidthPixels(rest)) +
                PivotNumberPaddingPixels;
            return pixels / 7.0;
        }

        return AutoFitSizingService.EstimateColumnWidth([text], 0);
    }

    /// <summary>The cells that draw a field button: the row and column captions, and filter values.</summary>
    private static HashSet<(uint Row, uint Col)> PivotFieldButtonCells(Sheet sheet, PivotTableModel pivotTable)
    {
        var cells = new HashSet<(uint Row, uint Col)>();
        if (!pivotTable.ShowFieldHeaders)
            return cells;

        var bodyStart = GetPivotBodyStart(pivotTable);
        var lastHeaderRow = bodyStart.Row + (uint)PivotHeaderLayout.HeaderRowCount(pivotTable) - 1;
        var valueStartCol = bodyStart.Col + (uint)PivotHeaderLayout.LabelColumnCount(pivotTable);
        var compact = pivotTable.ReportLayout == PivotReportLayout.Compact;
        if (pivotTable.RowFields.Count > 0)
        {
            var count = compact ? 1 : pivotTable.RowFields.Count;
            for (var index = 0u; index < count; index++)
                cells.Add((lastHeaderRow, bodyStart.Col + index));
        }

        if (pivotTable.ColumnFields.Count > 0)
        {
            var count = compact ? 1 : pivotTable.ColumnFields.Count;
            for (var index = 0u; index < count; index++)
                cells.Add((bodyStart.Row, valueStartCol + index));
        }

        // Filters area: each selected-item cell beside its field caption carries the button.
        var start = pivotTable.TargetRange.Start;
        for (var row = start.Row; row + 1 < bodyStart.Row; row++)
        for (var col = start.Col + 1; col <= pivotTable.TargetRange.End.Col; col++)
        {
            if (sheet.GetCell(row, col - 1)?.Value is TextValue { Value.Length: > 0 } &&
                sheet.GetCell(row, col)?.Value is { } value and not BlankValue)
            {
                cells.Add((row, col));
                col++;
            }
        }

        return cells;
    }

    /// <summary>
    /// In outline and tabular form Excel fits every item column under a column-axis header row to that
    /// row's widest item, so the value columns of one report read as one block.
    /// </summary>
    private static Dictionary<uint, double> PivotEqualizedHeaderRowWidths(
        Workbook workbook, Sheet sheet, PivotTableModel pivotTable, GridRange range)
    {
        var widths = new Dictionary<uint, double>();
        if (pivotTable.ReportLayout == PivotReportLayout.Compact || pivotTable.ColumnFields.Count == 0)
            return widths;

        var bodyStart = GetPivotBodyStart(pivotTable);
        var itemTop = bodyStart.Row + (uint)PivotHeaderLayout.FirstColumnItemRowOffset(pivotTable);
        var levelRows = (uint)PivotHeaderLayout.ColumnLevelCount(pivotTable);
        var valueStartCol = bodyStart.Col + (uint)PivotHeaderLayout.LabelColumnCount(pivotTable);
        for (var row = itemTop; row < itemTop + levelRows; row++)
        {
            var widest = 0.0;
            for (var col = valueStartCol; col <= range.End.Col; col++)
            {
                if (IsPivotTotalColumn(sheet, pivotTable, col) ||
                    sheet.GetCell(row, col) is not { Value: TextValue { Value.Length: > 0 } } cell)
                {
                    continue;
                }

                widest = Math.Max(widest, PivotCellFitWidth(workbook, cell));
            }

            if (widest > 0)
                widths[row] = widest;
        }

        return widths;
    }

    /// <summary>A subtotal or grand-total column: blank on the last column-item row.</summary>
    private static bool IsPivotTotalColumn(Sheet sheet, PivotTableModel pivotTable, uint col)
    {
        if (pivotTable.ColumnFields.Count == 0)
            return false;

        var bodyStart = GetPivotBodyStart(pivotTable);
        if (col < bodyStart.Col + (uint)PivotHeaderLayout.LabelColumnCount(pivotTable))
            return false;

        var lastLevelRow = bodyStart.Row + (uint)PivotHeaderLayout.FirstColumnItemRowOffset(pivotTable) +
            (uint)PivotHeaderLayout.ColumnLevelCount(pivotTable) - 1;
        return sheet.GetCell(lastLevelRow, col)?.Value is null or BlankValue or TextValue { Value.Length: 0 };
    }
}
