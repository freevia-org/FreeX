namespace FreeX.Core.Calc.AnalysisToolPak;

public static partial class AnalysisToolPakEngine
{
    public static AnalysisToolResult Correlation(AnalysisRangeData input, MatrixOptions options) =>
        Matrix(input, options, AnalysisStatistics.Correlation, diagonal: _ => 1);

    public static AnalysisToolResult Covariance(AnalysisRangeData input, MatrixOptions options) =>
        Matrix(input, options, AnalysisStatistics.PopulationCovariance, diagonal: AnalysisStatistics.PopulationVariance);

    private static AnalysisToolResult Matrix(
        AnalysisRangeData input,
        MatrixOptions options,
        Func<IReadOnlyList<double>, IReadOnlyList<double>, double> pair,
        Func<IReadOnlyList<double>, double> diagonal) => Run(() =>
    {
        var count = input.SeriesCount(options.Grouping);
        var names = new string[count];
        var data = new double[count][];
        for (var s = 0; s < count; s++)
        {
            var series = input.GetSeries(s, options.Grouping, options.Labels);
            names[s] = SeriesName(series, options.Grouping, s, spaced: true);
            data[s] = AnalysisStatistics.DenseNumbers(series.Cells);
            Require(data[s].Length > 0, "Input range must contain numbers.");
        }

        var grid = new AnalysisOutputGrid();
        grid.Reserve(1, 1);
        for (var i = 0; i < count; i++)
        {
            grid.Text(0, 1 + i, names[i]);
            grid.Text(1 + i, 0, names[i]);
            for (var j = 0; j <= i; j++)
                Value(grid, 1 + i, 1 + j, i == j ? diagonal(data[i]) : pair(data[i], data[j]));
        }

        return AnalysisToolResult.Ok(grid);
    });

    public static AnalysisToolResult TTestPaired(AnalysisRangeData variable1, AnalysisRangeData variable2, TwoSampleTestOptions options) => Run(() =>
    {
        ValidateAlpha(options.Alpha);
        var (n1, x) = TwoSampleVariable(variable1, options.Labels, "Variable 1", dense: true);
        var (n2, y) = TwoSampleVariable(variable2, options.Labels, "Variable 2", dense: true);
        Require(x.Length == y.Length, "Input ranges must have the same number of data points.");
        Require(x.Length >= 2, "Each input range must contain at least two numbers.");
        var d = x.Zip(y, (a, b) => a - b).ToArray();
        var n = d.Length;
        var df = n - 1;
        var t = (AnalysisStatistics.Mean(d) - options.HypothesizedMeanDifference) / Math.Sqrt(AnalysisStatistics.SampleVariance(d) / n);

        var grid = TwoSampleHeader("t-Test: Paired Two Sample for Means", n1, n2);
        var r = TwoSampleStats(grid, x, y, "Variance", AnalysisStatistics.SampleVariance(x), AnalysisStatistics.SampleVariance(y));
        Line(grid, r++, "Pearson Correlation", AnalysisStatistics.Correlation(x, y));
        Line(grid, r++, "Hypothesized Mean Difference", options.HypothesizedMeanDifference);
        Line(grid, r++, "df", df);
        WriteTTail(grid, r, t, df, options.Alpha);
        return AnalysisToolResult.Ok(grid);
    });

    public static AnalysisToolResult TTestEqualVariances(AnalysisRangeData variable1, AnalysisRangeData variable2, TwoSampleTestOptions options) => Run(() =>
    {
        ValidateAlpha(options.Alpha);
        var (n1, x) = TwoSampleVariable(variable1, options.Labels, "Variable 1", dense: false);
        var (n2, y) = TwoSampleVariable(variable2, options.Labels, "Variable 2", dense: false);
        Require(x.Length >= 1 && y.Length >= 1 && x.Length + y.Length > 2, "Input ranges must contain enough numbers.");
        var v1 = AnalysisStatistics.SampleVariance(x);
        var v2 = AnalysisStatistics.SampleVariance(y);
        var df = x.Length + y.Length - 2;
        var pooled = (AnalysisStatistics.SumSquaredDeviations(x) + AnalysisStatistics.SumSquaredDeviations(y)) / df;
        var t = (AnalysisStatistics.Mean(x) - AnalysisStatistics.Mean(y) - options.HypothesizedMeanDifference)
            / Math.Sqrt(pooled * (1.0 / x.Length + 1.0 / y.Length));

        var grid = TwoSampleHeader("t-Test: Two-Sample Assuming Equal Variances", n1, n2);
        var r = TwoSampleStats(grid, x, y, "Variance", v1, v2);
        Line(grid, r++, "Pooled Variance", pooled);
        Line(grid, r++, "Hypothesized Mean Difference", options.HypothesizedMeanDifference);
        Line(grid, r++, "df", df);
        WriteTTail(grid, r, t, df, options.Alpha);
        return AnalysisToolResult.Ok(grid);
    });

