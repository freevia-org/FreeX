using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // SUMPRODUCT(array1, [array2, ...])
    private static ScalarValue Sumproduct(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        var arrays = new List<IReadOnlyList<ScalarValue>>();
        // The arguments' cells past the held ones, when every argument is a reference past the
        // used range (or an array computed from one) of the same size (RangeValue.OmittedCellCount).
        var omitted = new List<ScalarValue>();
        long omittedCount = -1;
        int firstRows = -1, firstCols = -1;
        bool shapeMismatch = false;
        foreach (var a in args)
        {
            var value = a is ReferencedScalarValue reference ? reference.Value : a;
            if (value is ErrorValue e) return e;
            if (value is RangeValue rv)
            {
                // Excel propagates errors in array arguments even when their
                // dimensions differ. Check the contents before shape validation.
                foreach (var cell in rv.Cells)
                    if (cell is ErrorValue cellError) return cellError;
                if (firstRows == -1) { firstRows = rv.RowCount; firstCols = rv.ColCount; }
                else if (rv.RowCount != firstRows || rv.ColCount != firstCols) shapeMismatch = true;
                arrays.Add(rv.Flatten());
                omittedCount = omittedCount == -1 || omittedCount == rv.OmittedCellCount ? rv.OmittedCellCount : 0;
                omitted.Add(rv.OmittedValue);
            }
            // SUMPRODUCT treats nonnumeric entries as zero, including direct
            // logical arguments and single-cell references.
            else
            {
                arrays.Add([value]);
                omittedCount = 0;
            }
        }
        if (shapeMismatch) return ErrorValue.Value;
        if (arrays.Count == 0) return new NumberValue(0);
        int len = arrays[0].Count;
        for (int k = 1; k < arrays.Count; k++)
            if (arrays[k].Count != len) return ErrorValue.Value;
        double total = 0;
        for (int i = 0; i < len; i++)
        {
            double product = 1;
            for (int k = 0; k < arrays.Count; k++)
            {
                var v = arrays[k][i];
                if (v is ErrorValue ev) return ev;
                // Nonnumeric array entries, including logicals, contribute zero.
                // Arithmetic in the argument can explicitly coerce them to numbers.
                double term = TryCellNumber(v, out double value) ? value : 0;
                product *= term;
                if (!double.IsFinite(product)) return ErrorValue.Num;
            }
            total += product;
            if (!double.IsFinite(total)) return ErrorValue.Num;
        }
        if (omittedCount > 0)
        {
            double product = 1;
            foreach (var v in omitted)
            {
                if (v is ErrorValue ev) return ev;
                product *= TryCellNumber(v, out double value) ? value : 0;
            }
            total += product * omittedCount;
            if (!double.IsFinite(total)) return ErrorValue.Num;
        }
        // Match the 15-significant-digit rounding applied after every +,-,*,/,^ binary
        // arithmetic result (FormulaEvaluator.Operators.cs) for consistency with SUM and
        // with the arithmetic-operator path.
        return NumberResult(FormulaEvaluator.RoundTo15SignificantDigits(total));
    }

    private static ScalarValue Product(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        double result = 1.0;
        bool sawNumeric = false;
        foreach (var a in args)
        {
            if (a is ErrorValue e) return e;
            if (a is ReferencedScalarValue referenced)
            {
                if (TryReferencedNumber(referenced, out double value, out var refError)) { result *= value; sawNumeric = true; }
                else if (refError is not null) return refError;
                continue;
            }
            if (a is DirectTextLiteralValue direct)
            {
                if (!TryDirectTextNumber(direct, out double value)) return ErrorValue.Value;
                if (!double.IsFinite(value)) return ErrorValue.Num;
                result *= value;
                sawNumeric = true;
            }
            else if (a is NumberValue or BoolValue or DateTimeValue) { result *= ToNumber(a); sawNumeric = true; }
        }
        // Match the 15-significant-digit rounding applied after every +,-,*,/,^ binary
        // arithmetic result (FormulaEvaluator.Operators.cs), mirroring the fix already applied
        // to Sum()/Sumproduct() above, so PRODUCT(range) stays interchangeable with the
        // textually-expanded chain of * over the same cells.
        return NumberResult(sawNumeric ? FormulaEvaluator.RoundTo15SignificantDigits(result) : 0);
    }

    private static ScalarValue SumSq(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        double total = 0;
        foreach (var arg in args)
        {
            if (arg is ErrorValue e) return e;
            if (arg is ReferencedScalarValue referenced)
            {
                if (TryReferencedNumber(referenced, out var referencedNumber, out var referencedError))
                {
                    total += referencedNumber * referencedNumber;
                    if (!double.IsFinite(total)) return ErrorValue.Num;
                }
                else if (referencedError is not null)
                {
                    return referencedError;
                }

                continue;
            }
            if (arg is RangeValue range)
            {
                foreach (var value in range.Flatten())
                {
                    if (value is ErrorValue cellError) return cellError;
                    if (!TryCellNumber(value, out var number)) continue;
                    total += number * number;
                    if (!double.IsFinite(total)) return ErrorValue.Num;
                }
                // The cells past the used range of an array such as A:A+1 all have one value
                // (RangeValue.OmittedCellValue): SUMSQ(A:A+1) adds 1 for each of them, as in Excel.
                if (range.OmittedCellCount > 0 && range.OmittedCellValue is { } omitted)
                {
                    if (omitted is ErrorValue omittedError) return omittedError;
                    if (TryCellNumber(omitted, out var omittedNumber))
                    {
                        total += omittedNumber * omittedNumber * range.OmittedCellCount;
                        if (!double.IsFinite(total)) return ErrorValue.Num;
                    }
                }

                continue;
            }

            // Measured against Excel: a typed text argument that is not a number is #VALUE! (SUMSQ(1,"a")).
            if (arg is DirectTextLiteralValue directText && !TryDirectTextNumber(directText, out _))
                return ErrorValue.Value;

            foreach (var value in FlattenMathArguments(arg))
            {
                if (value is ErrorValue cellError) return cellError;
                if (!TryMathAggregateNumber(value, out var number)) continue;
                total += number * number;
                if (!double.IsFinite(total)) return ErrorValue.Num;
            }
        }

        return NumberResult(total);
    }

    private static ScalarValue SumX2My2(IReadOnlyList<ScalarValue> args, IEvalContext ctx) =>
        SumXPair(args[0], args[1], (x, y) => x * x - y * y);

    private static ScalarValue SumX2Py2(IReadOnlyList<ScalarValue> args, IEvalContext ctx) =>
        SumXPair(args[0], args[1], (x, y) => x * x + y * y);

    private static ScalarValue SumXMy2(IReadOnlyList<ScalarValue> args, IEvalContext ctx) =>
        SumXPair(args[0], args[1], (x, y) =>
        {
            var difference = x - y;
            return difference * difference;
        });

    private static ScalarValue SumXPair(ScalarValue first, ScalarValue second, Func<double, double, double> map)
    {
        if (first is ErrorValue e0) return e0;
        if (second is ErrorValue e1) return e1;
        var firstIsReferenceArray = first is RangeValue;
        var secondIsReferenceArray = second is RangeValue;
        var firstRange = first is RangeValue range0 ? range0 : SingleCellArray(first);
        var secondRange = second is RangeValue range1 ? range1 : SingleCellArray(second);
        // Excel pairs the two arrays element by element in row order, so only the counts must
        // match: a 3x1 range pairs with a 1x3 range (Excel's cached SUMX2MY2(B8:B10,G8:I8) in
        // Apache POI's FormulaEvalTestData). With no numeric pair at all the result is #DIV/0!.
        var count = firstRange.RowCount * firstRange.ColCount;
        if (count != secondRange.RowCount * secondRange.ColCount)
            return ErrorValue.NA;

        double total = 0;
        var pairs = 0;
        for (var index = 0; index < count; index++)
            {
                var left = firstRange.Cells[index / firstRange.ColCount, index % firstRange.ColCount];
                var right = secondRange.Cells[index / secondRange.ColCount, index % secondRange.ColCount];
                if (left is ErrorValue leftError) return leftError;
                if (right is ErrorValue rightError) return rightError;
                if (!TrySumXPairNumber(left, firstIsReferenceArray, out var x, out var leftErrorValue))
                {
                    if (leftErrorValue is not null) return leftErrorValue;
                    continue;
                }

                if (!TrySumXPairNumber(right, secondIsReferenceArray, out var y, out var rightErrorValue))
                {
                    if (rightErrorValue is not null) return rightErrorValue;
                    continue;
                }

                total += map(x, y);
                pairs++;
                if (!double.IsFinite(total)) return ErrorValue.Num;
            }

        return pairs == 0 ? ErrorValue.DivByZero : NumberResult(total);
    }

    private static bool TrySumXPairNumber(ScalarValue value, bool isReferenceArray, out double number, out ErrorValue? error)
    {
        number = 0;
        error = null;

        if (isReferenceArray)
        {
            if (!TryCellNumber(value, out number))
                return false;

            if (double.IsFinite(number))
                return true;

            error = ErrorValue.Num;
            return false;
        }

        if (IsNonFiniteDirectTextNumber(value))
        {
            error = ErrorValue.Num;
            return false;
        }

        if (TryMathAggregateNumber(value, out number))
            return true;

        error = ErrorValue.Value;
        return false;
    }

    private static IEnumerable<ScalarValue> FlattenMathArguments(ScalarValue value)
    {
        if (value is RangeValue range)
        {
            foreach (var cell in range.Flatten())
                yield return cell;
        }
        else
        {
            yield return value;
        }
    }

    private static bool TryMathAggregateNumber(ScalarValue value, out double number)
    {
        number = 0;
        if (TryCellNumber(value, out number)) return double.IsFinite(number);
        if (value is BoolValue b)
        {
            number = b.Value ? 1 : 0;
            return true;
        }
        if (value is DirectTextLiteralValue direct && TryDirectTextNumber(direct, out number))
            return double.IsFinite(number);
        return false;
    }

    private static bool IsNonFiniteDirectTextNumber(ScalarValue value) =>
        value is DirectTextLiteralValue direct &&
        TryDirectTextNumber(direct, out var number) &&
        !double.IsFinite(number);

    private static ScalarValue Gcd(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        long result = 0;
        foreach (var a in args)
        {
            if (a is ErrorValue e) return e;
            if (a is ReferencedScalarValue referenced)
            {
                if (TryReferencedNumber(referenced, out double value, out var refError))
                {
                    if (!double.IsFinite(value) || value < 0 || value > long.MaxValue) return ErrorValue.Num;
                    result = GcdCalc(result, (long)value);
                }
                else if (refError is not null) return refError;
                continue;
            }
            double d = ToNumber(a);
            if (!double.IsFinite(d) || d < 0 || d > long.MaxValue) return ErrorValue.Num;
            long n = (long)d;
            result = GcdCalc(result, n);
        }
        return new NumberValue(result);
    }

    private static long GcdCalc(long a, long b)
    {
        while (b != 0) { long t = b; b = a % b; a = t; }
        return a;
    }

    private static ScalarValue Lcm(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        // Excel coerces all arguments before checking the numeric domain. A zero
        // makes the result zero only after later errors and invalid values are checked.
        var numbers = new List<double>(args.Count);
        foreach (var a in args)
        {
            if (a is ErrorValue e) return e;
            if (a is ReferencedScalarValue referenced)
            {
                if (TryReferencedNumber(referenced, out double value, out var refError))
                    numbers.Add(value);
                else if (refError is not null) return refError;
                else if (referenced.Value is BoolValue) return ErrorValue.Value;
                else if (referenced.Value is TextValue) numbers.Add(ToNumber(referenced.Value));
                continue;
            }
            if (a is BoolValue) return ErrorValue.Value;
            numbers.Add(ToNumber(a));
        }

        if (numbers.Count == 0) return ErrorValue.Value;
        long result = 1;
        foreach (double d in numbers)
        {
            if (!double.IsFinite(d) || d < 0 || d > long.MaxValue) return ErrorValue.Num;
            long n = (long)d;
            if (n == 0 || result == 0) { result = 0; continue; }
            long g = GcdCalc(result, n);
            // Check overflow before multiplying
            if (result / g > long.MaxValue / n) return ErrorValue.Num;
            result = result / g * n;
        }
        return new NumberValue(result);
    }
}
