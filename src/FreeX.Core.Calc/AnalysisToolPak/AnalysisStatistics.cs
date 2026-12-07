using System.Globalization;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.AnalysisToolPak;

internal static class AnalysisText
{
    public static string Display(ScalarValue value) => value switch
    {
        TextValue t => t.Value,
        NumberValue n => n.Value.ToString("G15", CultureInfo.InvariantCulture),
        DateTimeValue d => d.Value.ToString("G15", CultureInfo.InvariantCulture),
        BoolValue b => b.Value ? "TRUE" : "FALSE",
        ErrorValue e => e.Code,
        _ => string.Empty,
    };

    public static string Number(double value) => value.ToString("G15", CultureInfo.InvariantCulture);

    /// <summary>Excel's "95.0%" style label suffix for a confidence level.</summary>
    public static string Percent1(double percent) => percent.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    public static string Percent0(double percent) => percent.ToString("0.##########", CultureInfo.InvariantCulture) + "%";
}

internal sealed class AnalysisInputException(string message) : Exception(message);

internal static class AnalysisStatistics
{
    public const string NonNumericMessage = "Input range contains non-numeric data.";

    public static bool TryNumber(ScalarValue value, out double number)
    {
        switch (value)
        {
            case NumberValue n:
                number = n.Value;
                return true;
            case DateTimeValue d:
                number = d.Value;
                return true;
            default:
                number = 0;
                return false;
        }
    }

    /// <summary>Numeric cells of a series, skipping blanks; any other content is an input error.</summary>
    public static double[] Numbers(IEnumerable<ScalarValue> cells)
    {
        var list = new List<double>();
        foreach (var cell in cells)
        {
            if (cell is BlankValue)
                continue;
            if (!TryNumber(cell, out var n))
                throw new AnalysisInputException(NonNumericMessage);
            list.Add(n);
        }

        return [.. list];
    }

    /// <summary>Numeric cells of a series where every cell must hold a number (no gaps allowed).</summary>
    public static double[] DenseNumbers(IEnumerable<ScalarValue> cells)
    {
        var list = new List<double>();
        foreach (var cell in cells)
        {
            if (!TryNumber(cell, out var n))
                throw new AnalysisInputException(NonNumericMessage);
            list.Add(n);
        }

        return [.. list];
    }

    public static double Sum(IReadOnlyList<double> x)
    {
        var s = 0.0;
        foreach (var v in x) s += v;
        return s;
    }

    public static double Mean(IReadOnlyList<double> x) => x.Count == 0 ? double.NaN : Sum(x) / x.Count;

    public static double SumSquaredDeviations(IReadOnlyList<double> x)
    {
        var m = Mean(x);
        var s = 0.0;
        foreach (var v in x) s += (v - m) * (v - m);
        return s;
    }

    public static double SampleVariance(IReadOnlyList<double> x) =>
        x.Count < 2 ? double.NaN : SumSquaredDeviations(x) / (x.Count - 1);

    public static double PopulationVariance(IReadOnlyList<double> x) =>
        x.Count < 1 ? double.NaN : SumSquaredDeviations(x) / x.Count;

    public static double Median(IReadOnlyList<double> x)
    {
        if (x.Count == 0) return double.NaN;
        var sorted = x.OrderBy(v => v).ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    /// <summary>MODE.SNGL: the first value (in data order) among those repeated most often; null when nothing repeats.</summary>
    public static double? Mode(IReadOnlyList<double> x)
    {
        var counts = new Dictionary<double, int>();
        foreach (var v in x)
            counts[v] = counts.TryGetValue(v, out var c) ? c + 1 : 1;
        var best = 1;
        double? mode = null;
        foreach (var v in x)
        {
            if (counts[v] > best)
            {
                best = counts[v];
                mode = v;
            }
        }

        return mode;
    }

    /// <summary>KURT: sample excess kurtosis (needs 4+ values and non-zero spread).</summary>
    public static double Kurtosis(IReadOnlyList<double> x)
    {
        var n = (double)x.Count;
        if (n < 4) return double.NaN;
        var m = Mean(x);
        var s = Math.Sqrt(SampleVariance(x));
        if (s == 0) return double.NaN;
        var sum4 = x.Sum(v => Math.Pow((v - m) / s, 4));
        return n * (n + 1) / ((n - 1) * (n - 2) * (n - 3)) * sum4 - 3 * (n - 1) * (n - 1) / ((n - 2) * (n - 3));
    }

    /// <summary>SKEW: sample skewness (needs 3+ values and non-zero spread).</summary>
    public static double Skewness(IReadOnlyList<double> x)
    {
        var n = (double)x.Count;
        if (n < 3) return double.NaN;
        var m = Mean(x);
        var s = Math.Sqrt(SampleVariance(x));
        if (s == 0) return double.NaN;
        var sum3 = x.Sum(v => Math.Pow((v - m) / s, 3));
        return n / ((n - 1) * (n - 2)) * sum3;
    }

    public static double Correlation(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        var mx = Mean(x);
        var my = Mean(y);
        double sxy = 0, sxx = 0, syy = 0;
        for (var i = 0; i < x.Count; i++)
        {
            sxy += (x[i] - mx) * (y[i] - my);
            sxx += (x[i] - mx) * (x[i] - mx);
            syy += (y[i] - my) * (y[i] - my);
        }

        return sxy / Math.Sqrt(sxx * syy);
    }

    public static double PopulationCovariance(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        var mx = Mean(x);
        var my = Mean(y);
        var s = 0.0;
        for (var i = 0; i < x.Count; i++)
            s += (x[i] - mx) * (y[i] - my);
        return s / x.Count;
    }

    /// <summary>PERCENTRANK.INC(data, value) truncated to 3 significant decimals, as Excel's default.</summary>
    public static double PercentRank(IReadOnlyList<double> sortedAscending, double value)
    {
        var n = sortedAscending.Count;
        if (n <= 1) return 1;
        var below = 0;
        while (below < n && sortedAscending[below] < value) below++;
        var rank = below / (double)(n - 1);
        return Math.Floor(rank * 1000 + 1e-9) / 1000;
    }

    // Distribution wrappers: the same kernels as the worksheet functions.
    public static double TDistRight(double t, double df) => 1 - BuiltInFunctions.AnalysisMath.StudentTCdf(t, df);

    public static double TInv(double p, double df) => BuiltInFunctions.AnalysisMath.StudentTInv(p, df);

    public static double FCdf(double x, double d1, double d2) => BuiltInFunctions.AnalysisMath.FCdf(x, d1, d2);

    public static double FInv(double p, double d1, double d2) => BuiltInFunctions.AnalysisMath.FInv(p, d1, d2);

    public static double FDistRight(double f, double d1, double d2) =>
        double.IsFinite(f) && d1 > 0 && d2 > 0 ? 1 - FCdf(f, d1, d2) : double.NaN;

    public static double FCritRight(double alpha, double d1, double d2) =>
        d1 > 0 && d2 > 0 ? FInv(1 - alpha, d1, d2) : double.NaN;

    public static double NormCdf(double z) => BuiltInFunctions.AnalysisMath.NormalCdf(z);

    public static double NormInv(double p) => BuiltInFunctions.AnalysisMath.NormalInv(p);
}
