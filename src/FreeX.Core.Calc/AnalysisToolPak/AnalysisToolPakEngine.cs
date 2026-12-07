namespace FreeX.Core.Calc.AnalysisToolPak;

/// <summary>
/// Computes the output tables of Excel's Data Analysis ToolPak tools. Each tool returns the
/// cells to write, laid out as Excel lays them out (titles, labels, blank separator rows), plus
/// any charts the tool's "Chart Output"/plot options ask for.
/// </summary>
public static partial class AnalysisToolPakEngine
{
    public const string PercentFormat = "0.00%";

    private static AnalysisToolResult Run(Func<AnalysisToolResult> body)
    {
        try
        {
            return body();
        }
        catch (AnalysisInputException ex)
        {
            return AnalysisToolResult.Fail(ex.Message);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new AnalysisInputException(message);
    }

    private static void ValidateAlpha(double alpha) =>
        Require(alpha > 0 && alpha < 1, "Alpha must be greater than 0 and less than 1.");

    private static string SeriesName(AnalysisSeries series, AnalysisGrouping grouping, int index, bool spaced) =>
        series.Label ?? (grouping == AnalysisGrouping.Columns ? "Column" : "Row") + (spaced ? " " : string.Empty) + (index + 1);

    /// <summary>Writes a value, or the error Excel shows when the statistic is undefined.</summary>
    private static void Value(AnalysisOutputGrid grid, int row, int col, double value, string? format = null)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            grid.Error(row, col, "#DIV/0!");
        else
            grid.Number(row, col, value, format);
    }

    // ---------------------------------------------------------------- Descriptive Statistics

    public static AnalysisToolResult DescriptiveStatistics(AnalysisRangeData input, DescriptiveStatisticsOptions options) => Run(() =>
    {
        Require(options.SummaryStatistics || options.ConfidenceLevelPercent is not null || options.KthLargest is not null || options.KthSmallest is not null,
            "Please select at least one of: Summary statistics, Confidence Level for Mean, Kth Largest, Kth Smallest.");
        if (options.ConfidenceLevelPercent is { } level)
            Require(level > 0 && level < 100, "Confidence level must be greater than 0 and less than 100.");

        var grid = new AnalysisOutputGrid();
        var seriesCount = input.SeriesCount(options.Grouping);
        for (var s = 0; s < seriesCount; s++)
        {
            var series = input.GetSeries(s, options.Grouping, options.Labels);
            var x = AnalysisStatistics.Numbers(series.Cells);
            Require(x.Length > 0, "Input range must contain at least one number in each " + (options.Grouping == AnalysisGrouping.Columns ? "column." : "row."));
            if (options.KthLargest is { } kl) Require(kl >= 1 && kl <= x.Length, "Kth Largest must be between 1 and the number of values.");
            if (options.KthSmallest is { } ks) Require(ks >= 1 && ks <= x.Length, "Kth Smallest must be between 1 and the number of values.");

            var c = s * 2;
            grid.Text(0, c, SeriesName(series, options.Grouping, s, spaced: false));
            grid.Reserve(2, c + 2);
            var r = 2;
            var n = x.Length;
            var variance = AnalysisStatistics.SampleVariance(x);
            var sd = Math.Sqrt(variance);
            if (options.SummaryStatistics)
            {
                Row("Mean", AnalysisStatistics.Mean(x));
                Row("Standard Error", sd / Math.Sqrt(n));
                Row("Median", AnalysisStatistics.Median(x));
                grid.Text(r, c, "Mode");
                if (AnalysisStatistics.Mode(x) is { } mode) grid.Number(r, c + 1, mode);
                else grid.Set(r, c + 1, AnalysisOutputCell.NotAvailable);
                r++;
                Row("Standard Deviation", sd);
                Row("Sample Variance", variance);
                Row("Kurtosis", AnalysisStatistics.Kurtosis(x));
                Row("Skewness", AnalysisStatistics.Skewness(x));
                Row("Range", x.Max() - x.Min());
                Row("Minimum", x.Min());
                Row("Maximum", x.Max());
                Row("Sum", AnalysisStatistics.Sum(x));
                Row("Count", n);
            }

            if (options.KthLargest is { } k1)
                Row($"Largest({k1})", x.OrderByDescending(v => v).ElementAt(k1 - 1));
            if (options.KthSmallest is { } k2)
                Row($"Smallest({k2})", x.OrderBy(v => v).ElementAt(k2 - 1));
            if (options.ConfidenceLevelPercent is { } cl)
            {
                var alpha = 1 - cl / 100;
                var half = n < 2 ? double.NaN : AnalysisStatistics.TInv(1 - alpha / 2, n - 1) * sd / Math.Sqrt(n);
                Row($"Confidence Level({AnalysisText.Percent1(cl)})", half);
            }

            void Row(string label, double value)
            {
                grid.Text(r, c, label);
                Value(grid, r, c + 1, value);
                r++;
            }
        }

        return AnalysisToolResult.Ok(grid);
    });
}
