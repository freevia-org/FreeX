namespace FreeX.Core.Calc.AnalysisToolPak;

public static partial class AnalysisToolPakEngine
{
    public static AnalysisToolResult Histogram(AnalysisRangeData input, AnalysisRangeData? binRange, HistogramOptions options) => Run(() =>
    {
        var dataCells = Flatten(input).ToList();
        string? binLabel = null;
        if (options.Labels && dataCells.Count > 0)
            dataCells.RemoveAt(0);
        var data = AnalysisStatistics.Numbers(dataCells);
        Require(data.Length > 0, "Input range must contain at least one number.");

        double[] bins;
        if (binRange is not null)
        {
            var binCells = Flatten(binRange).ToList();
            if (options.Labels && binCells.Count > 0)
            {
                binLabel = binCells[0] is FreeX.Core.Model.BlankValue ? null : AnalysisText.Display(binCells[0]);
                binCells.RemoveAt(0);
            }

            bins = AnalysisStatistics.Numbers(binCells);
            Require(bins.Length > 0, "Bin range must contain at least one number.");
        }
        else
        {
            bins = DefaultBins(data);
        }

        // FREQUENCY semantics: a value lands in the first bin it does not exceed; the rest go to "More".
        var counts = new int[bins.Length + 1];
        var order = Enumerable.Range(0, bins.Length).OrderBy(i => bins[i]).ToArray();
        foreach (var v in data)
        {
            var slot = bins.Length;
            foreach (var i in order)
            {
                if (v <= bins[i])
                {
                    slot = i;
                    break;
                }
            }

            counts[slot]++;
        }

        var labels = bins.Select(b => (AnalysisOutputCell?)AnalysisOutputCell.FromNumber(b)).Append(AnalysisOutputCell.FromText("More")).ToArray();
        var grid = new AnalysisOutputGrid();
        var binHeader = binLabel ?? "Bin";
        var column = WriteFrequencyBlock(grid, 0, binHeader, Enumerable.Range(0, counts.Length).ToArray(), labels, counts, options.CumulativePercentage, data.Length);
        var charts = new List<AnalysisChartRequest>();
        if (options.Pareto)
        {
            var sorted = Enumerable.Range(0, counts.Length).OrderByDescending(i => counts[i]).ThenBy(i => i).ToArray();
            WriteFrequencyBlock(grid, column, binHeader, sorted, labels, counts, options.CumulativePercentage, data.Length);
        }

        if (options.ChartOutput)
        {
            var firstCol = options.Pareto ? column : 0;
            var last = counts.Length;
            var series = new List<AnalysisChartSeries>
            {
                new("Frequency", new AnalysisGridSlice(firstCol, 1, last), new AnalysisGridSlice(firstCol + 1, 1, last)),
            };
            if (options.CumulativePercentage)
                series.Add(new("Cumulative %", new AnalysisGridSlice(firstCol, 1, last), new AnalysisGridSlice(firstCol + 2, 1, last)));
            charts.Add(new AnalysisChartRequest(AnalysisChartKind.Histogram, "Histogram", binHeader, "Frequency", series));
        }

        return AnalysisToolResult.Ok(grid, charts);
    });

    private static int WriteFrequencyBlock(
        AnalysisOutputGrid grid,
        int col,
        string binHeader,
        int[] order,
        AnalysisOutputCell?[] labels,
        int[] counts,
        bool cumulative,
        int total)
    {
        grid.Text(0, col, binHeader);
        grid.Text(0, col + 1, "Frequency");
        if (cumulative)
            grid.Text(0, col + 2, "Cumulative %");
        var running = 0;
        for (var i = 0; i < order.Length; i++)
        {
            var slot = order[i];
            grid.Set(i + 1, col, labels[slot]!.Value);
            grid.Number(i + 1, col + 1, counts[slot]);
            running += counts[slot];
            if (cumulative)
                grid.Number(i + 1, col + 2, running / (double)total, PercentFormat);
        }

        return col + (cumulative ? 3 : 2);
    }

    /// <summary>
    /// Excel's bins when the Bin Range is left empty: floor(sqrt(n)) equal-width bins starting
    /// at the minimum, width (max - min) / count; values above the last boundary go to "More".
    /// </summary>
    internal static double[] DefaultBins(IReadOnlyList<double> data)
    {
        var min = data.Min();
        var max = data.Max();
        var count = Math.Max(1, (int)Math.Floor(Math.Sqrt(data.Count)));
        var width = (max - min) / count;
        return Enumerable.Range(0, count).Select(i => min + i * width).ToArray();
    }

    private static IEnumerable<FreeX.Core.Model.ScalarValue> Flatten(AnalysisRangeData range)
    {
        // Column by column, as the ToolPak reads multi-column input ranges.
        for (var c = 0; c < range.ColumnCount; c++)
        for (var r = 0; r < range.RowCount; r++)
            yield return range[r, c];
    }
}
