using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // ── Phase D: Higher-order function implementations ───────────────────────

    // MAP(array1, [array2, ...], lambda(v1, [v2, ...])) → same-shape array
    private static RangeValue SingleCellArray(ScalarValue value) =>
        new(new[,] { { value } });

    // A lambda result that is a 1x1 array (BYROW(A1:A3,LAMBDA(r,r*2)) - r is a 1x1 range) counts as its single
    // value; anything bigger cannot fill one result cell (#CALC!).
    private static bool TryUnwrapLambdaCell(ref ScalarValue value)
    {
        if (value is not RangeValue range) return true;
        if (range.RowCount != 1 || range.ColCount != 1) return false;
        value = range.Cells[0, 0];
        return true;
    }

    private static ScalarValue MapFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count < 2) return ErrorValue.Value;
        if (args[^1] is ErrorValue lambdaErr) return lambdaErr;
        if (args[^1] is not LambdaValue lambda) return ErrorValue.Value;

        var arrays = new List<RangeValue>(args.Count - 1);
        for (int i = 0; i < args.Count - 1; i++)
        {
            if (args[i] is ErrorValue e) return e;
            arrays.Add(args[i] is RangeValue rv ? rv : SingleCellArray(args[i]));
        }

        // A 1x1 array — whether from a genuine single-cell range (e.g. A2:A2) or from
        // wrapping a plain scalar argument via SingleCellArray (e.g. a bare cell ref like
        // B1) — broadcasts against every other array's shape, matching real Excel's MAP
        // scalar-broadcast rule. Arrays that are NOT 1x1 must still all share one shape.
        // Differently-shaped arrays extend to the largest rows x cols; a cell missing from any
        // non-1x1 array is #N/A without calling the lambda (Excel: MAP(A1:A3,B1:B2,f) is 3x1 with a
        // trailing #N/A, and a 3x1 against a 1x3 is 3x3 with only the shared top-left cell computed).
        int rows = 1, cols = 1;
        foreach (var a in arrays)
        {
            if (a.RowCount == 1 && a.ColCount == 1) continue;
            rows = Math.Max(rows, a.RowCount);
            cols = Math.Max(cols, a.ColCount);
        }
        if (lambda.Parameters.Count != arrays.Count) return ErrorValue.Value;

        var result = new ScalarValue[rows, cols];
        var invokeArgs = new ScalarValue[arrays.Count];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                var missing = false;
                for (int k = 0; k < arrays.Count; k++)
                {
                    var a = arrays[k];
                    if (a.RowCount == 1 && a.ColCount == 1) invokeArgs[k] = a.At(1, 1);
                    else if (r < a.RowCount && c < a.ColCount) invokeArgs[k] = a.At(r + 1, c + 1);
                    else { missing = true; break; }
                }
                if (missing) { result[r, c] = ErrorValue.NA; continue; }
                var value = ctx.InvokeLambda(lambda, invokeArgs);
                if (!TryUnwrapLambdaCell(ref value)) return ErrorValue.Calc;
                result[r, c] = value is LambdaValue ? ErrorValue.Calc : value;
            }
        return new RangeValue(result);
    }

    // REDUCE([initial_value], array, lambda(accumulator, value)) → scalar
    // initial_value is optional (Excel: "If no value is supplied for the initial_value, the
    // first value in the array will be used as the starting value" and reduction then proceeds
    // from the array's second element).
    private static ScalarValue ReduceFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count is < 2 or > 3) return ErrorValue.Value;
        bool hasInitialValue = args.Count == 3;
        var arrayArg = args[hasInitialValue ? 1 : 0];
        var lambdaArg = args[hasInitialValue ? 2 : 1];
        if (arrayArg is ErrorValue e) return e;
        var rv = arrayArg is RangeValue range ? range : SingleCellArray(arrayArg);
        if (lambdaArg is ErrorValue lambdaErr) return lambdaErr;
        if (lambdaArg is not LambdaValue lambda) return ErrorValue.Value;
        if (lambda.Parameters.Count != 2) return ErrorValue.Value;

        var flat = rv.Flatten();
        int startIndex;
        ScalarValue acc;
        if (hasInitialValue)
        {
            acc = args[0];
            startIndex = 0;
        }
        else
        {
            if (flat.Count == 0) return ErrorValue.Value;
            acc = flat[0];
            startIndex = 1;
        }

        for (int i = startIndex; i < flat.Count; i++)
        {
            acc = ctx.InvokeLambda(lambda, [acc, flat[i]]);
        }
        return acc;
    }

    // SCAN([initial_value], array, lambda(accumulator, value)) → same-shape array of intermediates
    // initial_value is optional, matching REDUCE: when omitted, the array's first element seeds
    // the accumulator (and becomes the first output element) and scanning proceeds from the
    // second element.
    private static ScalarValue ScanFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count is < 2 or > 3) return ErrorValue.Value;
        bool hasInitialValue = args.Count == 3;
        var arrayArg = args[hasInitialValue ? 1 : 0];
        var lambdaArg = args[hasInitialValue ? 2 : 1];
        if (arrayArg is ErrorValue e) return e;
        var rv = arrayArg is RangeValue range ? range : SingleCellArray(arrayArg);
        if (lambdaArg is ErrorValue lambdaErr) return lambdaErr;
        if (lambdaArg is not LambdaValue lambda) return ErrorValue.Value;
        if (lambda.Parameters.Count != 2) return ErrorValue.Value;

        int rows = rv.RowCount, cols = rv.ColCount;
        if (!hasInitialValue && rows * cols == 0) return ErrorValue.Value;
        var flat = rv.Flatten();
        var result = new ScalarValue[rows, cols];
        ScalarValue acc = hasInitialValue ? args[0] : flat[0];
        int flatIndex = 0;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                if (!hasInitialValue && flatIndex == 0)
                {
                    result[r, c] = acc;
                }
                else
                {
                    acc = ctx.InvokeLambda(lambda, [acc, flat[flatIndex]]);
                    if (!TryUnwrapLambdaCell(ref acc)) return ErrorValue.Calc;
                    if (acc is LambdaValue) acc = ErrorValue.Calc;
                    result[r, c] = acc;
                }
                flatIndex++;
            }
        return new RangeValue(result);
    }

    // BYROW(array, lambda(row)) → N×1 array
    private static ScalarValue ByRowFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count != 2) return ErrorValue.Value;
        if (args[0] is ErrorValue e) return e;
        var rv = args[0] is RangeValue range ? range : SingleCellArray(args[0]);
        if (args[1] is ErrorValue lambdaErr) return lambdaErr;
        if (args[1] is not LambdaValue lambda) return ErrorValue.Value;
        if (lambda.Parameters.Count != 1) return ErrorValue.Value;

        int rows = rv.RowCount, cols = rv.ColCount;
        var result = new ScalarValue[rows, 1];
        for (int r = 0; r < rows; r++)
        {
            var rowCells = new ScalarValue[1, cols];
            for (int c = 0; c < cols; c++) rowCells[0, c] = rv.At(r + 1, c + 1);
            var value = ctx.InvokeLambda(lambda, [new RangeValue(rowCells)]);
            if (!TryUnwrapLambdaCell(ref value)) return ErrorValue.Calc;
            result[r, 0] = value is LambdaValue ? ErrorValue.Calc : value;
        }
        return new RangeValue(result);
    }

    // BYCOL(array, lambda(col)) → 1×M array
    private static ScalarValue ByColFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count != 2) return ErrorValue.Value;
        if (args[0] is ErrorValue e) return e;
        var rv = args[0] is RangeValue range ? range : SingleCellArray(args[0]);
        if (args[1] is ErrorValue lambdaErr) return lambdaErr;
        if (args[1] is not LambdaValue lambda) return ErrorValue.Value;
        if (lambda.Parameters.Count != 1) return ErrorValue.Value;

        int rows = rv.RowCount, cols = rv.ColCount;
        var result = new ScalarValue[1, cols];
        for (int c = 0; c < cols; c++)
        {
            var colCells = new ScalarValue[rows, 1];
            for (int r = 0; r < rows; r++) colCells[r, 0] = rv.At(r + 1, c + 1);
            var value = ctx.InvokeLambda(lambda, [new RangeValue(colCells)]);
            if (!TryUnwrapLambdaCell(ref value)) return ErrorValue.Calc;
            result[0, c] = value is LambdaValue ? ErrorValue.Calc : value;
        }
        return new RangeValue(result);
    }

    // MAKEARRAY(rows, cols, lambda(row_num, col_num)) → rows×cols array
    private static ScalarValue MakeArrayFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args.Count != 3) return ErrorValue.Value;
        if (!TryGetScalarControlArgument(args[0], out var rowsArg, out var rowsError)) return rowsError;
        if (!TryGetScalarControlArgument(args[1], out var colsArg, out var colsError)) return colsError;
        if (args[2] is ErrorValue lambdaErr) return lambdaErr;
        if (args[2] is not LambdaValue lambda) return ErrorValue.Value;
        if (lambda.Parameters.Count != 2) return ErrorValue.Value;
        double rawRows;
        double rawCols;
        try
        {
            rawRows = ToNumber(rowsArg);
            rawCols = ToNumber(colsArg);
        }
        catch (FormulaEvalException)
        {
            return ErrorValue.Value;
        }

        if (!double.IsFinite(rawRows) || !double.IsFinite(rawCols)) return ErrorValue.Value;
        // Measured against Excel: MAKEARRAY wants whole-number dimensions (2.9 is #VALUE!, not truncated).
        if (rawRows != Math.Floor(rawRows) || rawCols != Math.Floor(rawCols)) return ErrorValue.Value;
        int rows = (int)rawRows, cols = (int)rawCols;
        if (rows < 1 || cols < 1 || (long)rows * cols > FormulaSafetyLimits.MaxMaterializedRangeCells) return ErrorValue.Value;

        var result = new ScalarValue[rows, cols];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                var value = ctx.InvokeLambda(lambda, [new NumberValue(r + 1), new NumberValue(c + 1)]);
                if (!TryUnwrapLambdaCell(ref value)) return ErrorValue.Calc;
                // Preserve blanks: Excel displays zero in the array but ISBLANK(INDEX(...))
                // still observes the lambda's blank result.
                result[r, c] = value;
            }
        return new RangeValue(result);
    }
}
