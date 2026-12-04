using System.Globalization;
using System.Text;
using FreeX.Core.Model;

namespace FreeX.Core.Formula;

/// <summary>One aggregation that GROUPBY/PIVOTBY applies: a lambda and the label shown for it.</summary>
internal sealed record GroupAggregation(LambdaValue Lambda, string Label);

/// <summary>
/// The function argument of GROUPBY/PIVOTBY once resolved: one aggregation, or a vector of them.
/// A vertical vector (VSTACK(SUM,AVERAGE)) lays its results out row-wise, a horizontal one column-wise.
/// </summary>
internal sealed record GroupAggregationSpec(IReadOnlyList<GroupAggregation> Functions, bool Vertical);

public static partial class BuiltInFunctions
{
    // GROUPBY and PIVOTBY need their function argument resolved from the formula's syntax tree (an
    // eta-reduced SUM, HSTACK(SUM,AVERAGE), a label vector ...), so FormulaEvaluator dispatches them to
    // GroupByFunction/PivotByFunction directly. These registry entries only make the names known and
    // carry the arity; they are never invoked with plain evaluated arguments.
    private static ScalarValue GroupByRegistryStub(IReadOnlyList<ScalarValue> args, IEvalContext ctx) => ErrorValue.Value;

    private const string GroupTotalLabel = "Total";

    /// <summary>
    /// GROUPBY(row_fields, values, function, [field_headers], [total_depth], [sort_order], [filter_array], [field_relationship]).
    /// <paramref name="args"/> holds the evaluated arguments by position, null for an omitted one; the function slot is ignored.
    /// </summary>
    internal static ScalarValue GroupByFunction(IReadOnlyList<ScalarValue?> args, GroupAggregationSpec spec, IEvalContext ctx)
    {
        try
        {
            var request = new GroupRequest
            {
                RowFields = args[0],
                ColFields = null,
                Values = args[1],
                Spec = spec,
                FieldHeaders = At(args, 3),
                RowTotalDepth = At(args, 4),
                RowSortOrder = At(args, 5),
                Filter = At(args, 6),
                FieldRelationship = At(args, 7),
                IsGroupBy = true,
            };
            return new GroupEngine(request, ctx).Run();
        }
        catch (FormulaEvalException ex)
        {
            return new ErrorValue(ex.ErrorCode);
        }
    }

    /// <summary>
    /// PIVOTBY(row_fields, col_fields, values, function, [field_headers], [row_total_depth], [row_sort_order],
    /// [col_total_depth], [col_sort_order], [filter_array], [relative_to]).
    /// </summary>
    internal static ScalarValue PivotByFunction(IReadOnlyList<ScalarValue?> args, GroupAggregationSpec spec, IEvalContext ctx)
    {
        try
        {
            var request = new GroupRequest
            {
                RowFields = args[0],
                ColFields = args[1],
                Values = args[2],
                Spec = spec,
                FieldHeaders = At(args, 4),
                RowTotalDepth = At(args, 5),
                RowSortOrder = At(args, 6),
                ColTotalDepth = At(args, 7),
                ColSortOrder = At(args, 8),
                Filter = At(args, 9),
                RelativeTo = At(args, 10),
                IsGroupBy = false,
            };
            return new GroupEngine(request, ctx).Run();
        }
        catch (FormulaEvalException ex)
        {
            return new ErrorValue(ex.ErrorCode);
        }
    }

    private static ScalarValue? At(IReadOnlyList<ScalarValue?> args, int index) =>
        index < args.Count ? args[index] : null;

    private sealed class GroupRequest
    {
        public ScalarValue? RowFields { get; init; }
        public ScalarValue? ColFields { get; init; }
        public ScalarValue? Values { get; init; }
        public required GroupAggregationSpec Spec { get; init; }
        public ScalarValue? FieldHeaders { get; init; }
        public ScalarValue? RowTotalDepth { get; init; }
        public ScalarValue? RowSortOrder { get; init; }
        public ScalarValue? ColTotalDepth { get; init; }
        public ScalarValue? ColSortOrder { get; init; }
        public ScalarValue? Filter { get; init; }
        public ScalarValue? FieldRelationship { get; init; }
        public ScalarValue? RelativeTo { get; init; }
        public bool IsGroupBy { get; init; }
    }

    private sealed class GroupNode
    {
        public required ScalarValue Key { get; init; }
        public required int Level { get; init; }
        public GroupNode? Parent { get; init; }
        public List<GroupNode> Children { get; } = [];
        public Dictionary<string, GroupNode> ChildIndex { get; } = new(StringComparer.Ordinal);
        public List<int> Rows { get; } = [];
        public int Id { get; set; }
    }

