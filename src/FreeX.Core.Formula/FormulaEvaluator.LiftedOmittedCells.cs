using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public sealed partial class FormulaEvaluator
{
    /// <summary>
    /// A function that takes values, such as ISBLANK, LEN or ABS, works cell by cell on an array
    /// given for one of its values. When that array comes from a reference past the used range,
    /// such as A:A, only the cells up to the used range are held (RangeValue.OmittedCellCount),
    /// and every cell past them has the same value. The result keeps the reference's size, and
    /// the value for those cells is the function's result for that one value, so
    /// SUMPRODUCT(--ISBLANK(A:A)) counts every blank cell of the column, as in Excel.
    /// </summary>
    private static ScalarValue WithLiftedOmittedCells(
        string functionName,
        BuiltInFunctions.FormulaFunction func,
        List<ScalarValue> args,
        IEvalContext context,
        ScalarValue result)
    {
        if (result is not RangeValue { OmittedCellCount: 0 } lifted ||
            !ExcelFunctionTable.TryGetByName(functionName, out var info) || info.ReturnClass != 'V')
            return result;

        RangeValue? source = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (Unwrap(args[i]) is not RangeValue range)
                continue;
            // Every array argument must be a value argument past the used range, all of the same size.
            // A reference argument, as N's, takes an array computed from one cell by cell too,
            // such as N(+A:A); given the reference itself, N(A:A) is N of its first cell.
            var parameterClass = info.ParameterClass(i);
            if (range.OmittedCellCount == 0 ||
                !(parameterClass == 'V' || parameterClass == 'R' && !range.IsSheetReference))
                return result;
            if (source is null)
                source = range;
            else if (range.RowCount != source.RowCount || range.ColCount != source.ColCount ||
                     range.ReferenceRowCount != source.ReferenceRowCount ||
                     range.ReferenceColCount != source.ReferenceColCount)
                return result;
        }

        if (source is null || lifted.RowCount != source.RowCount || lifted.ColCount != source.ColCount)
            return result;

        var omittedArgs = new List<ScalarValue>(args.Count);
        foreach (var arg in args)
            omittedArgs.Add(Unwrap(arg) is RangeValue range ? range.OmittedValue : arg);
        var omitted = func(omittedArgs, context);
        return lifted with
        {
            ReferenceRowCount = source.ReferenceRowCount,
            ReferenceColCount = source.ReferenceColCount,
            OmittedCellValue = omitted is RangeValue ? ErrorValue.Value : omitted,
        };

        static ScalarValue Unwrap(ScalarValue value) => value is ReferencedScalarValue referenced ? referenced.Value : value;
    }

    // The aggregates that take the cells past the used range as runs of one value (OmittedCellRunValue).
    private static bool HasOmittedCellRunPath(string functionName) =>
        functionName.ToUpperInvariant() is "SUM" or "COUNT" or "COUNTA" or "AVERAGE" or "PRODUCT"
            or "MIN" or "MAX" or "MINA" or "MAXA" or "AND" or "OR" or "GCD" or "LCM" or "XOR"
            or "MEDIAN" or "MODE" or "MODE.SNGL"
            or "VAR" or "VAR.S" or "VARP" or "VAR.P" or "STDEV" or "STDEV.S" or "STDEVP" or "STDEV.P";

    /// <summary>
    /// Calls an aggregate whose arguments hold runs of n copies of one value (OmittedCellRunValue),
    /// without listing the copies: SUM, COUNT and COUNTA add n times the value's own share;
    /// MIN, MAX, AND and OR take the value once; AVERAGE divides the SUM by the COUNT worked out the
    /// same way; PRODUCT multiplies by the value to the power n. An error is found by calling the
    /// function with each run as one copy, in its place among the arguments.
    /// </summary>
    private static ScalarValue EvaluateWithOmittedCellRuns(
        string functionName,
        BuiltInFunctions.FormulaFunction func,
        List<ScalarValue> args,
        IEvalContext context)
    {
        var firstRun = args.FindIndex(arg => arg is OmittedCellRunValue);
        if (firstRun < 0)
            return func(args, context);

        // Each run once, in its place: the result for MIN, MAX, AND and OR, and any error.
        var once = args.Select(arg => arg is OmittedCellRunValue run ? run.Value : arg).ToList();
        var onceResult = func(once, context);
        var name = functionName.ToUpperInvariant();
        if (onceResult is ErrorValue || name is "MIN" or "MAX" or "MINA" or "MAXA" or "AND" or "OR" or "GCD" or "LCM")
            return onceResult;

        var held = args.Where(arg => arg is not OmittedCellRunValue).ToList();
        var runs = args.OfType<OmittedCellRunValue>().ToList();
        switch (name)
        {
            case "XOR":
                // n copies of one logical: it counts only when n is odd.
                return func(args.Where(arg => arg is not OmittedCellRunValue { Count: var n } || n % 2 == 1)
                    .Select(arg => arg is OmittedCellRunValue run ? run.Value : arg).ToList(), context);
            case "MEDIAN" or "MODE" or "MODE.SNGL":
            {
                // A run longer than all the other values holds the middle and is the most
                // frequent value, so h + 2 copies of it give the same MEDIAN and MODE as n.
                var cap = (long)held.Count + 2 * runs.Count + 2;
                var listed = new List<ScalarValue>(held.Count);
                foreach (var arg in args)
                {
                    if (arg is not OmittedCellRunValue run)
                    {
                        listed.Add(arg);
                        continue;
                    }
                    for (long i = 0, copies = Math.Min(run.Count, cap); i < copies; i++)
                        listed.Add(run.Value);
                }
                return func(listed, context);
            }
            case "VAR" or "VAR.S" or "VARP" or "VAR.P" or "STDEV" or "STDEV.S" or "STDEVP" or "STDEV.P":
                return VarianceWithRuns(name, held, runs, context) ?? onceResult;
            case "SUM" or "COUNT" or "COUNTA":
                return AddRuns(func, held, runs, context) is { } added ? NumberResultFor(added) : onceResult;
            case "AVERAGE":
            {
                if (!BuiltInFunctions.TryGet("SUM", out var sum) || !BuiltInFunctions.TryGet("COUNT", out var count))
                    return onceResult;
                if (AddRuns(sum.Func, held, runs, context) is not { } sumTotal ||
                    AddRuns(count.Func, held, runs, context) is not { } cells)
                    return onceResult;
                return cells == 0 ? ErrorValue.DivByZero : NumberResultFor(sumTotal / cells);
            }
            case "PRODUCT":
            {
                if (!BuiltInFunctions.TryGet("COUNT", out var count))
                    return onceResult;
                var product = func(held, context) is NumberValue heldProduct &&
                              count.Func(held, context) is NumberValue { Value: > 0 }
                    ? heldProduct.Value
                    : 1.0;
                var numeric = false;
                foreach (var run in runs)
                {
                    if (count.Func([run.Value], context) is not NumberValue { Value: > 0 })
                        continue;
                    numeric = true;
                    if (func([run.Value], context) is not NumberValue value)
                        return onceResult;
                    product *= Math.Pow(value.Value, run.Count);
                }
                if (!numeric)
                    return onceResult;
                return double.IsFinite(product) ? NumberResultFor(product) : ErrorValue.Num;
            }
            default:
                return onceResult;
        }

        // The held values' count, mean and sum of squared deviations (from COUNT, SUM and VAR.P, with
        // the same rules for what counts), merged with each run of n copies of v (Chan et al.).
        static ScalarValue? VarianceWithRuns(string name, List<ScalarValue> held, List<OmittedCellRunValue> runs, IEvalContext context)
        {
            if (!BuiltInFunctions.TryGet("COUNT", out var count) || !BuiltInFunctions.TryGet("SUM", out var sum) ||
                !BuiltInFunctions.TryGet("VAR.P", out var varP))
                return null;
            if (count.Func(held, context) is not NumberValue heldCount || sum.Func(held, context) is not NumberValue heldSum)
                return null;
            double n = heldCount.Value;
            double mean = n > 0 ? heldSum.Value / n : 0;
            double m2 = 0;
            if (n > 0)
            {
                if (varP.Func(held, context) is not NumberValue heldVariance)
                    return null;
                m2 = heldVariance.Value * n;
            }
            foreach (var run in runs)
            {
                if (count.Func([run.Value], context) is not NumberValue { Value: > 0 } ||
                    sum.Func([run.Value], context) is not NumberValue value)
                    continue;
                double k = run.Count;
                var delta = value.Value - mean;
                var total = n + k;
                m2 += delta * delta * n * k / total;
                mean += delta * k / total;
                n = total;
            }
            var sample = name is "VAR" or "VAR.S" or "STDEV" or "STDEV.S";
            var divisor = sample ? n - 1 : n;
            if (divisor <= 0)
                return ErrorValue.DivByZero;
            var variance = m2 / divisor;
            return NumberResultFor(name.StartsWith("STDEV", StringComparison.Ordinal) ? Math.Sqrt(variance) : variance);
        }

        // f(held) plus, for each run, n times what one copy of its value adds to f(held).
        static double? AddRuns(BuiltInFunctions.FormulaFunction f, List<ScalarValue> held, List<OmittedCellRunValue> runs, IEvalContext context)
        {
            if (f(held, context) is not NumberValue baseValue)
                return null;
            var total = baseValue.Value;
            foreach (var run in runs)
            {
                var withOne = new List<ScalarValue>(held.Count + 1);
                withOne.AddRange(held);
                withOne.Add(run.Value);
                if (f(withOne, context) is not NumberValue oneMore)
                    return null;
                total += (oneMore.Value - baseValue.Value) * run.Count;
            }
            return double.IsFinite(total) ? total : null;
        }

        static ScalarValue NumberResultFor(double value) => new NumberValue(RoundTo15SignificantDigits(value));
    }
}
