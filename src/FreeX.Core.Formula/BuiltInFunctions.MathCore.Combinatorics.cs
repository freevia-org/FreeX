using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    private static ScalarValue Fact(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapUnaryTextRange(range, FactScalar);
        return FactScalar(args[0]);
    }

    private static ScalarValue FactScalar(ScalarValue value)
    {
        var n = ToNumber(value);
        // Check the double before converting to int. Large finite values can overflow
        // the conversion and otherwise fall through the loop as if they were zero.
        if (!double.IsFinite(n) || n < 0 || n >= 171) return ErrorValue.Num;
        int ni = (int)Math.Truncate(n);
        double result = 1;
        for (int i = 2; i <= ni; i++) result *= i;
        return new NumberValue(result);
    }

    private static ScalarValue FactDouble(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapUnaryTextRange(range, FactDoubleScalar);
        return FactDoubleScalar(args[0]);
    }

    private static ScalarValue FactDoubleScalar(ScalarValue value)
    {
        var raw = ToNumber(value);
        if (!double.IsFinite(raw) || raw > int.MaxValue) return ErrorValue.Num;
        // Measured against Excel: FACTDOUBLE(-1) and FACTDOUBLE(-0.5) are 1 (the argument is floored, and -1 is
        // the lowest accepted value); FACTDOUBLE(-1.5) and below are #NUM!.
        var floored = Math.Floor(raw);
        if (floored < -1) return ErrorValue.Num;
        if (floored < 0) return new NumberValue(1);
        var n = (int)floored;
        double result = 1;
        for (var i = n; i > 1; i -= 2)
        {
            result *= i;
            if (!double.IsFinite(result)) return ErrorValue.Num;
        }

        return new NumberValue(result);
    }


    private static ScalarValue Combin(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        return MapBinaryMathArgs(args[0], args[1], CombinScalar);
    }

    private static ScalarValue CombinScalar(ScalarValue numberValue, ScalarValue chosenValue)
    {
        double dn = ToNumber(numberValue); double dk = ToNumber(chosenValue);
        if (!double.IsFinite(dn) || !double.IsFinite(dk)) return ErrorValue.Num;
        if (dn < 0 || dk < 0) return ErrorValue.Num;
        dn = Math.Truncate(dn); dk = Math.Truncate(dk);
        if (dn >= int.MaxValue) return ErrorValue.Num; // measured: COMBIN(2147483647,1) is #NUM!
        if (dk > dn) return ErrorValue.Num;
        if (dk == 0) return new NumberValue(1);
        if (dk == 1) return new NumberValue(dn);
        if (dn > int.MaxValue || dk > int.MaxValue) return ErrorValue.Num;
        return CombinPositiveIntegers((int)dn, (int)dk);
    }

    private static ScalarValue Combina(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        return MapBinaryMathArgs(args[0], args[1], CombinaScalar);
    }

    private static ScalarValue CombinaScalar(ScalarValue numberValue, ScalarValue chosenValue)
    {
        double dn = ToNumber(numberValue); double dk = ToNumber(chosenValue);
        if (!double.IsFinite(dn) || !double.IsFinite(dk)) return ErrorValue.Num;
        if (dn < 0 || dk < 0) return ErrorValue.Num;
        dn = Math.Truncate(dn); dk = Math.Truncate(dk);
        if (dn >= int.MaxValue) return ErrorValue.Num; // measured: COMBINA(1E+10,1) is #NUM!
        if (dn == 0 && dk > 0) return ErrorValue.Num;
        if (dk == 0) return new NumberValue(1);
        // Excel requires the equivalent COMBIN(n + k - 1, k) population
        // to be below Int32.MaxValue, even when the result would be small.
        if (dn + dk - 1 >= int.MaxValue) return ErrorValue.Num;
        if (dk == 1) return new NumberValue(dn);
        if (dn > int.MaxValue || dk > int.MaxValue) return ErrorValue.Num;
        int n = (int)dn;
        int k = (int)dk;
        // CombinPositiveIntegers(n+k-1, k) internally minimizes k to min(k, (n+k-1)-k) = min(k, n-1)
        // and rejects when that minimized value exceeds 1029; pre-check the same quantity so we
        // don't reject cases (e.g. large n with small k) that CombinPositiveIntegers would happily compute.
        if (Math.Min(k, n - 1) > 1029) return ErrorValue.Num;
        return CombinPositiveIntegers(n + k - 1, k);
    }

    private static ScalarValue Permut(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        return MapBinaryMathArgs(args[0], args[1], PermutScalar);
    }

    private static ScalarValue PermutScalar(ScalarValue numberValue, ScalarValue chosenValue)
    {
        double dn = ToNumber(numberValue); double dk = ToNumber(chosenValue);
        if (!double.IsFinite(dn) || !double.IsFinite(dk)) return ErrorValue.Num;
        if (dn < 0 || dk < 0) return ErrorValue.Num;
        dn = Math.Truncate(dn); dk = Math.Truncate(dk);
        if (dn >= int.MaxValue) return ErrorValue.Num; // measured: PERMUT(2147483647,k) and above is #NUM! for every k
        if (dk > dn) return ErrorValue.Num;
        if (dk == 0) return new NumberValue(1);
        if (dk == 1) return new NumberValue(dn);
        if (dn > int.MaxValue || dk > int.MaxValue) return ErrorValue.Num;
        // Even the smallest possible nPk is at least k!. Beyond 170 it
        // overflows, and looping over a large requested k can stall calculation.
        if (dk > 170) return ErrorValue.Num;
        int n = (int)dn; int k = (int)dk;
        double result = 1;
        for (int i = 0; i < k; i++)
        {
            result *= (n - i);
            if (!double.IsFinite(result)) return ErrorValue.Num;
        }
        return NumberResult(result);
    }

    private static ScalarValue PermutationA(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args[1] is ErrorValue e1) return e1;
        return MapBinaryMathArgs(args[0], args[1], PermutationAScalar);
    }

    private static ScalarValue PermutationAScalar(ScalarValue numberValue, ScalarValue chosenValue)
    {
        double dn = ToNumber(numberValue); double dk = ToNumber(chosenValue);
        if (!double.IsFinite(dn) || !double.IsFinite(dk)) return ErrorValue.Num;
        if (dn < 0 || dk < 0) return ErrorValue.Num;
        dn = Math.Truncate(dn); dk = Math.Truncate(dk);
        // Excel rejects either argument at Int32.MaxValue before handling
        // zero/one cases, even when the mathematical result is representable.
        if (dn >= int.MaxValue || dk >= int.MaxValue) return ErrorValue.Num;
        if (dn == 0 && dk > 0) return new NumberValue(0); // measured: PERMUTATIONA(0,3) is 0
        if (dk == 0) return new NumberValue(1);
        if (dk == 1) return new NumberValue(dn);
        int n = (int)dn;
        int k = (int)dk;
        return NumberResult(Math.Pow(n, k));
    }

    private static ScalarValue CombinPositiveIntegers(int n, int k)
    {
        if (n < 0 || k < 0 || k > n) return ErrorValue.Num;
        if (k > n - k) k = n - k;
        if (k > 1029) return ErrorValue.Num;
        double result = 1;
        for (int i = 0; i < k; i++)
            result = result * (n - i) / (i + 1);
        return NumberResult(Math.Round(result));
    }
}