    private enum SlotKind { Detail, Subtotal, Total }

    private readonly record struct GroupSlot(GroupNode Node, SlotKind Kind);

    // A sort request for one axis: either per-level key directions, or one aggregated output column.
    private sealed class AxisSort
    {
        public Dictionary<int, int> KeyDirections { get; } = [];
        public List<(int Level, int Direction)> KeyPriority { get; } = [];
        public int? AggregateColumn { get; set; }
        public int AggregateDirection { get; set; } = 1;
    }

    private sealed class GroupEngine(GroupRequest request, IEvalContext ctx)
    {
        private ScalarValue[,] _rowFields = new ScalarValue[0, 0];
        private ScalarValue[,] _colFields = new ScalarValue[0, 0];
        private ScalarValue[,] _values = new ScalarValue[0, 0];
        private int _k, _p, _m, _f;
        private bool _vertical;
        private string[] _rowNames = [], _colNames = [], _valueNames = [];
        private bool _showHeaders;
        private List<int> _included = [];
        private GroupNode[][] _colPath = [];
        private GroupNode[][] _rowPath = [];
        private int _relativeTo;

        public ScalarValue Run()
        {
            var spec = request.Spec;
            _f = spec.Functions.Count;
            _vertical = spec.Vertical && _f > 1;
            if (_f == 0) return ErrorValue.Value;

            if (!TryReadFieldArray(request.RowFields, out _rowFields, out var rowError)) return rowError;
            if (!TryReadFieldArray(request.ColFields, out _colFields, out var colError)) return colError;
            if (request.Values is null) return ErrorValue.Value;
            if (!TryReadFieldArray(request.Values, out _values, out var valueError)) return valueError;

            _m = _values.GetLength(1);
            int n = _values.GetLength(0);
            if (n == 0 || _m == 0) return ErrorValue.Value;
            _k = _rowFields.GetLength(1);
            _p = _colFields.GetLength(1);
            if (_k > 0 && _rowFields.GetLength(0) != n) return ErrorValue.Value;
            if (_p > 0 && _colFields.GetLength(0) != n) return ErrorValue.Value;
            if (request.IsGroupBy && _k == 0) return ErrorValue.Value;

            // ── field_headers ──────────────────────────────────────────────────────────────────
            int? headerMode = ReadOptionalInteger(request.FieldHeaders);
            if (headerMode is < 0 or > 3) return ErrorValue.Value;
            bool hasHeaders = headerMode switch
            {
                1 or 3 => true,
                0 or 2 => false,
                _ => n >= 2 && _values[0, 0] is TextValue && _values[1, 0] is NumberValue or DateTimeValue,
            };
            _showHeaders = headerMode is 2 or 3;
            int firstDataRow = hasHeaders ? 1 : 0;
            if (n - firstDataRow <= 0) return ErrorValue.Value;
            _rowNames = FieldNames(_rowFields, _k, hasHeaders, "Row Field");
            _colNames = FieldNames(_colFields, _p, hasHeaders, "Col Field");
            _valueNames = FieldNames(_values, _m, hasHeaders, "Value");

            // ── filter_array ───────────────────────────────────────────────────────────────────
            bool[]? keep = null;
            if (request.Filter is { } filterArg)
            {
                if (filterArg is ErrorValue filterError) return filterError;
                var filter = filterArg as RangeValue ?? new RangeValue(new[,] { { filterArg } });
                if (filter.RowCount != 1 && filter.ColCount != 1) return ErrorValue.Value;
                var flat = filter.Flatten();
                if (flat.Count != n) return ErrorValue.Value;
                keep = new bool[n];
                for (int i = firstDataRow; i < n; i++)
                {
                    var cell = flat[i];
                    if (cell is ErrorValue cellError) return cellError;
                    if (cell is TextValue) return ErrorValue.Value;
                    keep[i] = ToBool(cell);
                }
            }

            for (int i = firstDataRow; i < n; i++)
                if (keep is null || keep[i]) _included.Add(i);
            if (_included.Count == 0) return ErrorValue.Calc;

            // ── relationship / totals / sorting ────────────────────────────────────────────────
            int relationship = ReadOptionalInteger(request.FieldRelationship) ?? 0;
            if (relationship is not (0 or 1)) return ErrorValue.Value;
            bool tableMode = relationship == 1 && _k > 1;

            int rowDepth = ReadOptionalInteger(request.RowTotalDepth) ?? 1;
            int colDepth = ReadOptionalInteger(request.ColTotalDepth) ?? 1;
            if (!ValidDepth(rowDepth, _k) || !ValidDepth(colDepth, _p)) return ErrorValue.Value;
            if (tableMode && Math.Abs(rowDepth) > 1) return ErrorValue.Value;

            _relativeTo = request.IsGroupBy ? 2 : ReadOptionalInteger(request.RelativeTo) ?? 0;
            if (_relativeTo is < 0 or > 4) return ErrorValue.Value;

            int aggregateColumns = _m * _f;
            var rowSort = ReadSort(request.RowSortOrder, _k, aggregateColumns);
            var colSort = ReadSort(request.ColSortOrder, _p, aggregateColumns);
            if (rowSort is null || colSort is null) return ErrorValue.Value;

            // ── grouping ───────────────────────────────────────────────────────────────────────
            var rowRoot = BuildTree(_rowFields, _k, out _rowPath);
            var colRoot = BuildTree(_colFields, _p, out _colPath);

            List<GroupSlot> rowSlots;
            if (tableMode)
            {
                var leaves = new List<GroupNode>();
                CollectLeaves(rowRoot, _k, leaves);
                SortTableLeaves(leaves, rowSort, colRoot);
                rowSlots = leaves.Select(l => new GroupSlot(l, SlotKind.Detail)).ToList();
                if (rowDepth != 0)
                {
                    var total = new GroupSlot(rowRoot, SlotKind.Total);
                    if (rowDepth < 0) rowSlots.Insert(0, total); else rowSlots.Add(total);
                }
            }
            else
            {
                SortTree(rowRoot, rowSort, isRowAxis: true, colRoot, rowRoot);
                rowSlots = [];
                EmitSlots(rowRoot, _k, rowDepth, rowSlots);
            }

            SortTree(colRoot, colSort, isRowAxis: false, rowRoot, colRoot);
            var colSlots = new List<GroupSlot>();
            EmitSlots(colRoot, _p, colDepth, colSlots);

            return Assemble(rowSlots, colSlots, rowRoot, colRoot);
        }

