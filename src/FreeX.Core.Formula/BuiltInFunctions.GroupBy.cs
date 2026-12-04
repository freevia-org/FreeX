using System.Text;
using FreeX.Core.Model;

namespace FreeX.Core.Formula;

/// <summary>
/// GROUPBY / PIVOTBY. Behavior measured against Excel 16.0.20625 through COM (en-US):
/// headers are auto-detected when the first row of <c>values</c> is text and are then used but not shown
/// (field_headers 3 shows them, 0 treats the first row as data, 2 generates default names), the grand total row is
/// labelled "Total" (or "Grand Total" once subtotals are requested), groups are case-insensitive and sort with the
/// SORT collation, subtotals follow their group (or precede it for a negative total_depth) and a sort on a value column
/// orders every level by that level's aggregate. A function argument is a one-parameter LAMBDA (an eta-reduced SUM,
/// AVERAGE, ... is wrapped by the evaluator); a two-parameter LAMBDA (PERCENTOF) also receives the reference total.
/// </summary>
public static partial class BuiltInFunctions
{
    private enum HeaderMode { Auto, None, HiddenHeaders, Generated, ShownHeaders }

    private sealed class GroupNode
    {
        public GroupNode(ScalarValue key, int level) { Key = key; Level = level; }
        public ScalarValue Key { get; }
        public int Level { get; }
        public List<int> Rows { get; } = [];
        public List<GroupNode> Children { get; } = [];
        public Dictionary<string, GroupNode> ChildIndex { get; } = new(StringComparer.Ordinal);
        public Dictionary<int, ScalarValue> Aggregates { get; } = [];
    }

    private static RangeValue AsGroupArray(ScalarValue value) =>
        value as RangeValue ?? new RangeValue(new ScalarValue[1, 1] { { value } });

    private static bool TryReadSmallInteger(ScalarValue value, int defaultValue, out int result)
    {
        result = defaultValue;
        if (value is RangeValue range)
        {
            if (range.RowCount != 1 || range.ColCount != 1) return false;
            value = range.Cells[0, 0];
        }

        if (value is BlankValue) return true;
        if (value is ErrorValue or TextValue) return false;
        double number = ToNumber(value);
        if (!double.IsFinite(number) || Math.Abs(number) > 1_000_000) return false;
        result = (int)Math.Truncate(number);
        return true;
    }

    private static bool IsTextOnlyRow(RangeValue values, int row)
    {
        if (row >= values.RowCount) return false;
        for (int c = 0; c < values.ColCount; c++)
            if (values.Cells[row, c] is not TextValue { Value.Length: > 0 })
                return false;
        return true;
    }

    private static bool TryResolveHeaderMode(ScalarValue value, RangeValue values, out HeaderMode mode, out bool hasHeaderRow)
    {
        mode = HeaderMode.Auto;
        hasHeaderRow = false;
        if (!TryReadSmallInteger(value, 0, out int raw)) return false;
        if (value is BlankValue || (value is RangeValue { RowCount: 1, ColCount: 1 } single && single.Cells[0, 0] is BlankValue))
        {
            bool detected = values.RowCount > 1 && IsTextOnlyRow(values, 0) && !IsTextOnlyRow(values, 1);
            mode = detected ? HeaderMode.HiddenHeaders : HeaderMode.None;
            hasHeaderRow = detected;
            return true;
        }

        switch (raw)
        {
            case 0: mode = HeaderMode.None; break;
            case 1: mode = HeaderMode.HiddenHeaders; hasHeaderRow = true; break;
            case 2: mode = HeaderMode.Generated; break;
            case 3: mode = HeaderMode.ShownHeaders; hasHeaderRow = true; break;
            default: return false;
        }

        return true;
    }

    private static string GroupKeyText(ScalarValue value)
    {
        var sb = new StringBuilder();
        AppendUniqueKey(sb, value);
        return sb.ToString();
    }

