using System.Globalization;
using FreeX.App.Presentation;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PivotUI;

public sealed record GetPivotDataFormulaPlan(string FunctionCall, string Formula);

public static class GetPivotDataFormulaPlanner
{
    public static string? CreatePointModeFunctionCall(
        Workbook workbook,
        CellAddress formulaCell,
        SheetId selectedSheetId,
        GridRange selectedRange,
        bool generateGetPivotData,
        string? selectedWorkbookName)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        if (!generateGetPivotData ||
            selectedWorkbookName is not null ||
            selectedRange.Start != selectedRange.End)
        {
            return null;
        }

        var formulaSheet = workbook.GetSheet(formulaCell.Sheet);
        var pivotSheet = workbook.GetSheet(selectedSheetId);
        return formulaSheet is null || pivotSheet is null
            ? null
            : Create(workbook, formulaSheet, pivotSheet, selectedRange.Start)?.FunctionCall;
    }

    public static GetPivotDataFormulaPlan? Create(
        Workbook workbook,
        Sheet formulaSheet,
        Sheet pivotSheet,
        CellAddress selectedCell)
    {
        var pivotTable = FindPivotTable(pivotSheet, selectedCell);
        if (pivotTable is null)
            return null;

        var headers = ReadPivotSourceHeaders(workbook, pivotTable);
        if (headers.Count == 0 || pivotTable.DataFields.Count == 0)
            return null;

        var materialized = GetPivotMaterializedRange(pivotSheet, pivotTable);
        var firstDataRow = PivotHeaderLayout.BodyStartRow(pivotTable) + (uint)PivotHeaderLayout.HeaderRowCount(pivotTable);
        var rowFieldColumns = PivotRowFieldOutputColumnCount(pivotTable);
        var firstValueColumn = pivotTable.TargetRange.Start.Col + (uint)rowFieldColumns;
        if (selectedCell.Row < firstDataRow ||
            selectedCell.Col < firstValueColumn ||
            selectedCell.Row > materialized.End.Row ||
            selectedCell.Col > materialized.End.Col)
        {
            return null;
        }

        var dataFieldIndex = (int)((selectedCell.Col - firstValueColumn) % (uint)pivotTable.DataFields.Count);
        if (dataFieldIndex < 0 || dataFieldIndex >= pivotTable.DataFields.Count)
            return null;

        var dataField = pivotTable.DataFields[dataFieldIndex];
        var arguments = new List<string>
        {
            QuoteFormulaText(dataField.Name),
            FormatPivotReference(formulaSheet, pivotSheet, pivotTable.TargetRange.Start)
        };

        AddRowFilters(arguments, pivotSheet, pivotTable, headers, selectedCell.Row, firstDataRow);
        AddColumnFilters(arguments, pivotSheet, pivotTable, headers, selectedCell.Col, firstValueColumn);
        AddPageFilters(arguments, pivotTable, headers);

        var functionCall = $"GETPIVOTDATA({string.Join(",", arguments)})";
        return new GetPivotDataFormulaPlan(functionCall, "=" + functionCall);
    }

    private static PivotTableModel? FindPivotTable(Sheet pivotSheet, CellAddress selectedCell)
    {
        foreach (var pivot in pivotSheet.PivotTables)
        {
            if (pivot.TargetRange.Contains(selectedCell))
                return pivot;
        }

        return null;
    }

    private static void AddRowFilters(
        List<string> arguments,
        Sheet sheet,
        PivotTableModel pivotTable,
        IReadOnlyList<string> headers,
        uint selectedRow,
        uint firstDataRow)
    {
        if (pivotTable.RowFields.Count == 0)
            return;

        var firstLabel = PivotText(sheet.GetValue(selectedRow, pivotTable.TargetRange.Start.Col));
        if (IsGrandTotal(firstLabel))
            return;

        if (TryReadSubtotalCaption(firstLabel, out var subtotalItem))
        {
            AddFieldItem(arguments, PivotHeader(headers, pivotTable.RowFields[0].SourceFieldIndex), subtotalItem);
            return;
        }

        if (pivotTable.ReportLayout == PivotReportLayout.Compact && pivotTable.RowFields.Count > 1)
            return;

        for (var index = 0; index < pivotTable.RowFields.Count; index++)
        {
            var header = PivotHeader(headers, pivotTable.RowFields[index].SourceFieldIndex);
            var item = ReadRepeatedRowItem(sheet, pivotTable, selectedRow, firstDataRow, index);
            AddFieldItem(arguments, header, item);
        }
    }

    private static void AddColumnFilters(
        List<string> arguments,
        Sheet sheet,
        PivotTableModel pivotTable,
        IReadOnlyList<string> headers,
        uint selectedColumn,
        uint firstValueColumn)
    {
        var levelCount = pivotTable.ColumnFields.Count;
        if (levelCount == 0)
            return;

        // Header rows follow Excel's layout (PivotHeaderLayout): grand-total captions on the first
        // item row, each item written once at the first column of its group, a subtotal caption on
        // the row of the level it totals, and value names on the Values row.
        var itemTop = PivotHeaderLayout.BodyStartRow(pivotTable) + (uint)PivotHeaderLayout.FirstColumnItemRowOffset(pivotTable);
        if (IsGrandTotal(pivotTable, PivotText(sheet.GetValue(itemTop, selectedColumn))))
            return;

        var leafRow = PivotHeaderLayout.HasValuesColumnLevel(pivotTable)
            ? itemTop + (uint)levelCount
            : itemTop + (uint)levelCount - 1;
        var depth = levelCount;
        string? subtotalItem = null;
        if (string.IsNullOrEmpty(PivotText(sheet.GetValue(leafRow, selectedColumn))))
        {
            depth = 0;
            for (var level = levelCount - 1; level >= 0; level--)
            {
                var caption = PivotText(sheet.GetValue(itemTop + (uint)level, selectedColumn));
                if (caption.Length == 0)
                    continue;
                subtotalItem = TryReadSubtotalCaption(caption, out var item) ? item : TrimAnyDataFieldSuffix(caption, pivotTable);
                depth = level + 1;
                break;
            }
        }

        for (var level = 0; level < depth; level++)
        {
            string item;
            if (subtotalItem is not null && level == depth - 1)
            {
                item = subtotalItem;
            }
            else
            {
                item = "";
                for (var col = selectedColumn; col >= firstValueColumn; col--)
                {
                    item = PivotText(sheet.GetValue(itemTop + (uint)level, col));
                    if (item.Length > 0 || col == 0)
                        break;
                }
            }

            var header = PivotHeader(headers, pivotTable.ColumnFields[level].SourceFieldIndex);
            AddFieldItem(arguments, header, item);
        }
    }

    private static string TrimAnyDataFieldSuffix(string caption, PivotTableModel pivotTable)
    {
        foreach (var dataField in pivotTable.DataFields)
        {
            if (caption.EndsWith(" " + dataField.Name, StringComparison.OrdinalIgnoreCase))
                return caption[..^(dataField.Name.Length + 1)];
        }

        return caption;
    }

    private static void AddPageFilters(
        List<string> arguments,
        PivotTableModel pivotTable,
        IReadOnlyList<string> headers)
    {
        foreach (var pageField in pivotTable.PageFields)
        {
            var item = pageField.SelectedItem;
            if (string.IsNullOrWhiteSpace(item) && pageField.SelectedItems is { Count: 1 })
                item = pageField.SelectedItems[0];

            AddFieldItem(arguments, PivotHeader(headers, pageField.SourceFieldIndex), item);
        }
    }

    private static void AddFieldItem(List<string> arguments, string field, string? item)
    {
        if (string.IsNullOrWhiteSpace(field) || string.IsNullOrWhiteSpace(item))
            return;

        arguments.Add(QuoteFormulaText(field));
        arguments.Add(QuoteFormulaText(item));
    }

    private static string? ReadRepeatedRowItem(
        Sheet sheet,
        PivotTableModel pivotTable,
        uint selectedRow,
        uint firstDataRow,
        int rowFieldIndex)
    {
        var col = pivotTable.TargetRange.Start.Col + (uint)rowFieldIndex;
        for (var row = selectedRow; row >= firstDataRow; row--)
        {
            var item = PivotText(sheet.GetValue(row, col));
            if (!string.IsNullOrWhiteSpace(item))
                return item;
            if (row == firstDataRow)
                break;
        }

        return null;
    }

    private static IReadOnlyList<string> ReadPivotSourceHeaders(Workbook workbook, PivotTableModel pivotTable)
    {
        var headers = new List<string>();
        var sourceSheet = workbook.GetSheet(pivotTable.SourceRange.Start.Sheet);
        if (sourceSheet is not null)
        {
            for (var col = pivotTable.SourceRange.Start.Col; col <= pivotTable.SourceRange.End.Col; col++)
                headers.Add(PivotText(sourceSheet.GetValue(pivotTable.SourceRange.Start.Row, col)));
        }

        // Fall back to the pivot cache field names when the source range did not resolve
        // (cache-based pivot loaded from xlsx) so GETPIVOTDATA field names stay correct (Issue 123).
        return PivotSourceHeaderResolver.Resolve(workbook, pivotTable, headers);
    }

    private static GridRange GetPivotMaterializedRange(Sheet sheet, PivotTableModel pivotTable)
    {
        uint? maxRow = null;
        uint? maxCol = null;
        for (var row = pivotTable.TargetRange.Start.Row; row <= pivotTable.TargetRange.End.Row; row++)
        for (var col = pivotTable.TargetRange.Start.Col; col <= pivotTable.TargetRange.End.Col; col++)
        {
            if (sheet.GetCell(row, col) is null)
                continue;
            maxRow = maxRow is null ? row : Math.Max(maxRow.Value, row);
            maxCol = maxCol is null ? col : Math.Max(maxCol.Value, col);
        }

        return maxRow is null || maxCol is null
            ? new GridRange(pivotTable.TargetRange.Start, pivotTable.TargetRange.Start)
            : new GridRange(pivotTable.TargetRange.Start, new CellAddress(sheet.Id, maxRow.Value, maxCol.Value));
    }

    private static string FormatPivotReference(Sheet formulaSheet, Sheet pivotSheet, CellAddress pivotReference)
    {
        var reference = SpreadsheetDisplayFormatter.FormatCellReference(pivotReference, useR1C1ReferenceStyle: false);
        return formulaSheet.Id == pivotSheet.Id
            ? reference
            : $"{SheetNameFormatter.QuoteIfNeeded(pivotSheet.Name)}!{reference}";
    }

    private static string QuoteFormulaText(string value) =>
        "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string PivotHeader(IReadOnlyList<string> headers, int index) =>
        index >= 0 && index < headers.Count ? headers[index] : "";

    private static int PivotRowFieldOutputColumnCount(PivotTableModel pivotTable) =>
        PivotHeaderLayout.LabelColumnCount(pivotTable);

    private static string PivotText(ScalarValue? value) => value switch
    {
        null or BlankValue => "",
        TextValue text => text.Value,
        NumberValue number => number.Value.ToString(CultureInfo.InvariantCulture),
        DateTimeValue date => date.Value.ToString(CultureInfo.InvariantCulture),
        BoolValue boolean => boolean.Value ? "TRUE" : "FALSE",
        ErrorValue error => error.Code,
        _ => value.ToString() ?? ""
    };

    private static bool IsGrandTotal(string value) =>
        value.StartsWith("Grand Total", StringComparison.OrdinalIgnoreCase);

    private static bool IsGrandTotal(PivotTableModel pivotTable, string value) =>
        IsGrandTotal(value) ||
        (pivotTable.DataFields.Count > 1 &&
         pivotTable.DataFields.Any(field => string.Equals(value, "Total " + field.Name, StringComparison.OrdinalIgnoreCase)));

    private static bool TryReadSubtotalCaption(string value, out string item)
    {
        item = "";
        if (!value.EndsWith(" Total", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("Grand Total", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        item = value[..^" Total".Length];
        return item.Length > 0;
    }
}