        private static bool ValidDepth(int depth, int fieldCount)
        {
            int d = Math.Abs(depth);
            if (d <= 1) return true;
            return fieldCount >= 2 && d <= fieldCount;
        }

        private static bool TryReadFieldArray(ScalarValue? value, out ScalarValue[,] cells, out ScalarValue error)
        {
            error = ErrorValue.Value;
            cells = new ScalarValue[0, 0];
            switch (value)
            {
                case null:
                case BlankValue:
                    return true;
                case ErrorValue e:
                    error = e;
                    return false;
                case RangeValue range:
                    cells = range.Cells;
                    return true;
                case LambdaValue:
                    return false;
                default:
                    cells = new[,] { { value } };
                    return true;
            }
        }

        private static string[] FieldNames(ScalarValue[,] cells, int count, bool hasHeaders, string generatedPrefix)
        {
            var names = new string[count];
            for (int c = 0; c < count; c++)
            {
                names[c] = hasHeaders
                    ? HeaderText(cells[0, c])
                    : generatedPrefix + " " + (c + 1).ToString(CultureInfo.InvariantCulture);
            }
            return names;
        }

        private static string HeaderText(ScalarValue value) => value switch
        {
            TextValue t => t.Value,
            NumberValue n => n.Value.ToString(CultureInfo.InvariantCulture),
            DateTimeValue d => d.Value.ToString(CultureInfo.InvariantCulture),
            BoolValue b => b.Value ? "TRUE" : "FALSE",
            ErrorValue e => e.Code,
            _ => "",
        };

        private static int? ReadOptionalInteger(ScalarValue? value)
        {
            if (value is null or BlankValue or OmittedLambdaArgumentValue) return null;
            if (!TryGetScalarControlArgument(value, out var scalar, out var error))
                throw new FormulaEvalException(((ErrorValue)error).Code, "control argument");
            if (scalar is BlankValue) return null;
            if (scalar is ErrorValue e) throw new FormulaEvalException(e.Code, "control argument");
            double number = ToNumber(scalar);
            if (!double.IsFinite(number)) throw new FormulaEvalException("#VALUE!", "control argument");
            return (int)Math.Truncate(number);
        }