    private static string RowKeyText(RangeValue fields, int row)
    {
        var sb = new StringBuilder();
        for (int c = 0; c < fields.ColCount; c++)
        {
            AppendUniqueKey(sb, fields.Cells[row, c]);
            sb.Append('\u0001');
        }

        return sb.ToString();
    }

    private static bool TryReadFilterVector(ScalarValue filter, int rowCount, out bool[]? keep)
    {
        keep = null;
        if (filter is BlankValue) return true;
        var array = AsGroupArray(filter);
        if (array.ColCount != 1 && array.RowCount != 1) return false;
        int length = array.RowCount * array.ColCount;
        if (length != rowCount) return false;
        keep = new bool[length];
        int i = 0;
        foreach (var cell in array.Flatten())
        {
            switch (cell)
            {
                case BoolValue b: keep[i] = b.Value; break;
                case NumberValue n: keep[i] = n.Value != 0; break;
                default: return false;
            }

            i++;
        }

        return true;
    }

    private static ScalarValue CallGroupFunction(LambdaValue lambda, IEvalContext ctx, List<ScalarValue> subset, List<ScalarValue> reference)
    {
        var subsetArray = ColumnArray(subset);
        ScalarValue result = lambda.Parameters.Count == 2
            ? ctx.InvokeLambda(lambda, [subsetArray, ColumnArray(reference)])
            : lambda.Parameters.Count == 1
                ? ctx.InvokeLambda(lambda, [subsetArray])
                : ErrorValue.Value;
        if (result is RangeValue { RowCount: 1, ColCount: 1 } single) return single.Cells[0, 0];
        if (result is RangeValue) return ErrorValue.Calc;
        return result is BlankValue ? new NumberValue(0) : result;
    }

    private static RangeValue ColumnArray(List<ScalarValue> items)
    {
        var cells = new ScalarValue[Math.Max(items.Count, 1), 1];
        if (items.Count == 0) cells[0, 0] = BlankValue.Instance;
        for (int i = 0; i < items.Count; i++) cells[i, 0] = items[i];
        return new RangeValue(cells);
    }

    private static List<ScalarValue> ColumnValues(RangeValue values, IEnumerable<int> rows, int column)
    {
        var list = new List<ScalarValue>();
        foreach (int row in rows) list.Add(values.Cells[row, column]);
        return list;
    }

    private static ScalarValue GroupBy(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue rowError) return rowError;
        if (args[1] is ErrorValue valueError) return valueError;
        if (args[2] is ErrorValue functionError) return functionError;
        if (args[2] is not LambdaValue lambda) return ErrorValue.Value;

        var rowFields = AsGroupArray(args[0]);
        var values = AsGroupArray(args[1]);
        if (rowFields.RowCount != values.RowCount) return ErrorValue.Value;
        int keyCount = rowFields.ColCount;
        int valueCount = values.ColCount;

        if (!TryResolveHeaderMode(args.Count > 3 ? args[3] : BlankValue.Instance, values, out var headerMode, out bool hasHeaderRow))
            return ErrorValue.Value;
        if (!TryReadSmallInteger(args.Count > 4 ? args[4] : BlankValue.Instance, 1, out int totalDepth)) return ErrorValue.Value;
        if (Math.Abs(totalDepth) > keyCount) return ErrorValue.Value;
        if (!TryReadSmallInteger(args.Count > 5 ? args[5] : BlankValue.Instance, 0, out int sortColumn)) return ErrorValue.Value;
        if (sortColumn != 0 && (Math.Abs(sortColumn) > keyCount + valueCount)) return ErrorValue.Value;
        if (args.Count > 5 && args[5] is not BlankValue && sortColumn == 0) return ErrorValue.Value;
        if (!TryReadFilterVector(args.Count > 6 ? args[6] : BlankValue.Instance, rowFields.RowCount, out var keep)) return ErrorValue.Value;
        if (!TryReadSmallInteger(args.Count > 7 ? args[7] : BlankValue.Instance, 0, out int relationship) || relationship is not (0 or 1)) return ErrorValue.Value;