    public static AnalysisToolResult TTestUnequalVariances(AnalysisRangeData variable1, AnalysisRangeData variable2, TwoSampleTestOptions options) => Run(() =>
    {
        ValidateAlpha(options.Alpha);
        var (n1, x) = TwoSampleVariable(variable1, options.Labels, "Variable 1", dense: false);
        var (n2, y) = TwoSampleVariable(variable2, options.Labels, "Variable 2", dense: false);
        Require(x.Length >= 2 && y.Length >= 2, "Each input range must contain at least two numbers.");
        var v1 = AnalysisStatistics.SampleVariance(x);
        var v2 = AnalysisStatistics.SampleVariance(y);
        var a = v1 / x.Length;
        var b = v2 / y.Length;
        // The ToolPak rounds Welch's degrees of freedom to the nearest integer (T.TEST does not).
        var welch = (a + b) * (a + b) / (a * a / (x.Length - 1) + b * b / (y.Length - 1));
        var df = (int)Math.Round(welch, MidpointRounding.AwayFromZero);
        var t = (AnalysisStatistics.Mean(x) - AnalysisStatistics.Mean(y) - options.HypothesizedMeanDifference) / Math.Sqrt(a + b);

        var grid = TwoSampleHeader("t-Test: Two-Sample Assuming Unequal Variances", n1, n2);
        var r = TwoSampleStats(grid, x, y, "Variance", v1, v2);
        Line(grid, r++, "Hypothesized Mean Difference", options.HypothesizedMeanDifference);
        Line(grid, r++, "df", df);
        WriteTTail(grid, r, t, df, options.Alpha);
        return AnalysisToolResult.Ok(grid);
    });

    public static AnalysisToolResult FTest(AnalysisRangeData variable1, AnalysisRangeData variable2, TwoSampleTestOptions options) => Run(() =>
    {
        ValidateAlpha(options.Alpha);
        var (n1, x) = TwoSampleVariable(variable1, options.Labels, "Variable 1", dense: false);
        var (n2, y) = TwoSampleVariable(variable2, options.Labels, "Variable 2", dense: false);
        Require(x.Length >= 2 && y.Length >= 2, "Each input range must contain at least two numbers.");
        var v1 = AnalysisStatistics.SampleVariance(x);
        var v2 = AnalysisStatistics.SampleVariance(y);
        var df1 = x.Length - 1;
        var df2 = y.Length - 1;
        var f = v1 / v2;

        var grid = TwoSampleHeader("F-Test Two-Sample for Variances", n1, n2);
        var r = TwoSampleStats(grid, x, y, "Variance", v1, v2);
        grid.Text(r, 0, "df");
        grid.Number(r, 1, df1);
        grid.Number(r++, 2, df2);
        Line(grid, r++, "F", f);
        // Excel tests the tail the statistic falls in: below 1 the lower tail, otherwise the upper.
        if (f < 1)
        {
            Line(grid, r++, "P(F<=f) one-tail", AnalysisStatistics.FCdf(f, df1, df2));
            Line(grid, r, "F Critical one-tail", AnalysisStatistics.FInv(options.Alpha, df1, df2));
        }
        else
        {
            Line(grid, r++, "P(F<=f) one-tail", AnalysisStatistics.FDistRight(f, df1, df2));
            Line(grid, r, "F Critical one-tail", AnalysisStatistics.FCritRight(options.Alpha, df1, df2));
        }

        return AnalysisToolResult.Ok(grid);
    });