        // sort_order indexes the axis' field columns (1..fieldCount) followed by the aggregated columns.
        // Negative numbers sort descending; a vector is only allowed when every entry names a field column.
        private static AxisSort? ReadSort(ScalarValue? value, int fieldCount, int aggregateColumns)
        {
            var sort = new AxisSort();
            if (value is null or BlankValue) return sort;
            if (value is ErrorValue e) throw new FormulaEvalException(e.Code, "sort_order");
            var entries = value is RangeValue range ? range.Flatten() : [value];
            if (entries.Count == 0) return sort;
            var seen = new HashSet<int>();
            foreach (var entry in entries)
            {
                if (entry is ErrorValue entryError) throw new FormulaEvalException(entryError.Code, "sort_order");
                if (entry is BlankValue) continue;
                double raw = ToNumber(entry);
                if (!double.IsFinite(raw)) return null;
                int index = (int)Math.Truncate(raw);
                int abs = Math.Abs(index);
                if (abs == 0 || abs > fieldCount + aggregateColumns) return null;
                int direction = index < 0 ? -1 : 1;
                if (abs <= fieldCount)
                {
                    if (!seen.Add(abs)) return null;
                    sort.KeyDirections[abs] = direction;
                    sort.KeyPriority.Add((abs, direction));
                }
                else
                {
                    if (entries.Count > 1) return null;
                    sort.AggregateColumn = abs - fieldCount - 1;
                    sort.AggregateDirection = direction;
                }
            }
            return sort;
        }

        private GroupNode BuildTree(ScalarValue[,] fields, int depth, out GroupNode[][] paths)
        {
            var root = new GroupNode { Key = BlankValue.Instance, Level = 0 };
            int n = _values.GetLength(0);
            paths = new GroupNode[n][];
            var keyBuilder = new StringBuilder();
            int nextId = 1;
            foreach (int r in _included)
            {
                var path = new GroupNode[depth + 1];
                path[0] = root;
                root.Rows.Add(r);
                var node = root;
                for (int level = 1; level <= depth; level++)
                {
                    var key = fields[r, level - 1];
                    if (key is RangeValue nested) key = nested.RowCount > 0 && nested.ColCount > 0 ? nested.Cells[0, 0] : BlankValue.Instance;
                    keyBuilder.Clear();
                    AppendUniqueKey(keyBuilder, key);
                    var keyText = keyBuilder.ToString();
                    if (!node.ChildIndex.TryGetValue(keyText, out var child))
                    {
                        child = new GroupNode { Key = key, Level = level, Parent = node, Id = nextId++ };
                        node.ChildIndex[keyText] = child;
                        node.Children.Add(child);
                    }
                    child.Rows.Add(r);
                    path[level] = child;
                    node = child;
                }
                paths[r] = path;
            }
            return root;
        }

        private static void CollectLeaves(GroupNode node, int depth, List<GroupNode> leaves)
        {
            if (node.Level == depth) { leaves.Add(node); return; }
            foreach (var child in node.Children) CollectLeaves(child, depth, leaves);
        }

        private void SortTree(GroupNode node, AxisSort sort, bool isRowAxis, GroupNode otherRoot, GroupNode axisRoot)
        {
            if (node.Children.Count == 0) return;
            int level = node.Level + 1;
            Comparison<GroupNode> comparison;
            if (sort.AggregateColumn is { } aggregateColumn)
            {
                var cache = new Dictionary<GroupNode, ScalarValue>();
                ScalarValue Aggregate(GroupNode child)
                {
                    if (!cache.TryGetValue(child, out var v))
                    {
                        v = isRowAxis
                            ? AggregateCell(child, otherRoot, aggregateColumn / _f, aggregateColumn % _f)
                            : AggregateCell(otherRoot, child, aggregateColumn / _f, aggregateColumn % _f);
                        cache[child] = v;
                    }
                    return v;
                }
                comparison = (a, b) =>
                {
                    int c = CompareSortKey(Aggregate(a), Aggregate(b), sort.AggregateDirection);
                    return c != 0 ? c : CompareSortKey(a.Key, b.Key, 1);
                };
            }
            else
            {
                int direction = sort.KeyDirections.TryGetValue(level, out var d) ? d : 1;
                comparison = (a, b) => CompareSortKey(a.Key, b.Key, direction);
            }

            StableSort(node.Children, comparison);
            foreach (var child in node.Children) SortTree(child, sort, isRowAxis, otherRoot, axisRoot);
        }