        int firstDataRow = hasHeaderRow ? 1 : 0;
        var dataRows = new List<int>();
        for (int r = firstDataRow; r < rowFields.RowCount; r++)
            if (keep is null || keep[r])
                dataRows.Add(r);
        if (dataRows.Count == 0) return ErrorValue.Calc;

        // Hierarchy of groups, one level per row-field column.
        var root = new GroupNode(BlankValue.Instance, 0);
        foreach (int row in dataRows)
        {
            root.Rows.Add(row);
            var node = root;
            for (int level = 1; level <= keyCount; level++)
            {
                var key = rowFields.Cells[row, level - 1];
                string text = GroupKeyText(key);
                if (!node.ChildIndex.TryGetValue(text, out var child))
                {
                    child = new GroupNode(key, level);
                    node.ChildIndex[text] = child;
                    node.Children.Add(child);
                }

                child.Rows.Add(row);
                node = child;
            }
        }

        var allReference = new Dictionary<int, List<ScalarValue>>();
        for (int c = 0; c < valueCount; c++) allReference[c] = ColumnValues(values, dataRows, c);

        ScalarValue Aggregate(GroupNode node, int column)
        {
            if (!node.Aggregates.TryGetValue(column, out var cached))
            {
                cached = CallGroupFunction(lambda, ctx, ColumnValues(values, node.Rows, column), allReference[column]);
                node.Aggregates[column] = cached;
            }

            return cached;
        }

        int Compare(GroupNode a, GroupNode b, int level)
        {
            int column = Math.Abs(sortColumn);
            int direction = sortColumn < 0 ? -1 : 1;
            if (sortColumn != 0 && column > keyCount)
            {
                int cmp = CompareSortKey(Aggregate(a, column - keyCount - 1), Aggregate(b, column - keyCount - 1), direction);
                if (cmp != 0) return cmp;
            }
            else if (sortColumn != 0 && column == level)
            {
                return CompareSortKey(a.Key, b.Key, direction);
            }

            return CompareSortKey(a.Key, b.Key, 1);
        }

        var output = new List<ScalarValue[]>();
        int outputWidth = keyCount + valueCount;

        ScalarValue[] SubtotalRow(GroupNode node, string label)
        {
            var row = new ScalarValue[outputWidth];
            for (int c = 0; c < keyCount; c++) row[c] = new TextValue("");
            row[0] = new TextValue(label);
            for (int v = 0; v < valueCount; v++) row[keyCount + v] = Aggregate(node, v);
            return row;
        }

        void Emit(GroupNode parent, List<ScalarValue> path)
        {
            var children = parent.Children.ToList();
            children = children.Select((child, index) => (child, index))
                .OrderBy(pair => pair, Comparer<(GroupNode child, int index)>.Create((x, y) =>
                {
                    int cmp = Compare(x.child, y.child, x.child.Level);
                    return cmp != 0 ? cmp : x.index.CompareTo(y.index);
                }))
                .Select(pair => pair.child)
                .ToList();
            foreach (var child in children)
            {
                path.Add(child.Key);
                bool hasSubtotal = child.Level < keyCount && Math.Abs(totalDepth) >= child.Level + 1;
                if (child.Level == keyCount)
                {
                    var row = new ScalarValue[outputWidth];
                    for (int c = 0; c < keyCount; c++) row[c] = path[c];
                    for (int v = 0; v < valueCount; v++) row[keyCount + v] = Aggregate(child, v);
                    output.Add(row);
                }
                else
                {
                    if (hasSubtotal && totalDepth < 0) output.Add(SubtotalRowFor(child, path));
                    Emit(child, path);
                    if (hasSubtotal && totalDepth > 0) output.Add(SubtotalRowFor(child, path));
                }

                path.RemoveAt(path.Count - 1);
            }
        }

        ScalarValue[] SubtotalRowFor(GroupNode node, List<ScalarValue> path)
        {
            var row = new ScalarValue[outputWidth];
            for (int c = 0; c < keyCount; c++) row[c] = c < path.Count ? path[c] : new TextValue("");
            for (int v = 0; v < valueCount; v++) row[keyCount + v] = Aggregate(node, v);
            return row;
        }

