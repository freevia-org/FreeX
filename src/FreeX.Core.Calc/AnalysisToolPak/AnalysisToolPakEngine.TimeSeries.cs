using System.Globalization;

namespace FreeX.Core.Calc.AnalysisToolPak;

public static partial class AnalysisToolPakEngine
{
    /// <summary>
    /// Moving Average. Like Excel, writes live formulas (<c>=AVERAGE(A2:A4)</c>) aligned with the
    /// input rows; the first <c>interval - 1</c> forecasts and <c>2 * (interval - 1)</c> standard
    /// errors are #N/A. <paramref name="outputRow"/>/<paramref name="outputColumn"/> are the
    /// 1-based top-left cell the output will be written to (on the input's sheet).
    /// </summary>
    public static AnalysisToolResult MovingAverage(AnalysisRangeData input, MovingAverageOptions options, uint outputRow, uint outputColumn) => Run(() =>
    {
        var cells = SingleSeries(input, options.Labels, out var positions);
        var interval = options.Interval;
        Require(interval >= 2, "Interval must be at least 2.");
        Require(cells.Length >= interval, "Input range must contain at least as many values as the interval.");
        var grid = new AnalysisOutputGrid();
        for (var i = 0; i < cells.Length; i++)
        {
            if (i < interval - 1)
            {
                grid.Set(i, 0, AnalysisOutputCell.NotAvailable);
                continue;
            }

            var window = 0.0;
            for (var j = i - interval + 1; j <= i; j++)
                window += cells[j];
            grid.Set(i, 0, AnalysisOutputCell.FromFormula($"AVERAGE({RangeText(input, positions, i - interval + 1, i)})")
                .WithCachedNumber(window / interval));
        }

        if (options.StandardErrors)
            WriteStandardErrors(grid, input, positions, interval, firstValid: 2 * (interval - 1), outputRow, outputColumn);

        return AnalysisToolResult.Ok(grid, TimeSeriesChart(options.ChartOutput, "Moving Average", input, options.Labels, positions.Length));
    });

    /// <summary>
    /// Exponential Smoothing with Excel's damping factor d: F(t+1) = (1 - d) * A(t) + d * F(t),
    /// written as formulas (<c>=0.7*A3+0.3*B3</c>). The first forecast is #N/A and the second
    /// repeats the first actual value.
    /// </summary>
    public static AnalysisToolResult ExponentialSmoothing(AnalysisRangeData input, ExponentialSmoothingOptions options, uint outputRow, uint outputColumn) => Run(() =>
    {
        var d = options.DampingFactor;
        Require(d >= 0 && d <= 1, "Damping factor must be between 0 and 1.");
        var cells = SingleSeries(input, options.Labels, out var positions);
        Require(cells.Length >= 2, "Input range must contain at least two values.");
        var alpha = Math.Round(1 - d, 12);
        var grid = new AnalysisOutputGrid();
        grid.Set(0, 0, AnalysisOutputCell.NotAvailable);
        grid.Set(1, 0, AnalysisOutputCell.FromFormula(CellText(input, positions[0])).WithCachedNumber(cells[0]));
        var forecast = cells[0];
        for (var i = 2; i < cells.Length; i++)
        {
            var previousForecast = AnalysisRangeData.ColumnLetters(outputColumn) + (outputRow + (uint)i - 1).ToString(CultureInfo.InvariantCulture);
            forecast = alpha * cells[i - 1] + d * forecast;
            grid.Set(i, 0, AnalysisOutputCell.FromFormula(
                $"{Num(alpha)}*{CellText(input, positions[i - 1])}+{Num(d)}*{previousForecast}").WithCachedNumber(forecast));
        }

        if (options.StandardErrors)
            WriteStandardErrors(grid, input, positions, interval: 3, firstValid: 3, outputRow, outputColumn);

        return AnalysisToolResult.Ok(grid, TimeSeriesChart(options.ChartOutput, "Exponential Smoothing", input, options.Labels, positions.Length));
    });

    private static void WriteStandardErrors(
        AnalysisOutputGrid grid,
        AnalysisRangeData input,
        (int Row, int Col)[] positions,
        int interval,
        int firstValid,
        uint outputRow,
        uint outputColumn)
    {
        var forecastColumn = AnalysisRangeData.ColumnLetters(outputColumn);
        for (var i = 0; i < positions.Length; i++)
        {
            if (i < firstValid)
            {
                grid.Set(i, 1, AnalysisOutputCell.NotAvailable);
                continue;
            }

            var first = outputRow + (uint)(i - interval + 1);
            var last = outputRow + (uint)i;
            var forecast = $"{forecastColumn}{first}:{forecastColumn}{last}";
            grid.Set(i, 1, AnalysisOutputCell.FromFormula(
                $"SQRT(SUMXMY2({RangeText(input, positions, i - interval + 1, i)},{forecast})/{interval})"));
        }
    }

    private static IReadOnlyList<AnalysisChartRequest> TimeSeriesChart(bool chart, string title, AnalysisRangeData input, bool labels, int count)
    {
        if (!chart)
            return [];
        var top = labels ? 1 : 0;
        var actual = input.ColumnCount == 1
            ? new AnalysisGridSlice(0, top, top + count - 1, AnalysisSliceSource.Input)
            : new AnalysisGridSlice(0, top, top + count - 1, AnalysisSliceSource.Input, Horizontal: true);
        return
        [
            new AnalysisChartRequest(AnalysisChartKind.ActualVersusForecast, title, "Data Point", "Value",
            [
                new AnalysisChartSeries("Actual", null, actual),
                new AnalysisChartSeries("Forecast", null, new AnalysisGridSlice(0, 0, count - 1)),
            ]),
        ];
    }

    /// <summary>A single row or column of numbers; returns the cells and their positions inside the range.</summary>
    private static double[] SingleSeries(AnalysisRangeData input, bool labels, out (int Row, int Col)[] positions)
    {
        Require(input.ColumnCount == 1 || input.RowCount == 1, "Input range must be a single row or column.");
        var byColumn = input.ColumnCount == 1;
        var length = byColumn ? input.RowCount : input.ColumnCount;
        var start = labels ? 1 : 0;
        var list = new List<(int, int)>();
        var values = new List<double>();
        for (var i = start; i < length; i++)
        {
            var pos = byColumn ? (i, 0) : (0, i);
            Require(AnalysisStatistics.TryNumber(input[pos.Item1, pos.Item2], out var v), AnalysisStatistics.NonNumericMessage);
            values.Add(v);
            list.Add(pos);
        }

        positions = [.. list];
        return [.. values];
    }

    private static string CellText(AnalysisRangeData input, (int Row, int Col) pos) => input.Address(pos.Row, pos.Col);

    private static string RangeText(AnalysisRangeData input, (int Row, int Col)[] positions, int first, int last)
    {
        var a = input.Address(positions[first].Row, positions[first].Col);
        var b = input.Address(positions[last].Row, positions[last].Col);
        if (input.SheetName is not null)
            b = b[(b.LastIndexOf('!') + 1)..];
        return a + ":" + b;
    }

    private static string Num(double value) => value.ToString("G15", CultureInfo.InvariantCulture);
}
