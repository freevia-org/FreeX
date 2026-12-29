using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    private static ScalarValue PercentileInc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        // An omitted (empty) first argument counts as the number 0.
        var rv = args[0] is RangeValue range
            ? range
            : new RangeValue(new ScalarValue[1, 1] { { args[0] is BlankValue ? new NumberValue(0) : args[0] } });
        if (args[1] is ErrorValue e) return e;
        if (args[1] is RangeValue kRange) return MapUnaryTextRange(kRange, kValue => PercentileIncScalar(rv, kValue));
        return PercentileIncScalar(rv, args[1]);
    }

    private static ScalarValue PercentileIncScalar(RangeValue rv, ScalarValue kValue)
    {
        double k = ToNumber(kValue);
        if (!double.IsFinite(k)) return ErrorValue.Num;
        if (k < 0 || k > 1) return ErrorValue.Num;
        var (nums, err) = CollectRangeNumbers(rv);
        if (err is not null) return err;
        var sorted = nums!;
        sorted.Sort();
        if (sorted.Count == 0) return ErrorValue.Num;
        double rank = k * (sorted.Count - 1);
        int lo = (int)rank;
        if (lo >= sorted.Count - 1) return NumberResult(sorted[^1]);
        return NumberResult(InterpolatePercentile(sorted[lo], sorted[lo + 1], rank - lo));
    }

    private static ScalarValue PercentileExc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        var rv = args[0] is RangeValue range
            ? range
            : SingleCellArray(args[0]);
        if (args[1] is ErrorValue e) return e;
        if (args[1] is RangeValue kRange) return MapUnaryTextRange(kRange, kValue => PercentileExcScalar(rv, kValue));
        return PercentileExcScalar(rv, args[1]);
    }

    private static ScalarValue PercentileExcScalar(RangeValue rv, ScalarValue kValue)
    {
        double k = ToNumber(kValue);
        if (!double.IsFinite(k)) return ErrorValue.Num;
        if (k <= 0 || k >= 1) return ErrorValue.Num;
        var (nums, err) = CollectRangeNumbers(rv);
        if (err is not null) return err;
        var sorted = nums!;
        sorted.Sort();
        int n = sorted.Count;
        if (n == 0) return ErrorValue.Num;
        double rank = k * (n + 1) - 1;
        if (rank < 0 || rank > n - 1) return ErrorValue.Num;
        int lo = (int)rank;
        if (lo >= n - 1) return NumberResult(sorted[n - 1]);
        return NumberResult(InterpolatePercentile(sorted[lo], sorted[lo + 1], rank - lo));
    }

    private static ScalarValue QuartileInc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        var rv = args[0] is RangeValue range
            ? range
            : new RangeValue(new ScalarValue[1, 1] { { args[0] } });
        if (args[1] is ErrorValue e) return e;
        if (args[1] is RangeValue quartRange) return MapUnaryTextRange(quartRange, quartValue => QuartileIncScalar(rv, quartValue));
        return QuartileIncScalar(rv, args[1]);
    }

    private static ScalarValue QuartileIncScalar(RangeValue rv, ScalarValue quartValue)
    {
        double rawQuart = ToNumber(quartValue);
        var (nums, err) = CollectRangeNumbers(rv);
        if (err is not null) return err;
        // Excel checks sample errors after coercing the selector, but before
        // validating its domain. Negative fractions fail before truncation.
        if (!double.IsFinite(rawQuart) || rawQuart < 0 || rawQuart >= 5) return ErrorValue.Num;
        int quart = (int)rawQuart;
        var sorted = nums!;
        sorted.Sort();
        if (sorted.Count == 0) return ErrorValue.Num;
        if (quart == 0) return NumberResult(sorted[0]);
        if (quart == 4) return NumberResult(sorted[^1]);
        double rank = (quart / 4.0) * (sorted.Count - 1);
        int lo = (int)rank;
        if (lo >= sorted.Count - 1) return NumberResult(sorted[^1]);
        return NumberResult(InterpolatePercentile(sorted[lo], sorted[lo + 1], rank - lo));
    }

    private static double InterpolatePercentile(double lower, double upper, double fraction)
    {
        if (fraction == 0) return lower;
        var difference = upper - lower;
        // Opposite-sign endpoints can overflow the difference even when the result is finite.
        return double.IsFinite(difference)
            ? lower + fraction * difference
            : (1 - fraction) * lower + fraction * upper;
    }

    private static double PercentileIntervalFraction(double lower, double upper, double value)
    {
        if (upper <= lower) return 0;
        var difference = upper - lower;
        return double.IsFinite(difference)
            ? (value - lower) / difference
            : (value / 2 - lower / 2) / (upper / 2 - lower / 2);
    }

    private static ScalarValue QuartileExc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        var rv = args[0] is RangeValue range
            ? range
            : SingleCellArray(args[0]);
        if (args[1] is ErrorValue e) return e;
        if (args[1] is RangeValue quartRange) return MapUnaryTextRange(quartRange, quartValue => QuartileExcScalar(rv, quartValue));
        return QuartileExcScalar(rv, args[1]);
    }

    private static ScalarValue QuartileExcScalar(RangeValue rv, ScalarValue quartValue)
    {
        double rawQuart = ToNumber(quartValue);
        if (!double.IsFinite(rawQuart) || rawQuart < 1 || rawQuart >= 4)
        {
            var (_, err) = CollectRangeNumbers(rv);
            return err ?? ErrorValue.Num;
        }
        int quart = (int)rawQuart;
        return PercentileExcScalar(rv, new NumberValue(quart / 4.0));
    }

    private static ScalarValue Trimmean(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        var rv = args[0] is RangeValue range
            ? range
            : new RangeValue(new ScalarValue[1, 1] { { args[0] } });
        if (args[1] is ErrorValue e) return e;
        if (args[1] is RangeValue percentRange) return MapUnaryTextRange(percentRange, percentValue => TrimmeanScalar(rv, percentValue));
        return TrimmeanScalar(rv, args[1]);
    }

    private static ScalarValue TrimmeanScalar(RangeValue rv, ScalarValue percentValue)
    {
        // ToNumber throws #VALUE! for a non-numeric percent (e.g. unparseable text); that
        // exception is caught by the evaluator's function-call dispatch and surfaces as
        // ErrorValue.Value, matching Excel's #VALUE! for a non-numeric percent argument.
        double percent = ToNumber(percentValue);
        if (percent < 0 || percent >= 1) return ErrorValue.Num;

        var (nums, err) = CollectRangeNumbers(rv);
        if (err is not null) return err;
        var sorted = nums!;
        if (sorted.Count == 0) return ErrorValue.Num;
        sorted.Sort();

        int trim = (int)Math.Floor(sorted.Count * percent / 2.0);
        int remaining = sorted.Count - (2 * trim);
        if (remaining <= 0) return ErrorValue.Num;

        double sum = 0;
        for (int i = trim; i < sorted.Count - trim; i++)
            sum += sorted[i];
        return NumberResult(sum / remaining);
    }

    private static ScalarValue Geomean(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        var (nums, err) = CollectNumbers(args);
        if (err is not null) return err;
        if (nums!.Count == 0) return ErrorValue.Num;

        var logSum = 0.0;
        foreach (var value in nums)
        {
            if (value <= 0) return ErrorValue.Num;
            logSum += Math.Log(value);
        }
        return NumberResult(Math.Exp(logSum / nums.Count));
    }

    private static ScalarValue Harmean(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        var (nums, err) = CollectNumbers(args);
        if (err is not null) return err;
        if (nums!.Count == 0) return ErrorValue.NA; // measured: no numbers at all is #N/A

        double recSum = 0;
        foreach (var value in nums)
        {
            if (value <= 0) return ErrorValue.Num;
            recSum += 1.0 / value;
        }
        return NumberResult(nums.Count / recSum);
    }

    private static ScalarValue Avedev(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        var (nums, err) = CollectNumbers(args);
        if (err is not null) return err;
        if (nums!.Count == 0) return ErrorValue.Num; // measured: AVEDEV of no numbers is #NUM!
        double mean = nums.Average();
        return NumberResult(nums.Average(x => Math.Abs(x - mean)));
    }

    private static ScalarValue ModeSngl(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        var (nums, err) = CollectModeNumbers(args);
        if (err is not null) return err;

        var freq = new Dictionary<double, int>();
        var order = new List<double>();
        foreach (var value in nums!)
        {
            if (!freq.ContainsKey(value)) order.Add(value);
            freq[value] = freq.GetValueOrDefault(value) + 1;
        }

        if (freq.Count == 0) return ErrorValue.NA;
        int maxFreq = freq.Values.Max();
        if (maxFreq < 2) return ErrorValue.NA;
        foreach (var key in order)
            if (freq[key] == maxFreq) return NumberResult(key);
        return ErrorValue.NA;
    }

    // MODE also ignores text and logical values supplied directly. Other statistical
    // aggregates coerce them, so keep this policy local to the MODE family.
    private static (List<double>? Nums, ErrorValue? Error) CollectModeNumbers(IReadOnlyList<ScalarValue> args) =>
        CollectNumbers(args.Where(arg => arg is not (BoolValue or TextValue or DirectTextLiteralValue)).ToArray());

    private static ScalarValue PercentrankInc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        var rv = args[0] is RangeValue range
            ? range
            : SingleCellArray(args[0]);
        if (args[1] is ErrorValue e) return e;
        if (args.Count > 2 && args[2] is ErrorValue e2) return e2;
        // Only an absent argument uses the default. A supplied blank cell
        // coerces to zero, which is outside the significance domain.
        var sigArg = args.Count > 2 ? args[2] : new NumberValue(3);
        return MapBinaryMathArgs(args[1], sigArg, (xValue, sigValue) => PercentrankIncScalar(rv, xValue, sigValue));
    }

    private static ScalarValue PercentrankIncScalar(RangeValue rv, ScalarValue xValue, ScalarValue sigValue)
    {
        double x = ToNumber(xValue);
        if (!double.IsFinite(x)) return ErrorValue.Num;
        double rawSig = ToNumber(sigValue);
        if (!double.IsFinite(rawSig)) return ErrorValue.Num;
        int sig = rawSig > int.MaxValue ? int.MaxValue : (int)rawSig;
        if (sig < 1) return ErrorValue.Num;
        var (nums, err) = CollectRangeNumbers(rv);
        if (err is not null) return err;
        var sorted = nums!;
        sorted.Sort();
        int n = sorted.Count;
        if (n == 0) return ErrorValue.Num;
        if (x < sorted[0] || x > sorted[^1]) return ErrorValue.NA;
        double factor = Math.Pow(10, sig);
        if (!double.IsFinite(factor)) return ErrorValue.DivByZero;

        int below = sorted.Count(v => v < x);
        int equal = sorted.Count(v => v == x);
        double pctRank;
        if (equal > 0)
        {
            pctRank = n == 1 ? 1.0 : (double)below / (n - 1);
        }
        else
        {
            // Excel interpolates between adjacent values when x is not in the array
            // but lies between sorted[0] and sorted[^1]. Find the largest index where
            // sorted[i] < x, then interpolate the rank between i and i+1.
            int lo = below - 1;
            if (lo < 0 || lo >= n - 1) return ErrorValue.NA;
            double lower = sorted[lo];
            double upper = sorted[lo + 1];
            double frac = PercentileIntervalFraction(lower, upper, x);
            pctRank = ((double)lo + frac) / (n - 1);
        }

        return NumberResult(Math.Floor(pctRank * factor) / factor);
    }

    private static ScalarValue PercentrankExc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        var rv = args[0] is RangeValue range
            ? range
            : SingleCellArray(args[0]);
        if (args[1] is ErrorValue e) return e;
        if (args.Count > 2 && args[2] is ErrorValue e2) return e2;
        var sigArg = args.Count > 2 ? args[2] : new NumberValue(3);
        return MapBinaryMathArgs(args[1], sigArg, (xValue, sigValue) => PercentrankExcScalar(rv, xValue, sigValue));
    }

    private static ScalarValue PercentrankExcScalar(RangeValue rv, ScalarValue xValue, ScalarValue sigValue)
    {
        double x = ToNumber(xValue);
        if (!double.IsFinite(x)) return ErrorValue.Num;
        double rawSig = ToNumber(sigValue);
        if (!double.IsFinite(rawSig)) return ErrorValue.Num;
        int sig = rawSig > int.MaxValue ? int.MaxValue : (int)rawSig;
        var (nums, err) = CollectRangeNumbers(rv);
        // Excel returns 1 for a matching singleton before validating significance.
        // Preserve the usual #NUM! for invalid significance in every other case.
        if (sig < 1)
            return err is null && nums!.Count == 1 && nums[0] == x
                ? new NumberValue(1)
                : ErrorValue.Num;
        if (err is not null) return err;
        var sorted = nums!;
        sorted.Sort();
        int n = sorted.Count;
        if (n == 0) return ErrorValue.Num;
        if (x < sorted[0] || x > sorted[^1]) return ErrorValue.NA;
        double factor = Math.Pow(10, sig);
        if (!double.IsFinite(factor)) return ErrorValue.DivByZero;

        // Excel returns 1 for a matching singleton, even for the exclusive variant.
        if (n == 1) return new NumberValue(1);

        int below = sorted.Count(v => v < x);
        int equal = sorted.Count(v => v == x);
        double pctRank;
        if (equal > 0)
        {
            pctRank = (below + 1.0) / (n + 1.0);
        }
        else
        {
            int lo = below - 1;
            if (lo < 0 || lo >= n - 1) return ErrorValue.NA;
            double lower = sorted[lo];
            double upper = sorted[lo + 1];
            double frac = PercentileIntervalFraction(lower, upper, x);
            pctRank = (lo + 1.0 + frac) / (n + 1.0);
        }

        return NumberResult(Math.Floor(pctRank * factor) / factor);
    }
}