        Emit(root, []);

        if (totalDepth != 0)
        {
            var total = SubtotalRow(root, Math.Abs(totalDepth) >= 2 ? "Grand Total" : "Total");
            if (totalDepth > 0) output.Add(total); else output.Insert(0, total);
        }

        var headerRow = BuildGroupHeaderRow(headerMode, rowFields, values, keyCount, valueCount);
        int headerRows = headerRow is null ? 0 : 1;
        var cells = new ScalarValue[output.Count + headerRows, outputWidth];
        if (headerRow is not null)
            for (int c = 0; c < outputWidth; c++) cells[0, c] = headerRow[c];
        for (int r = 0; r < output.Count; r++)
            for (int c = 0; c < outputWidth; c++)
                cells[r + headerRows, c] = output[r][c];
        return new RangeValue(cells);
    }

    private static ScalarValue[]? BuildGroupHeaderRow(HeaderMode mode, RangeValue rowFields, RangeValue values, int keyCount, int valueCount)
    {
        if (mode is HeaderMode.None or HeaderMode.HiddenHeaders or HeaderMode.Auto) return null;
        var row = new ScalarValue[keyCount + valueCount];
        for (int c = 0; c < keyCount; c++)
            row[c] = mode == HeaderMode.Generated ? new TextValue($"Row Field {c + 1}") : HeaderText(rowFields.Cells[0, c]);
        for (int v = 0; v < valueCount; v++)
            row[keyCount + v] = mode == HeaderMode.Generated ? new TextValue($"Value {v + 1}") : HeaderText(values.Cells[0, v]);
        return row;
    }

    // A shown header keeps the original cell value (a numeric first row stays numeric).
    private static ScalarValue HeaderText(ScalarValue value) => value is BlankValue ? new TextValue("") : value;

    private static ScalarValue PivotBy(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        if (args[2] is ErrorValue e2) return e2;
        if (args[3] is ErrorValue e3) return e3;
        if (args[3] is not LambdaValue lambda) return ErrorValue.Value;

        var rowFields = AsGroupArray(args[0]);
        var colFields = AsGroupArray(args[1]);
        var values = AsGroupArray(args[2]);
        if (rowFields.RowCount != values.RowCount || colFields.RowCount != values.RowCount) return ErrorValue.Value;
        // Supported shape: any number of row fields, one column field, one value column.
        if (colFields.ColCount != 1 || values.ColCount != 1) return ErrorValue.Value;
        int keyCount = rowFields.ColCount;

        if (!TryResolveHeaderMode(args.Count > 4 ? args[4] : BlankValue.Instance, values, out var headerMode, out bool hasHeaderRow))
            return ErrorValue.Value;
        if (!TryReadSmallInteger(args.Count > 5 ? args[5] : BlankValue.Instance, 1, out int rowTotalDepth) || Math.Abs(rowTotalDepth) > 1) return ErrorValue.Value;
        if (!TryReadSmallInteger(args.Count > 6 ? args[6] : BlankValue.Instance, 0, out int rowSort)) return ErrorValue.Value;
        if (Math.Abs(rowSort) > keyCount + 1) return ErrorValue.Value;
        if (args.Count > 6 && args[6] is not BlankValue && rowSort == 0) return ErrorValue.Value;
        if (!TryReadSmallInteger(args.Count > 7 ? args[7] : BlankValue.Instance, 1, out int colTotalDepth) || Math.Abs(colTotalDepth) > 1) return ErrorValue.Value;
        if (!TryReadSmallInteger(args.Count > 8 ? args[8] : BlankValue.Instance, 0, out int colSort)) return ErrorValue.Value;
        if (Math.Abs(colSort) > 2) return ErrorValue.Value;
        if (args.Count > 8 && args[8] is not BlankValue && colSort == 0) return ErrorValue.Value;
        if (!TryReadFilterVector(args.Count > 9 ? args[9] : BlankValue.Instance, rowFields.RowCount, out var keep)) return ErrorValue.Value;
        if (!TryReadSmallInteger(args.Count > 10 ? args[10] : BlankValue.Instance, 0, out int relativeTo) || relativeTo is < 0 or > 4) return ErrorValue.Value;

        int firstDataRow = hasHeaderRow ? 1 : 0;
        var dataRows = new List<int>();
        for (int r = firstDataRow; r < rowFields.RowCount; r++)
            if (keep is null || keep[r])
                dataRows.Add(r);
        if (dataRows.Count == 0) return ErrorValue.Calc;

        // Group rows by row key, columns by column key.
        var rowGroups = new List<(ScalarValue[] Keys, string Text, List<int> Rows)>();
        var rowIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        var colGroups = new List<(ScalarValue Key, string Text, List<int> Rows)>();
        var colIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (int row in dataRows)
        {
            string rowText = RowKeyText(rowFields, row);
            if (!rowIndex.TryGetValue(rowText, out int ri))
            {
                var keys = new ScalarValue[keyCount];
                for (int c = 0; c < keyCount; c++) keys[c] = rowFields.Cells[row, c];
                ri = rowGroups.Count;
                rowIndex[rowText] = ri;
                rowGroups.Add((keys, rowText, []));
            }

            rowGroups[ri].Rows.Add(row);

            string colText = GroupKeyText(colFields.Cells[row, 0]);
            if (!colIndex.TryGetValue(colText, out int ci))
            {
                ci = colGroups.Count;
                colIndex[colText] = ci;
                colGroups.Add((colFields.Cells[row, 0], colText, []));
            }

            colGroups[ci].Rows.Add(row);
        }

        var reference = ColumnValues(values, dataRows, 0);
        ScalarValue Agg(IEnumerable<int> rows, IEnumerable<int>? totalRows)
        {
            var subset = ColumnValues(values, rows, 0);
            var total = totalRows is null ? reference : ColumnValues(values, totalRows, 0);
            return CallGroupFunction(lambda, ctx, subset, total);
        }

        // relative_to for a two-parameter (PERCENTOF) function: 0 column totals, 1 row totals, 2 grand total.
        IEnumerable<int>? TotalRows(IEnumerable<int> rowGroupRows, IEnumerable<int> colGroupRows) => relativeTo switch
        {
            0 => colGroupRows,
            1 => rowGroupRows,
            _ => null
        };

        var cellRows = new Dictionary<(int, int), List<int>>();
        for (int r = 0; r < rowGroups.Count; r++)
            for (int c = 0; c < colGroups.Count; c++)
            {
                var set = rowGroups[r].Rows.Intersect(colGroups[c].Rows).ToList();
                if (set.Count > 0) cellRows[(r, c)] = set;
            }

        // Sort rows (by key columns, or by the row's total) and columns (by key, or by the column's total).
        var rowOrder = Enumerable.Range(0, rowGroups.Count).ToList();
        var rowTotals = rowGroups.Select(g => Agg(g.Rows, TotalRows(g.Rows, dataRows))).ToList();
        int rowSortColumn = Math.Abs(rowSort);
        int rowDirection = rowSort < 0 ? -1 : 1;
        rowOrder = rowOrder.OrderBy(i => i, Comparer<int>.Create((x, y) =>
        {
            int cmp = 0;
            if (rowSortColumn > keyCount) cmp = CompareSortKey(rowTotals[x], rowTotals[y], rowDirection);
            if (cmp == 0)
                for (int c = 0; c < keyCount && cmp == 0; c++)
                    cmp = CompareSortKey(rowGroups[x].Keys[c], rowGroups[y].Keys[c], rowSortColumn == c + 1 ? rowDirection : 1);
            return cmp != 0 ? cmp : x.CompareTo(y);
        })).ToList();

        var colOrder = Enumerable.Range(0, colGroups.Count).ToList();
        var colTotals = colGroups.Select(g => Agg(g.Rows, TotalRows(dataRows, g.Rows))).ToList();
        int colSortColumn = Math.Abs(colSort);
        int colDirection = colSort < 0 ? -1 : 1;
        colOrder = colOrder.OrderBy(i => i, Comparer<int>.Create((x, y) =>
        {
            int cmp = colSortColumn == 2 ? CompareSortKey(colTotals[x], colTotals[y], colDirection)
                : CompareSortKey(colGroups[x].Key, colGroups[y].Key, colSortColumn == 1 ? colDirection : 1);
            return cmp != 0 ? cmp : x.CompareTo(y);
        })).ToList();

        bool showHeaders = headerMode is HeaderMode.ShownHeaders or HeaderMode.Generated;
        bool totalColumn = colTotalDepth != 0;
        bool totalRow = rowTotalDepth != 0;
        int dataColumns = colOrder.Count + (totalColumn ? 1 : 0);
        int width = keyCount + dataColumns;
        var rows = new List<ScalarValue[]>();
        var blank = new TextValue("");

        ScalarValue[] NewRow() { var row = new ScalarValue[width]; Array.Fill(row, blank); return row; }
        bool totalFirstColumn = colTotalDepth < 0;
        int firstKeyColumn = keyCount + (totalFirstColumn ? 1 : 0);
        int TotalColumnIndex() => totalFirstColumn ? keyCount : width - 1;

        if (showHeaders)
        {
            var header = NewRow();
            header[firstKeyColumn] = headerMode == HeaderMode.Generated ? new TextValue("Column Field 1") : new TextValue(ToText(colFields.Cells[0, 0]));
            rows.Add(header);
        }

        var keyRow = NewRow();
        for (int i = 0; i < colOrder.Count; i++) keyRow[firstKeyColumn + i] = colGroups[colOrder[i]].Key;
        if (totalColumn) keyRow[TotalColumnIndex()] = new TextValue("Total");
        rows.Add(keyRow);

        if (showHeaders)
        {
            var labels = NewRow();
            for (int c = 0; c < keyCount; c++)
                labels[c] = headerMode == HeaderMode.Generated ? new TextValue($"Row Field {c + 1}") : HeaderText(rowFields.Cells[0, c]);
            var valueName = headerMode == HeaderMode.Generated ? new TextValue("Value 1") : HeaderText(values.Cells[0, 0]);
            for (int i = keyCount; i < width; i++) labels[i] = valueName;
            rows.Add(labels);
        }

        ScalarValue[] TotalsRow()
        {
            var row = NewRow();
            row[0] = new TextValue("Total");
            for (int i = 0; i < colOrder.Count; i++)
            {
                var group = colGroups[colOrder[i]];
                row[firstKeyColumn + i] = Agg(group.Rows, TotalRows(dataRows, group.Rows));
            }

            if (totalColumn) row[TotalColumnIndex()] = Agg(dataRows, null);
            return row;
        }

        if (totalRow && rowTotalDepth < 0) rows.Add(TotalsRow());
        foreach (int r in rowOrder)
        {
            var row = NewRow();
            for (int c = 0; c < keyCount; c++) row[c] = rowGroups[r].Keys[c];
            for (int i = 0; i < colOrder.Count; i++)
                if (cellRows.TryGetValue((r, colOrder[i]), out var set))
                    row[firstKeyColumn + i] = Agg(set, TotalRows(rowGroups[r].Rows, colGroups[colOrder[i]].Rows));
            if (totalColumn) row[TotalColumnIndex()] = Agg(rowGroups[r].Rows, TotalRows(rowGroups[r].Rows, dataRows));
            rows.Add(row);
        }

        if (totalRow && rowTotalDepth > 0) rows.Add(TotalsRow());

        var cells = new ScalarValue[rows.Count, width];
        for (int r = 0; r < rows.Count; r++)
            for (int c = 0; c < width; c++)
                cells[r, c] = rows[r][c];
        return new RangeValue(cells);
    }
}
