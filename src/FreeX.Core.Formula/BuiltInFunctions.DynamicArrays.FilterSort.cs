using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    private static ScalarValue Filter(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue arrayError) return arrayError;
        var arr = args[0] is RangeValue arrayRange
            ? arrayRange
            : new RangeValue(new ScalarValue[1, 1] { { args[0] } });
        if (args[1] is ErrorValue includeError) return includeError;
        var include = args[1] is RangeValue includeRange
            ? includeRange
            : new RangeValue(new ScalarValue[1, 1] { { args[1] } });
        // if_empty (args[2]) is genuinely omitted only when the argument slot itself is absent
        // (args.Count <= 2) -- that case keeps FILTER's documented #CALC! default. Once the slot is
        // actually supplied, whatever it evaluates to (including BlankValue from an explicit
        // reference to an empty cell) must be used as-is rather than being coerced back to the
        // omitted-argument default: Excel shows a blank if_empty result as 0, the same way any other
        // formula whose final result is blank displays as 0 (see NormalizeTopLevelResult).
        var ifEmpty = args.Count > 2 ? args[2] : ErrorValue.Calc;

        if (include.ColCount == 1 && include.RowCount == arr.RowCount)
            return WithFilteredOmittedRows(FilterRows(arr, include, ifEmpty), arr, include);

        if (include.RowCount == 1 && include.ColCount == arr.ColCount)
            return FilterColumns(arr, include, ifEmpty);

        return ErrorValue.Value;
    }

    // A whole column filtered by a condition on a whole column, such as FILTER(A:A+1,A:A=""): both
    // hold only the rows up to the used range (RangeValue.OmittedCellCount), and the rows past them
    // are all kept or all left out, by the condition's value for them. Kept, they follow the
    // filtered held rows, with the array's value for them; a blank stays blank in an aggregate.
    private static ScalarValue WithFilteredOmittedRows(ScalarValue filtered, RangeValue arr, RangeValue include)
    {
        if (include.OmittedCellCount == 0 ||
            arr.ReferenceRowCount != include.ReferenceRowCount || arr.ReferenceColCount != arr.ColCount ||
            include.ReferenceColCount != 1)
            return filtered;
        // An error from the held rows stands; so does if_empty's result, or #CALC!, unless it only
        // says that no held row is kept.
        var keptHeldRow = HasAnyIncludedRow(include);
        if (filtered is ErrorValue && (keptHeldRow || !HeldRowsAreValidConditions(include)))
            return filtered;
        var omittedInclude = include.OmittedValue;
        if (omittedInclude is ErrorValue error) return error;
        if (!TryFilterIncluded(omittedInclude, out bool included)) return ErrorValue.Value;
        if (!included) return filtered;

        long omittedRows = include.ReferenceRowCount - include.RowCount;
        var omittedValue = arr.OmittedCellValue;
        if (filtered is RangeValue kept && keptHeldRow)
            return kept with { ReferenceRowCount = (int)(kept.RowCount + omittedRows), OmittedCellValue = omittedValue };
        // No held row is kept: the result is the rows past the used range alone.
        var first = new ScalarValue[1, arr.ColCount];
        for (int c = 0; c < arr.ColCount; c++)
            first[0, c] = omittedValue ?? BlankValue.Instance;
        return new RangeValue(first) { ReferenceRowCount = (int)omittedRows, OmittedCellValue = omittedValue };
    }

    private static bool HeldRowsAreValidConditions(RangeValue include)
    {
        for (int i = 0; i < include.RowCount; i++)
            if (include.Cells[i, 0] is ErrorValue || !TryFilterIncluded(include.Cells[i, 0], out _))
                return false;
        return true;
    }

    private static bool HasAnyIncludedRow(RangeValue include)
    {
        for (int i = 0; i < include.RowCount; i++)
            if (TryFilterIncluded(include.Cells[i, 0], out bool included) && included)
                return true;
        return false;
    }

    private static ScalarValue FilterRows(RangeValue arr, RangeValue include, ScalarValue ifEmpty)
    {
        var matchedRows = new List<int>();
        for (int i = 0; i < arr.RowCount; i++)
        {
            var v = include.Cells[i, 0];
            if (v is ErrorValue e) return e;
            if (!TryFilterIncluded(v, out bool included)) return ErrorValue.Value;
            if (included) matchedRows.Add(i);
        }

        if (matchedRows.Count == 0)
            return FilterEmptyResult(ifEmpty);

        var result = new ScalarValue[matchedRows.Count, arr.ColCount];
        for (int ri = 0; ri < matchedRows.Count; ri++)
            for (int c = 0; c < arr.ColCount; c++)
                result[ri, c] = FilterResultCell(arr.Cells[matchedRows[ri], c]);
        return new RangeValue(result);
    }

    private static ScalarValue FilterColumns(RangeValue arr, RangeValue include, ScalarValue ifEmpty)
    {
        var matchedCols = new List<int>();
        for (int c = 0; c < arr.ColCount; c++)
        {
            var v = include.Cells[0, c];
            if (v is ErrorValue e) return e;
            if (!TryFilterIncluded(v, out bool included)) return ErrorValue.Value;
            if (included) matchedCols.Add(c);
        }

        if (matchedCols.Count == 0)
            return FilterEmptyResult(ifEmpty);

        var result = new ScalarValue[arr.RowCount, matchedCols.Count];
        for (int r = 0; r < arr.RowCount; r++)
            for (int ci = 0; ci < matchedCols.Count; ci++)
                result[r, ci] = FilterResultCell(arr.Cells[r, matchedCols[ci]]);
        return new RangeValue(result);
    }

    // Excel materializes genuinely empty source cells as zero in FILTER's result.
    // Empty strings remain text, including strings returned by source formulas.
    private static ScalarValue FilterResultCell(ScalarValue value) =>
        value is BlankValue ? new NumberValue(0) : value;

    private static bool TryFilterIncluded(ScalarValue value, out bool included)
    {
        included = false;
        if (value is BlankValue) return true;
        if (value is BoolValue b)
        {
            included = b.Value;
            return true;
        }

        if (TryCellNumber(value, out double number))
        {
            included = number != 0;
            return true;
        }

        // Excel also takes the text TRUE or FALSE, in any case, typed or from a cell; other text,
        // including "1" and "", is #VALUE!.
        return value switch
        {
            DirectTextLiteralValue text => TryLogicalText(text.Value, out included),
            TextValue text => TryLogicalText(text.Value, out included),
            _ => false,
        };
    }

    private static ScalarValue FilterEmptyResult(ScalarValue ifEmpty) =>
        ifEmpty switch
        {
            ErrorValue e => e,
            RangeValue rvEmpty => rvEmpty,
            _ => new RangeValue(new ScalarValue[1, 1] { { ifEmpty } })
        };

    private static ScalarValue Sort(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue arrayError) return arrayError;
        var arr = args[0] is RangeValue arrayRange
            ? arrayRange
            : new RangeValue(new ScalarValue[1, 1] { { args[0] } });

        // by_col must be a single scalar; resolve it first so the sort orientation is known.
        if (!TryGetScalarControlArgument(args.Count > 3 ? args[3] : BlankValue.Instance, out var byColArg, out var byColError)) return byColError;
        bool byCol = byColArg is not BlankValue && ToBool(byColArg);

        // sort_index and sort_order may each be a 1-D array, defining a multi-key sort. A blank
        // sort_index defaults to a single key on the first row/column. sort_order defaults to
        // ascending; a single sort_order is broadcast across all keys.
        if (!TryReadSortControlVector(args.Count > 1 ? args[1] : BlankValue.Instance, out var sortIdxRaws, out var sortIdxError)) return sortIdxError;
        if (!TryReadSortControlVector(args.Count > 2 ? args[2] : BlankValue.Instance, out var sortOrderRaws, out var sortOrderError)) return sortOrderError;

        if (sortIdxRaws.Count == 0) sortIdxRaws = new List<double> { 1 };
        if (sortOrderRaws.Count == 0) sortOrderRaws = new List<double> { 1 };
        if (sortOrderRaws.Count != 1 && sortOrderRaws.Count != sortIdxRaws.Count) return ErrorValue.Value;

        var keyCount = sortIdxRaws.Count;
        int axisLength = byCol ? arr.RowCount : arr.ColCount;
        var keys = new (int Index, int Order)[keyCount];
        for (int k = 0; k < keyCount; k++)
        {
            double idxRaw = sortIdxRaws[k];
            if (!double.IsFinite(idxRaw)) return ErrorValue.Value;
            int idx = (int)idxRaw - 1;
            if (idx < 0 || idx >= axisLength) return ErrorValue.Value;

            double orderRaw = sortOrderRaws.Count == 1 ? sortOrderRaws[0] : sortOrderRaws[k];
            if (!double.IsFinite(orderRaw)) return ErrorValue.Value;
            // Excel floors sort_order, including negative fractional values.
            int order = (int)Math.Floor(orderRaw);
            if (order != 1 && order != -1) return ErrorValue.Value;

            keys[k] = (idx, order);
        }

        // Errors inside a sort key are ordinary (largest) values, see CompareSortKey.

        if (!byCol)
        {
            var rowIndices = CreateSequentialIndices(arr.RowCount);
            Array.Sort(rowIndices, (a, b) =>
            {
                foreach (var (idx, order) in keys)
                {
                    var cmp = CompareSortKey(arr.Cells[a, idx], arr.Cells[b, idx], order);
                    if (cmp != 0) return cmp;
                }
                return a.CompareTo(b); // stable: preserve original order for ties (Excel SORT is stable)
            });
            var result = new ScalarValue[arr.RowCount, arr.ColCount];
            for (int r = 0; r < arr.RowCount; r++)
                for (int c = 0; c < arr.ColCount; c++)
                    result[r, c] = arr.Cells[rowIndices[r], c];
            return new RangeValue(result);
        }
        else
        {
            var colIndices = CreateSequentialIndices(arr.ColCount);
            Array.Sort(colIndices, (a, b) =>
            {
                foreach (var (idx, order) in keys)
                {
                    var cmp = CompareSortKey(arr.Cells[idx, a], arr.Cells[idx, b], order);
                    if (cmp != 0) return cmp;
                }
                return a.CompareTo(b); // stable: preserve original order for ties (Excel SORT is stable)
            });
            var result = new ScalarValue[arr.RowCount, arr.ColCount];
            for (int r = 0; r < arr.RowCount; r++)
                for (int c = 0; c < arr.ColCount; c++)
                    result[r, c] = arr.Cells[r, colIndices[c]];
            return new RangeValue(result);
        }
    }

    // Reads a SORT control argument (sort_index / sort_order) as a flat list of numbers. A scalar
    // yields a single-element list; a 1-D array (row or column vector) yields its elements in order,
    // enabling multi-key sorts. A blank yields an empty list (caller applies the default). A 2-D
    // array or an embedded error is rejected.
    private static bool TryReadSortControlVector(ScalarValue value, out List<double> numbers, out ScalarValue error)
    {
        numbers = new List<double>();
        error = ErrorValue.Value;

        if (value is ErrorValue directError) { error = directError; return false; }
        if (value is BlankValue) return true;

        if (value is RangeValue range)
        {
            if (range.RowCount != 1 && range.ColCount != 1) return false; // 2-D control argument is invalid
            foreach (var cell in range.Cells)
            {
                if (cell is ErrorValue cellError) { error = cellError; return false; }
                if (cell is BlankValue) continue;
                numbers.Add(ToNumber(cell));
            }
            return true;
        }

        numbers.Add(ToNumber(value));
        return true;
    }

    // Excel's SORT/SORTBY always places blank cells LAST, regardless of ascending/descending order.
    // (Empty cells in the sort key are pushed to the end; only non-blank values honor sort_order.)
    private static int CompareSortKey(ScalarValue va, ScalarValue vb, int sortOrder)
    {
        // Excel always pushes empty cells to the very bottom of a SORT, regardless of
        // ascending/descending order. Only non-empty values honor sort_order.
        bool aBlank = va is BlankValue;
        bool bBlank = vb is BlankValue;
        if (aBlank && bBlank) return 0;
        if (aBlank) return 1;
        if (bBlank) return -1;
        // Errors are the largest values (numbers < text < booleans < errors) and order among themselves by
        // error type (#NULL! < #DIV/0! < #VALUE! < #REF! < #NAME? < #NUM! < #N/A); descending reverses all.
        bool aErr = va is ErrorValue;
        bool bErr = vb is ErrorValue;
        if (aErr || bErr)
        {
            if (aErr && bErr) return sortOrder * SortErrorRank(((ErrorValue)va).Code).CompareTo(SortErrorRank(((ErrorValue)vb).Code));
            return sortOrder * (aErr ? 1 : -1);
        }
        if (va is TextValue textA && vb is TextValue textB)
            return sortOrder * ExcelTextCollation.Compare(textA.Value, textB.Value);
        return sortOrder * CompareScalar(va, vb);
    }

    private static int SortErrorRank(string code) => code switch
    {
        "#NULL!" => 0,
        "#DIV/0!" => 1,
        "#VALUE!" => 2,
        "#REF!" => 3,
        "#NAME?" => 4,
        "#NUM!" => 5,
        "#N/A" => 6,
        _ => 7
    };

    private static ScalarValue SortBy(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue arrayError) return arrayError;
        var arr = args[0] is RangeValue arrayRange
            ? arrayRange
            : new RangeValue(new ScalarValue[1, 1] { { args[0] } });

        var keys = new List<(RangeValue Range, int Order)>();
        bool? sortRows = null;

        for (int i = 1; i < args.Count; i++)
        {
            if (args[i] is ErrorValue keyError) return keyError;
            var byArray = args[i] is RangeValue byArrayRange
                ? byArrayRange
                : new RangeValue(new ScalarValue[1, 1] { { args[i] } });

            if (!TryGetSortByOrientation(arr, byArray, out bool keySortsRows)) return ErrorValue.Value;
            if (sortRows.HasValue && sortRows.Value != keySortsRows) return ErrorValue.Value;
            sortRows ??= keySortsRows;

            int sortOrder = 1;
            if (i + 1 < args.Count)
            {
                if (!TryGetScalarControlArgument(args[i + 1], out var orderArg, out var orderError)) return orderError;
                if (orderArg is not BlankValue)
                {
                    if (orderArg is ErrorValue orderArgError) return orderArgError;
                    double orderRaw = ToNumber(orderArg);
                    if (!double.IsFinite(orderRaw)) return ErrorValue.Value;
                    // Excel floors the order before checking for 1 or -1. In particular,
                    // -0.1 means descending, while -1.1 is invalid.
                    sortOrder = (int)Math.Floor(orderRaw);
                    if (sortOrder != 1 && sortOrder != -1) return ErrorValue.Value;
                }
                i++;
            }

            keys.Add((byArray, sortOrder));
        }

        if (keys.Count == 0) return ErrorValue.Value;

        return sortRows.GetValueOrDefault(true)
            ? SortByRows(arr, keys)
            : SortByColumns(arr, keys);
    }

    private static bool TryGetSortByOrientation(RangeValue arr, RangeValue byArray, out bool sortRows)
    {
        if (byArray.RowCount == arr.RowCount && byArray.ColCount == 1)
        {
            sortRows = true;
            return true;
        }

        if (byArray.RowCount == 1 && byArray.ColCount == arr.ColCount)
        {
            sortRows = false;
            return true;
        }

        sortRows = true;
        return false;
    }

    private static ScalarValue SortByRows(RangeValue arr, IReadOnlyList<(RangeValue Range, int Order)> keys)
    {
        var rowIndices = CreateSequentialIndices(arr.RowCount);
        Array.Sort(rowIndices, (a, b) =>
        {
            foreach (var key in keys)
            {
                int cmp = CompareSortKey(key.Range.Cells[a, 0], key.Range.Cells[b, 0], key.Order);
                if (cmp != 0) return cmp;
            }

            return a.CompareTo(b);
        });

        var result = new ScalarValue[arr.RowCount, arr.ColCount];
        for (int r = 0; r < arr.RowCount; r++)
            for (int c = 0; c < arr.ColCount; c++)
                result[r, c] = arr.Cells[rowIndices[r], c];
        return new RangeValue(result);
    }

    private static ScalarValue SortByColumns(RangeValue arr, IReadOnlyList<(RangeValue Range, int Order)> keys)
    {
        var colIndices = CreateSequentialIndices(arr.ColCount);
        Array.Sort(colIndices, (a, b) =>
        {
            foreach (var key in keys)
            {
                int cmp = CompareSortKey(key.Range.Cells[0, a], key.Range.Cells[0, b], key.Order);
                if (cmp != 0) return cmp;
            }

            return a.CompareTo(b);
        });

        var result = new ScalarValue[arr.RowCount, arr.ColCount];
        for (int r = 0; r < arr.RowCount; r++)
            for (int c = 0; c < arr.ColCount; c++)
                result[r, c] = arr.Cells[r, colIndices[c]];
        return new RangeValue(result);
    }

    private static int[] CreateSequentialIndices(int count)
    {
        var indices = new int[count];
        for (var i = 0; i < indices.Length; i++)
            indices[i] = i;

        return indices;
    }
}