    public static AnalysisToolResult ZTest(AnalysisRangeData variable1, AnalysisRangeData variable2, TwoSampleTestOptions options) => Run(() =>
    {
        ValidateAlpha(options.Alpha);
        Require(options.Variable1Variance > 0 && options.Variable2Variance > 0, "Variable 1 and Variable 2 variances must be greater than zero.");
        var (n1, x) = TwoSampleVariable(variable1, options.Labels, "Variable 1", dense: false);
        var (n2, y) = TwoSampleVariable(variable2, options.Labels, "Variable 2", dense: false);
        Require(x.Length >= 1 && y.Length >= 1, "Each input range must contain at least one number.");
        var z = (AnalysisStatistics.Mean(x) - AnalysisStatistics.Mean(y) - options.HypothesizedMeanDifference)
            / Math.Sqrt(options.Variable1Variance / x.Length + options.Variable2Variance / y.Length);

        var grid = TwoSampleHeader("z-Test: Two Sample for Means", n1, n2);
        var r = TwoSampleStats(grid, x, y, "Known Variance", options.Variable1Variance, options.Variable2Variance);
        Line(grid, r++, "Hypothesized Mean Difference", options.HypothesizedMeanDifference);
        Line(grid, r++, "z", z);
        var oneTail = 1 - AnalysisStatistics.NormCdf(Math.Abs(z));
        Line(grid, r++, "P(Z<=z) one-tail", oneTail);
        Line(grid, r++, "z Critical one-tail", AnalysisStatistics.NormInv(1 - options.Alpha));
        Line(grid, r++, "P(Z<=z) two-tail", 2 * oneTail);
        Line(grid, r, "z Critical two-tail", AnalysisStatistics.NormInv(1 - options.Alpha / 2));
        return AnalysisToolResult.Ok(grid);
    });

    private static (string Name, double[] Data) TwoSampleVariable(AnalysisRangeData range, bool labels, string fallback, bool dense)
    {
        Require(range.RowCount == 1 || range.ColumnCount == 1, "Input range must be a single row or column.");
        var series = range.GetSeries(0, range.ColumnCount == 1 ? AnalysisGrouping.Columns : AnalysisGrouping.Rows, labels);
        var data = dense ? AnalysisStatistics.DenseNumbers(series.Cells) : AnalysisStatistics.Numbers(series.Cells);
        return (series.Label ?? fallback, data);
    }

    private static AnalysisOutputGrid TwoSampleHeader(string title, string name1, string name2)
    {
        var grid = new AnalysisOutputGrid();
        grid.Text(0, 0, title);
        grid.Text(2, 1, name1);
        grid.Text(2, 2, name2);
        return grid;
    }

    private static int TwoSampleStats(AnalysisOutputGrid grid, double[] x, double[] y, string varianceLabel, double v1, double v2)
    {
        var r = 3;
        grid.Text(r, 0, "Mean");
        Value(grid, r, 1, AnalysisStatistics.Mean(x));
        Value(grid, r++, 2, AnalysisStatistics.Mean(y));
        grid.Text(r, 0, varianceLabel);
        Value(grid, r, 1, v1);
        Value(grid, r++, 2, v2);
        grid.Text(r, 0, "Observations");
        grid.Number(r, 1, x.Length);
        grid.Number(r++, 2, y.Length);
        return r;
    }

    private static void Line(AnalysisOutputGrid grid, int row, string label, double value)
    {
        grid.Text(row, 0, label);
        Value(grid, row, 1, value);
    }

    private static void WriteTTail(AnalysisOutputGrid grid, int r, double t, int df, double alpha)
    {
        var oneTail = AnalysisStatistics.TDistRight(Math.Abs(t), df);
        Line(grid, r++, "t Stat", t);
        Line(grid, r++, "P(T<=t) one-tail", oneTail);
        Line(grid, r++, "t Critical one-tail", AnalysisStatistics.TInv(1 - alpha, df));
        Line(grid, r++, "P(T<=t) two-tail", 2 * oneTail);
        Line(grid, r, "t Critical two-tail", AnalysisStatistics.TInv(1 - alpha / 2, df));
    }
}