        private void SortTableLeaves(List<GroupNode> leaves, AxisSort sort, GroupNode colRoot)
        {
            var keys = leaves.ToDictionary(l => l, l =>
            {
                var tuple = new ScalarValue[_k];
                for (var n = l; n.Level > 0; n = n.Parent!) tuple[n.Level - 1] = n.Key;
                return tuple;
            });
            var priority = new List<(int Level, int Direction)>(sort.KeyPriority);
            for (int level = 1; level <= _k; level++)
                if (!sort.KeyDirections.ContainsKey(level)) priority.Add((level, 1));

            Dictionary<GroupNode, ScalarValue>? aggregates = null;
            if (sort.AggregateColumn is { } column)
                aggregates = leaves.ToDictionary(l => l, l => AggregateCell(l, colRoot, column / _f, column % _f));

            StableSort(leaves, (a, b) =>
            {
                if (aggregates is not null)
                {
                    int c = CompareSortKey(aggregates[a], aggregates[b], sort.AggregateDirection);
                    if (c != 0) return c;
                }
                foreach (var (level, direction) in priority)
                {
                    int c = CompareSortKey(keys[a][level - 1], keys[b][level - 1], direction);
                    if (c != 0) return c;
                }
                return 0;
            });
        }

        private static void StableSort(List<GroupNode> items, Comparison<GroupNode> comparison)
        {
            var indexed = items.Select((item, index) => (item, index)).ToList();
            indexed.Sort((a, b) =>
            {
                int c = comparison(a.item, b.item);
                return c != 0 ? c : a.index.CompareTo(b.index);
            });
            for (int i = 0; i < items.Count; i++) items[i] = indexed[i].item;
        }

        // Lays out an axis: detail slots for the leaves, plus subtotal slots for levels 1..depth-1 and a
        // grand total slot, all after their group (or before it when the depth is negative).
        private static void EmitSlots(GroupNode root, int fieldCount, int totalDepth, List<GroupSlot> slots)
        {
            if (fieldCount == 0)
            {
                slots.Add(new GroupSlot(root, SlotKind.Detail));
                return;
            }
            int depth = Math.Abs(totalDepth);
            bool atTop = totalDepth < 0;
            void Emit(GroupNode node)
            {
                if (node.Level == fieldCount)
                {
                    slots.Add(new GroupSlot(node, SlotKind.Detail));
                    return;
                }
                bool total = node.Level == 0 ? depth >= 1 : node.Level < depth && node.Level < fieldCount;
                var kind = node.Level == 0 ? SlotKind.Total : SlotKind.Subtotal;
                if (total && atTop) slots.Add(new GroupSlot(node, kind));
                foreach (var child in node.Children) Emit(child);
                if (total && !atTop) slots.Add(new GroupSlot(node, kind));
            }
            Emit(root);
        }

        private ScalarValue AggregateCell(GroupNode rowNode, GroupNode colNode, int valueIndex, int functionIndex)
        {
            var subset = SelectRows(rowNode, colNode);
            if (subset.Count == 0) return new TextValue("");
            var aggregation = request.Spec.Functions[functionIndex];
            var lambda = aggregation.Lambda;
            ScalarValue result;
            if (lambda.Parameters.Count == 2)
            {
                var (totalRow, totalCol) = _relativeTo switch
                {
                    0 => (Root(rowNode), colNode),
                    1 => (rowNode, Root(colNode)),
                    2 => (Root(rowNode), Root(colNode)),
                    3 => (rowNode, colNode.Parent ?? colNode),
                    _ => (rowNode.Parent ?? rowNode, colNode),
                };
                var totalSet = SelectRows(totalRow, totalCol);
                result = ctx.InvokeLambda(lambda, [Column(subset, valueIndex), Column(totalSet, valueIndex)]);
            }
            else
            {
                result = ctx.InvokeLambda(lambda, [Column(subset, valueIndex)]);
            }
            if (!TryUnwrapLambdaCell(ref result)) return ErrorValue.Calc;
            return result is BlankValue ? new NumberValue(0) : result;
        }

        private static GroupNode Root(GroupNode node)
        {
            while (node.Parent is not null) node = node.Parent;
            return node;
        }

        private List<int> SelectRows(GroupNode rowNode, GroupNode colNode)
        {
            if (colNode.Level == 0) return rowNode.Rows;
            if (rowNode.Level == 0) return colNode.Rows;
            var result = new List<int>();
            if (rowNode.Rows.Count <= colNode.Rows.Count)
            {
                foreach (int r in rowNode.Rows)
                    if (_colPath[r][colNode.Level] == colNode) result.Add(r);
            }
            else
            {
                foreach (int r in colNode.Rows)
                    if (_rowPath[r][rowNode.Level] == rowNode) result.Add(r);
            }
            return result;
        }

