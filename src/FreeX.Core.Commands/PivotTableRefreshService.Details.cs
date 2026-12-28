using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public static partial class PivotTableRefreshService
{
    public sealed record PivotDetailRows(IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<ScalarValue>> Rows);
    private sealed record DetailRowSelection(IReadOnlyList<string> Keys, bool IsRowGrandTotal, bool IsSubtotal);

    public static PivotDetailRows ExtractDetailRows(
        Workbook workbook,
        Sheet targetSheet,
        PivotTableModel pivotTable,
        CellAddress pivotCell)
    {
        var sourceSheet = workbook.GetSheet(pivotTable.SourceRange.Start.Sheet);
        if (sourceSheet is null || !pivotTable.TargetRange.Contains(pivotCell))
            return new PivotDetailRows([], []);

        // Renamed items show their new name in the report; read them back as the item they are.
        var previousItemKey = s_detailItemKey;
        s_detailItemKey = HasItemCaptions(pivotTable)
            ? text => ItemKeyForDisplayedText(workbook, pivotTable, text)
            : null;
        try
        {
            return ExtractDetailRowsCore(workbook, sourceSheet, targetSheet, pivotTable, pivotCell);
        }
        finally
        {
            s_detailItemKey = previousItemKey;
        }
    }

    [ThreadStatic]
    private static Func<string, string>? s_detailItemKey;

    private static string CellKeyText(ScalarValue value)
    {
        var text = KeyText(value);
        if (s_detailItemKey is not { } itemKey)
            return text;

        var key = itemKey(text);
        if (!ReferenceEquals(key, text) || !text.EndsWith(" Total", StringComparison.Ordinal))
            return key;

        // A renamed item's subtotal row reads "<new name> Total".
        var item = text[..^" Total".Length];
        var itemKeyText = itemKey(item);
        return ReferenceEquals(itemKeyText, item) ? text : itemKeyText + " Total";
    }

    private static PivotDetailRows ExtractDetailRowsCore(
        Workbook workbook,
        Sheet sourceSheet,
        Sheet targetSheet,
        PivotTableModel pivotTable,
        CellAddress pivotCell)
    {

        var headers = ReadHeaders(sourceSheet, pivotTable.SourceRange);
        var sourceFieldCount = headers.Count;
        // Grouping fields past the source columns (see PivotGroupFieldExpander) must resolve while matching
        // the clicked cell, but Excel's Show Details sheet lists only the source columns.
        var groupFieldExpander = PivotGroupFieldExpander.Create(CommandGuards.FindPivotCache(workbook, pivotTable), headers);
        var sourceRows = ReadSourceRows(sourceSheet, pivotTable.SourceRange, sourceFieldCount)
            .Select(row => groupFieldExpander is null ? row : groupFieldExpander.Extend(row))
            .ToList();
        var outputRow = pivotCell.Row;
        var columnFields = pivotTable.ColumnFields.ToList();
        var firstDataRow = GetPivotBodyStart(pivotTable).Row + (uint)PivotHeaderLayout.HeaderRowCount(pivotTable);
        if (outputRow < firstDataRow)
            return new PivotDetailRows(headers, []);

        var rowFields = pivotTable.RowFields.ToList();
        var firstValueColumn = pivotTable.TargetRange.Start.Col + (uint)RowFieldOutputColumnCount(pivotTable);
        if (pivotCell.Col < firstValueColumn)
            return new PivotDetailRows(headers, []);

        var rowSelection = ReadDetailRowSelection(targetSheet, pivotTable, outputRow, firstDataRow, rowFields, sourceRows);
        if (rowSelection is null)
            return new PivotDetailRows(headers, []);

        var columnKeys = ReadDetailColumnKeys(targetSheet, pivotTable, pivotCell, columnFields);
        if (columnKeys is null)
            return new PivotDetailRows(headers, []);

        var rows = sourceRows
            .Where(row => MatchesFieldSelections(row, pivotTable.PageFields))
            .Where(row => MatchesFieldSelections(row, rowFields))
            .Where(row => MatchesFieldSelections(row, columnFields))
            .Where(row => RowDetailMatches(row, rowFields, rowSelection.Keys, rowSelection.IsRowGrandTotal, rowSelection.IsSubtotal))
            .Where(row => ColumnDetailMatches(row, columnFields, columnKeys))
            .Select(row => groupFieldExpander is null ? row : row.Take(sourceFieldCount).ToArray())
            .ToList();
        return new PivotDetailRows(headers, rows);
    }

    private static DetailRowSelection? ReadDetailRowSelection(
        Sheet sheet,
        PivotTableModel pivotTable,
        uint outputRow,
        uint firstDataRow,
        IReadOnlyList<PivotFieldModel> rowFields,
        IReadOnlyList<IReadOnlyList<ScalarValue>> sourceRows)
    {
        if (rowFields.Count == 0)
            return new DetailRowSelection([], IsRowGrandTotal: false, IsSubtotal: false);

        if (pivotTable.ReportLayout == PivotReportLayout.Compact && rowFields.Count > 1)
            return ReadCompactDetailRowSelection(sheet, pivotTable, outputRow, firstDataRow, rowFields, sourceRows);

        // Outline form: every non-leaf level has its own header row (label in that field's column,
        // carrying the group's subtotal values); the leaf label sits on the data row in the last column.
        if (pivotTable.ReportLayout == PivotReportLayout.Outline && rowFields.Count > 1)
        {
            var outlineLevel = -1;
            for (var index = rowFields.Count - 1; index >= 0; index--)
            {
                if (sheet.GetCell(outputRow, pivotTable.TargetRange.Start.Col + (uint)index)?.Value is { } cellValue and not BlankValue)
                {
                    outlineLevel = index;
                    if (IsPivotGrandTotalCaption(pivotTable, CellKeyText(cellValue)))
                        return new DetailRowSelection([], IsRowGrandTotal: true, IsSubtotal: false);
                    break;
                }
            }

            if (outlineLevel >= 0)
            {
                var outlineKeys = new List<string>();
                for (var index = 0; index <= outlineLevel; index++)
                {
                    var key = ReadOutlineKeyAbove(sheet, pivotTable.TargetRange.Start.Col + (uint)index, outputRow, firstDataRow);
                    if (key is null)
                        return null;
                    outlineKeys.Add(key);
                }

                return new DetailRowSelection(outlineKeys, IsRowGrandTotal: false, IsSubtotal: outlineLevel < rowFields.Count - 1);
            }
        }

        // A real subtotal row can only exist when WriteSubtotalRow's own gate
        // (pivotTable.ShowSubtotals && rowFields.Count > 1) is satisfied, and even then a genuine
        // subtotal row leaves every row-field column strictly after the caption blank -- it never
        // writes a value into the innermost (last) row-field column, unlike a normal leaf data row,
        // whose last row-field column is always populated (label-repeat suppression never applies
        // to the innermost field; see ShouldSuppressRepeatedRowLabel). So a "<label> Total" caption
        // is only treated as a real subtotal when subtotals are structurally possible AND the row's
        // last row-field column is blank -- otherwise it's a legitimate item whose label happens to
        // end in " Total".
        var lastFieldColumn = pivotTable.TargetRange.Start.Col + (uint)(rowFields.Count - 1);
        var canBeSubtotalRow =
            pivotTable.ShowSubtotals &&
            rowFields.Count > 1 &&
            sheet.GetCell(outputRow, lastFieldColumn)?.Value is null or BlankValue;

        var keys = new List<string>();
        var isRowGrandTotal = false;
        var isSubtotal = false;
        for (var index = 0; index < rowFields.Count; index++)
        {
            var key = ReadDetailRowKey(sheet, pivotTable, outputRow, firstDataRow, index, rowFields.Count);
            if (key is null)
                return null;
            if (IsPivotGrandTotalCaption(pivotTable, key))
            {
                keys.Clear();
                isRowGrandTotal = true;
                break;
            }

            if (canBeSubtotalRow && key.EndsWith(" Total", StringComparison.OrdinalIgnoreCase))
            {
                keys.Add(key[..^" Total".Length]);
                isSubtotal = true;
                break;
            }

            keys.Add(key);
        }

        return new DetailRowSelection(keys, isRowGrandTotal, isSubtotal);
    }

    private static DetailRowSelection? ReadCompactDetailRowSelection(
        Sheet sheet,
        PivotTableModel pivotTable,
        uint outputRow,
        uint firstDataRow,
        IReadOnlyList<PivotFieldModel> rowFields,
        IReadOnlyList<IReadOnlyList<ScalarValue>> sourceRows)
    {
        var rowFieldCount = rowFields.Count;
        var labelColumn = pivotTable.TargetRange.Start.Col;
        var labelValue = sheet.GetCell(outputRow, labelColumn)?.Value;
        if (labelValue is null)
            return null;

        var label = CellKeyText(labelValue);
        if (IsPivotGrandTotalCaption(pivotTable, label))
            return new DetailRowSelection([], IsRowGrandTotal: true, IsSubtotal: false);

        // A real subtotal row can only exist when WriteSubtotalRow's own gate (ShowSubtotals with
        // more than one row field, guaranteed true here by the caller) is satisfied -- with
        // subtotals off, a "<label> Total" caption can only be a legitimate item value.
        if (pivotTable.ShowSubtotals && label.EndsWith(" Total", StringComparison.OrdinalIgnoreCase))
            return new DetailRowSelection([label[..^" Total".Length]], IsRowGrandTotal: false, IsSubtotal: true);

        var keys = new List<string> { label };
        var firstValueColumn = pivotTable.TargetRange.Start.Col + (uint)RowFieldOutputColumnCount(pivotTable);
        for (var row = outputRow - 1; row >= firstDataRow && keys.Count < rowFieldCount; row--)
        {
            var candidateValue = sheet.GetCell(row, labelColumn)?.Value;
            if (candidateValue is not null &&
                sheet.GetCell(row, firstValueColumn)?.Value is null)
            {
                keys.Insert(0, CellKeyText(candidateValue));
            }

            if (row == firstDataRow)
                break;
        }

        if (keys.Count == rowFieldCount)
            return new DetailRowSelection(keys, IsRowGrandTotal: false, IsSubtotal: false);

        // With subtotals at the top, a group's header row carries the group's own values, so the
        // value-less-header walk above cannot tell headers from detail rows. Rebuild the item path
        // from the source data instead: each ancestor is the nearest row above whose label is a real
        // value of the matching row field under the keys already chosen.
        if (ResolveCompactHierarchicalSelection(sheet, labelColumn, outputRow, firstDataRow, label, rowFields, sourceRows) is { } hierarchical)
            return hierarchical;

        // The upward walk above only ever finds separate per-level header rows -- which the compact
        // MATRIX writer never emits (PivotTableRefreshService.MatrixWriter.cs writes the entire leaf
        // row as ONE cell: string.Join(" ", rowGroup.Key.Values)). Reconstruct the individual
        // row-field values by finding which combination of actual row-field values -- joined the
        // same way the writer joined them -- reproduces this exact label text, instead of naively
        // splitting on spaces (which breaks as soon as a field's own text contains a space, and can
        // otherwise coincidentally match the wrong field boundaries; see freex-pivot F1).
        var combined = ResolveMatrixCombinedLabel(label, rowFields, sourceRows)
            ?? SplitCompactCombinedLabel(label, rowFieldCount);
        return combined is null
            ? null
            : new DetailRowSelection(combined, IsRowGrandTotal: false, IsSubtotal: false);
    }

    private static DetailRowSelection? ResolveCompactHierarchicalSelection(
        Sheet sheet,
        uint labelColumn,
        uint outputRow,
        uint firstDataRow,
        string label,
        IReadOnlyList<PivotFieldModel> rowFields,
        IReadOnlyList<IReadOnlyList<ScalarValue>> sourceRows)
    {
        var sourceKeyRows = sourceRows
            .Select(row => rowFields.Select(field => GroupKeyText(row[field.SourceFieldIndex], field)).ToList())
            .ToList();

        bool Matches(IReadOnlyList<string> sourceKeys, int firstLevel, IReadOnlyList<string> keys)
        {
            for (var index = 0; index < keys.Count; index++)
            {
                if (!string.Equals(sourceKeys[firstLevel + index], keys[index], StringComparison.CurrentCultureIgnoreCase))
                    return false;
            }

            return true;
        }

        for (var level = rowFields.Count - 1; level >= 0; level--)
        {
            var keys = new List<string> { label };
            if (!sourceKeyRows.Any(sourceKeys => Matches(sourceKeys, level, keys)))
                continue;

            var scanRow = outputRow;
            var resolved = true;
            for (var ancestor = level - 1; ancestor >= 0 && resolved; ancestor--)
            {
                var found = false;
                while (scanRow > firstDataRow)
                {
                    scanRow--;
                    if (sheet.GetCell(scanRow, labelColumn)?.Value is not { } candidateValue)
                        continue;
                    var candidate = CellKeyText(candidateValue);
                    var withCandidate = new List<string> { candidate };
                    withCandidate.AddRange(keys);
                    if (sourceKeyRows.Any(sourceKeys => Matches(sourceKeys, ancestor, withCandidate)))
                    {
                        keys = withCandidate;
                        found = true;
                        break;
                    }
                }

                resolved = found;
            }

            if (!resolved)
                continue;

            return level == rowFields.Count - 1
                ? new DetailRowSelection(keys, IsRowGrandTotal: false, IsSubtotal: false)
                : new DetailRowSelection(keys, IsRowGrandTotal: false, IsSubtotal: true);
        }

        return null;
    }

    private static IReadOnlyList<string>? ResolveMatrixCombinedLabel(
        string label,
        IReadOnlyList<PivotFieldModel> rowFields,
        IReadOnlyList<IReadOnlyList<ScalarValue>> sourceRows)
    {
        List<string>? match = null;
        foreach (var row in sourceRows)
        {
            var combo = rowFields.Select(field => GroupKeyText(row[field.SourceFieldIndex], field)).ToList();
            if (!string.Equals(string.Join(" ", combo), label, StringComparison.Ordinal))
                continue;

            if (match is null)
            {
                match = combo;
            }
            else if (!match.SequenceEqual(combo, StringComparer.Ordinal))
            {
                // Two distinct field-value combinations join to the identical compact label text
                // (e.g. Region="New York", Extra="Y" vs Region="New", Extra="York Y") -- ambiguous,
                // bail out rather than risk matching the wrong field boundaries.
                return null;
            }
        }

        return match;
    }

    private static IReadOnlyList<string>? SplitCompactCombinedLabel(string label, int rowFieldCount)
    {
        var parts = label.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == rowFieldCount ? parts : null;
    }

    private static string? ReadOutlineKeyAbove(Sheet sheet, uint column, uint outputRow, uint firstDataRow)
    {
        for (var row = outputRow; row >= firstDataRow; row--)
        {
            if (sheet.GetCell(row, column)?.Value is { } value and not BlankValue)
                return CellKeyText(value);
            if (row == firstDataRow)
                break;
        }

        return null;
    }

    private static string? ReadDetailRowKey(
        Sheet sheet,
        PivotTableModel pivotTable,
        uint outputRow,
        uint firstDataRow,
        int fieldIndex,
        int rowFieldCount)
    {
        var column = pivotTable.TargetRange.Start.Col + (uint)fieldIndex;
        var value = sheet.GetCell(outputRow, column)?.Value;
        if (value is not null)
            return CellKeyText(value);

        if (pivotTable.RepeatItemLabels || fieldIndex >= rowFieldCount - 1)
            return null;

        for (var row = outputRow - 1; row >= firstDataRow; row--)
        {
            value = sheet.GetCell(row, column)?.Value;
            if (value is not null)
                return CellKeyText(value);
            if (row == firstDataRow)
                break;
        }

        return null;
    }

    private static bool RowDetailMatches(
        IReadOnlyList<ScalarValue> row,
        IReadOnlyList<PivotFieldModel> rowFields,
        IReadOnlyList<string> rowKeys,
        bool isRowGrandTotal,
        bool isSubtotal)
    {
        if (isRowGrandTotal)
            return true;

        var sourceKeys = rowFields
            .Select(field => GroupKeyText(row[field.SourceFieldIndex], field))
            .ToList();
        return isSubtotal
            ? sourceKeys.Take(rowKeys.Count).SequenceEqual(rowKeys, StringComparer.CurrentCultureIgnoreCase)
            : sourceKeys.SequenceEqual(rowKeys, StringComparer.CurrentCultureIgnoreCase);
    }

    private static IReadOnlyList<string>? ReadDetailColumnKeys(
        Sheet sheet,
        PivotTableModel pivotTable,
        CellAddress pivotCell,
        IReadOnlyList<PivotFieldModel> columnFields)
    {
        if (columnFields.Count == 0)
            return [];

        var firstValueColumn = pivotTable.TargetRange.Start.Col + (uint)RowFieldOutputColumnCount(pivotTable);
        if (pivotCell.Col < firstValueColumn)
            return null;

        if (pivotTable.ShowRowGrandTotals)
        {
            var dataFieldWidth = Math.Max(1, pivotTable.DataFields.Count);
            var valueOffset = pivotCell.Col - firstValueColumn;
            var materialized = GetMaterializedOutputRange(sheet, pivotTable);
            var grandTotalStart = materialized.End.Col >= (uint)dataFieldWidth - 1
                ? materialized.End.Col - (uint)dataFieldWidth + 1
                : materialized.End.Col;
            if (valueOffset >= 0 && pivotCell.Col >= grandTotalStart)
                return [];
        }

        // Header rows are laid out as Excel lays them out (PivotHeaderLayout): an item caption sits
        // only at the first column of its group, so outer levels are read from the nearest caption to
        // the left. A leaf column has its own caption on the innermost row (or, with several values,
        // its value name on the Values row); subtotal and grand-total columns don't.
        var itemTop = GetPivotBodyStart(pivotTable).Row + (uint)PivotHeaderLayout.FirstColumnItemRowOffset(pivotTable);
        if (sheet.GetCell(itemTop, pivotCell.Col)?.Value is { } topValue and not BlankValue &&
            IsPivotGrandTotalCaption(pivotTable, CellKeyText(topValue)))
        {
            return [];
        }

        var leafRow = PivotHeaderLayout.HasValuesColumnLevel(pivotTable)
            ? itemTop + (uint)columnFields.Count
            : itemTop + (uint)columnFields.Count - 1;
        if (sheet.GetCell(leafRow, pivotCell.Col)?.Value is null or BlankValue)
            return null;

        var keys = new List<string>();
        for (var level = 0; level < columnFields.Count; level++)
        {
            ScalarValue? value = null;
            for (var col = pivotCell.Col; col >= firstValueColumn; col--)
            {
                if (sheet.GetCell(itemTop + (uint)level, col)?.Value is { } candidate and not BlankValue)
                {
                    value = candidate;
                    break;
                }

                if (col == 0)
                    break;
            }

            if (value is null)
                return null;
            var key = CellKeyText(value);
            if (IsPivotGrandTotalCaption(pivotTable, key))
            {
                return [];
            }

            keys.Add(RemoveDataFieldCaptionSuffix(key, pivotTable.DataFields));
        }

        return keys;
    }

    private static string RemoveDataFieldCaptionSuffix(string key, IReadOnlyList<PivotDataFieldModel> dataFields)
    {
        foreach (var dataField in dataFields)
        {
            var suffix = $" {dataField.Name}";
            if (key.EndsWith(suffix, StringComparison.CurrentCultureIgnoreCase))
                return key[..^suffix.Length];
        }

        return key;
    }

    private static bool ColumnDetailMatches(
        IReadOnlyList<ScalarValue> row,
        IReadOnlyList<PivotFieldModel> columnFields,
        IReadOnlyList<string> columnKeys)
    {
        if (columnKeys.Count == 0)
            return true;
        if (columnFields.Count != columnKeys.Count)
            return false;

        for (var index = 0; index < columnFields.Count; index++)
        {
            var field = columnFields[index];
            if (!string.Equals(
                    GroupKeyText(row[field.SourceFieldIndex], field),
                    columnKeys[index],
                    StringComparison.CurrentCultureIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }
}