        private RangeValue Column(List<int> rows, int valueIndex)
        {
            var cells = new ScalarValue[rows.Count, 1];
            for (int i = 0; i < rows.Count; i++) cells[i, 0] = _values[rows[i], valueIndex];
            return new RangeValue(cells);
        }

        private ScalarValue Assemble(List<GroupSlot> rowSlots, List<GroupSlot> colSlots, GroupNode rowRoot, GroupNode colRoot)
        {
            int labelColumns = _vertical ? 1 : 0;
            int keyColumns = _k + labelColumns;
            int horizontalFunctions = _vertical ? 1 : _f;
            int verticalFunctions = _vertical ? _f : 1;
            bool labelRow = horizontalFunctions > 1;
            int headerRows = _p + (labelRow ? 1 : 0) + (_showHeaders ? 1 : 0);
            int dataColumns = colSlots.Count * _m * horizontalFunctions;
            int totalRows = headerRows + rowSlots.Count * verticalFunctions;
            int totalColumns = keyColumns + dataColumns;
            if (totalColumns == 0 || totalRows == 0) return ErrorValue.Calc;
            if ((long)totalRows * totalColumns > FormulaSafetyLimits.MaxMaterializedRangeCells) return ErrorValue.Num;

            var output = new ScalarValue[totalRows, totalColumns];
            var empty = new TextValue("");
            for (int r = 0; r < totalRows; r++)
                for (int c = 0; c < totalColumns; c++)
                    output[r, c] = empty;

            // Column header block: one row per column field level, then function labels, then field names.
            for (int cs = 0; cs < colSlots.Count; cs++)
            {
                var slot = colSlots[cs];
                var keys = SlotKeys(slot, _p);
                for (int v = 0; v < _m; v++)
                    for (int fh = 0; fh < horizontalFunctions; fh++)
                    {
                        int column = keyColumns + (cs * _m + v) * horizontalFunctions + fh;
                        for (int level = 0; level < _p; level++) output[level, column] = keys[level];
                        if (labelRow) output[_p, column] = new TextValue(request.Spec.Functions[fh].Label);
                        if (_showHeaders) output[headerRows - 1, column] = new TextValue(_valueNames[v]);
                    }
            }
            if (_showHeaders)
            {
                for (int level = 0; level < _p && keyColumns > 0; level++)
                    output[level, keyColumns - 1] = new TextValue(_colNames[level]);
                for (int c = 0; c < _k; c++) output[headerRows - 1, c] = new TextValue(_rowNames[c]);
            }

            // Body.
            for (int rs = 0; rs < rowSlots.Count; rs++)
            {
                var slot = rowSlots[rs];
                var keys = SlotKeys(slot, _k);
                for (int fv = 0; fv < verticalFunctions; fv++)
                {
                    int row = headerRows + rs * verticalFunctions + fv;
                    for (int c = 0; c < _k; c++) output[row, c] = keys[c];
                    if (_vertical) output[row, _k] = new TextValue(request.Spec.Functions[fv].Label);
                    for (int cs = 0; cs < colSlots.Count; cs++)
                        for (int v = 0; v < _m; v++)
                            for (int fh = 0; fh < horizontalFunctions; fh++)
                            {
                                int column = keyColumns + (cs * _m + v) * horizontalFunctions + fh;
                                int functionIndex = _vertical ? fv : fh;
                                output[row, column] = AggregateCell(slot.Node, colSlots[cs].Node, v, functionIndex);
                            }
                }
            }

            return new RangeValue(output);
        }

        // The key cells an axis slot shows: a detail slot shows its full key path, a subtotal its own path
        // with the deeper levels blank, and the grand total "Total" in the first position.
        private static ScalarValue[] SlotKeys(GroupSlot slot, int fieldCount)
        {
            var keys = new ScalarValue[fieldCount];
            var empty = new TextValue("");
            for (int i = 0; i < fieldCount; i++) keys[i] = empty;
            if (fieldCount == 0) return keys;
            if (slot.Kind == SlotKind.Total)
            {
                keys[0] = new TextValue(GroupTotalLabel);
                return keys;
            }
            for (var node = slot.Node; node.Level > 0; node = node.Parent!)
                keys[node.Level - 1] = node.Key;
            return keys;
        }
    }
}
