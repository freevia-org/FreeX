using FreeX.Core.Model;

namespace FreeX.Core.Calc.AnalysisToolPak;

public static partial class AnalysisToolPakEngine
{
    private static readonly string[] AnovaHeader = ["Source of Variation", "SS", "df", "MS", "F", "P-value", "F crit"];
    private static readonly string[] SummaryHeader = ["Count", "Sum", "Average", "Variance"];

    public static AnalysisToolResult AnovaSingleFactor(AnalysisRangeData input, AnovaSingleFactorOptions options) => Run(() =>
    {
        ValidateAlpha(options.Alpha);
        var count = input.SeriesCount(options.Grouping);
        Require(count >= 2, "ANOVA: Single Factor needs at least two groups.");
        var groups = new List<(string Name, double[] Data)>();
        for (var s = 0; s < count; s++)
        {
            var series = input.GetSeries(s, options.Grouping, options.Labels);
            var data = AnalysisStatistics.Numbers(series.Cells);
            Require(data.Length > 0, "Each group must contain at least one number.");
            groups.Add((SeriesName(series, options.Grouping, s, spaced: true), data));
        }

        var grid = new AnalysisOutputGrid();
        grid.Text(0, 0, "Anova: Single Factor");
        grid.Text(2, 0, "SUMMARY");
        grid.Text(3, 0, "Groups");
        WriteHeader(grid, 3, 1, SummaryHeader);
        var r = 4;
        foreach (var (name, data) in groups)
            WriteSummaryRow(grid, r++, name, data);

        var all = groups.SelectMany(g => g.Data).ToArray();
        var grand = AnalysisStatistics.Mean(all);
        var ssb = groups.Sum(g => g.Data.Length * Math.Pow(AnalysisStatistics.Mean(g.Data) - grand, 2));
        var ssw = groups.Sum(g => AnalysisStatistics.SumSquaredDeviations(g.Data));
        var dfb = groups.Count - 1;
        var dfw = all.Length - groups.Count;

        r += 2;
        grid.Text(r++, 0, "ANOVA");
        WriteHeader(grid, r++, 0, AnovaHeader);
        WriteAnovaSourceRow(grid, r++, "Between Groups", ssb, dfb, ssw, dfw, options.Alpha);
        WriteAnovaErrorRow(grid, r++, "Within Groups", ssw, dfw);
        r++;
        WriteAnovaTotalRow(grid, r, ssb + ssw, all.Length - 1);
        return AnalysisToolResult.Ok(grid);
    });

    public static AnalysisToolResult AnovaTwoFactorWithoutReplication(AnalysisRangeData input, AnovaTwoFactorWithoutReplicationOptions options) => Run(() =>
    {
        ValidateAlpha(options.Alpha);
        var top = options.Labels ? 1 : 0;
        var left = options.Labels ? 1 : 0;
        var rows = input.RowCount - top;
        var cols = input.ColumnCount - left;
        Require(rows >= 2 && cols >= 2, "ANOVA: Two-Factor Without Replication needs at least two rows and two columns of data.");
        var x = new double[rows, cols];
        for (var i = 0; i < rows; i++)
        for (var j = 0; j < cols; j++)
        {
            Require(AnalysisStatistics.TryNumber(input[i + top, j + left], out x[i, j]), AnalysisStatistics.NonNumericMessage);
        }

        var rowData = Enumerable.Range(0, rows).Select(i => Enumerable.Range(0, cols).Select(j => x[i, j]).ToArray()).ToArray();
        var colData = Enumerable.Range(0, cols).Select(j => Enumerable.Range(0, rows).Select(i => x[i, j]).ToArray()).ToArray();
        var all = rowData.SelectMany(v => v).ToArray();
        var grand = AnalysisStatistics.Mean(all);
        var ssRows = cols * rowData.Sum(v => Math.Pow(AnalysisStatistics.Mean(v) - grand, 2));
        var ssCols = rows * colData.Sum(v => Math.Pow(AnalysisStatistics.Mean(v) - grand, 2));
        var ssTotal = AnalysisStatistics.SumSquaredDeviations(all);
        var ssError = ssTotal - ssRows - ssCols;
        var dfRows = rows - 1;
        var dfCols = cols - 1;
        var dfError = dfRows * dfCols;

        var grid = new AnalysisOutputGrid();
        grid.Text(0, 0, "Anova: Two-Factor Without Replication");
        grid.Text(2, 0, "SUMMARY");
        WriteHeader(grid, 2, 1, SummaryHeader);
        var r = 3;
        for (var i = 0; i < rows; i++)
            WriteSummaryRow(grid, r++, options.Labels ? LabelOrDefault(input[i + top, 0], "Row " + (i + 1)) : "Row " + (i + 1), rowData[i]);
        r++;
        for (var j = 0; j < cols; j++)
            WriteSummaryRow(grid, r++, options.Labels ? LabelOrDefault(input[0, j + left], "Column " + (j + 1)) : "Column " + (j + 1), colData[j]);

        r += 2;
        grid.Text(r++, 0, "ANOVA");
        WriteHeader(grid, r++, 0, AnovaHeader);
        WriteAnovaSourceRow(grid, r++, "Rows", ssRows, dfRows, ssError, dfError, options.Alpha);
        WriteAnovaSourceRow(grid, r++, "Columns", ssCols, dfCols, ssError, dfError, options.Alpha);
        WriteAnovaErrorRow(grid, r++, "Error", ssError, dfError);
        r++;
        WriteAnovaTotalRow(grid, r, ssTotal, all.Length - 1);
        return AnalysisToolResult.Ok(grid);
    });

    /// <summary>
    /// ANOVA: Two-Factor With Replication. The input must include a label row (column factor
    /// names) and a label column (one row-factor name at the start of each sample block).
    /// </summary>
    public static AnalysisToolResult AnovaTwoFactorWithReplication(AnalysisRangeData input, AnovaTwoFactorWithReplicationOptions options) => Run(() =>
    {
        ValidateAlpha(options.Alpha);
        var per = options.RowsPerSample;
        Require(per >= 2, "Rows per sample must be at least 2.");
        var dataRows = input.RowCount - 1;
        var cols = input.ColumnCount - 1;
        Require(cols >= 2 && dataRows >= 2 * per, "ANOVA: Two-Factor With Replication needs a label row, a label column, at least two columns and two samples.");
        Require(dataRows % per == 0, "Input range must contain a whole number of samples of the given rows per sample.");
        var samples = dataRows / per;
        var cell = new double[samples, cols][];
        for (var s = 0; s < samples; s++)
        for (var j = 0; j < cols; j++)
        {
            var values = new double[per];
            for (var k = 0; k < per; k++)
                Require(AnalysisStatistics.TryNumber(input[1 + s * per + k, 1 + j], out values[k]), AnalysisStatistics.NonNumericMessage);
            cell[s, j] = values;
        }

        var colNames = Enumerable.Range(0, cols).Select(j => LabelOrDefault(input[0, 1 + j], "Column " + (j + 1))).ToArray();
        var grid = new AnalysisOutputGrid();
        grid.Text(0, 0, "Anova: Two-Factor With Replication");
        grid.Text(2, 0, "SUMMARY");
        for (var j = 0; j < cols; j++)
            grid.Text(2, 1 + j, colNames[j]);
        grid.Text(2, 1 + cols, "Total");
        var r = 3;
        for (var s = 0; s < samples; s++)
        {
            grid.Text(r++, 0, LabelOrDefault(input[1 + s * per, 0], "Row " + (s + 1)));
            var blocks = Enumerable.Range(0, cols).Select(j => cell[s, j]).Append(Enumerable.Range(0, cols).SelectMany(j => cell[s, j]).ToArray()).ToArray();
            r = WriteSummaryColumns(grid, r, blocks);
            r++;
        }

        grid.Text(r++, 0, "Total");
        var columnTotals = Enumerable.Range(0, cols).Select(j => Enumerable.Range(0, samples).SelectMany(s => cell[s, j]).ToArray()).ToArray();
        r = WriteSummaryColumns(grid, r, columnTotals);

        var all = columnTotals.SelectMany(v => v).ToArray();
        var grand = AnalysisStatistics.Mean(all);
        var ssTotal = AnalysisStatistics.SumSquaredDeviations(all);
        var ssSample = 0.0;
        for (var s = 0; s < samples; s++)
        {
            var rowAll = Enumerable.Range(0, cols).SelectMany(j => cell[s, j]).ToArray();
            ssSample += rowAll.Length * Math.Pow(AnalysisStatistics.Mean(rowAll) - grand, 2);
        }

        var ssColumns = columnTotals.Sum(v => v.Length * Math.Pow(AnalysisStatistics.Mean(v) - grand, 2));
        var ssWithin = 0.0;
        for (var s = 0; s < samples; s++)
        for (var j = 0; j < cols; j++)
            ssWithin += AnalysisStatistics.SumSquaredDeviations(cell[s, j]);
        var ssInteraction = ssTotal - ssSample - ssColumns - ssWithin;
        var dfSample = samples - 1;
        var dfColumns = cols - 1;
        var dfInteraction = dfSample * dfColumns;
        var dfWithin = samples * cols * (per - 1);

        r += 2;
        grid.Text(r++, 0, "ANOVA");
        WriteHeader(grid, r++, 0, AnovaHeader);
        WriteAnovaSourceRow(grid, r++, "Sample", ssSample, dfSample, ssWithin, dfWithin, options.Alpha);
        WriteAnovaSourceRow(grid, r++, "Columns", ssColumns, dfColumns, ssWithin, dfWithin, options.Alpha);
        WriteAnovaSourceRow(grid, r++, "Interaction", ssInteraction, dfInteraction, ssWithin, dfWithin, options.Alpha);
        WriteAnovaErrorRow(grid, r++, "Within", ssWithin, dfWithin);
        r++;
        WriteAnovaTotalRow(grid, r, ssTotal, all.Length - 1);
        return AnalysisToolResult.Ok(grid);
    });

    private static int WriteSummaryColumns(AnalysisOutputGrid grid, int r, IReadOnlyList<double[]> blocks)
    {
        grid.Text(r, 0, "Count");
        grid.Text(r + 1, 0, "Sum");
        grid.Text(r + 2, 0, "Average");
        grid.Text(r + 3, 0, "Variance");
        for (var j = 0; j < blocks.Count; j++)
        {
            grid.Number(r, 1 + j, blocks[j].Length);
            grid.Number(r + 1, 1 + j, AnalysisStatistics.Sum(blocks[j]));
            Value(grid, r + 2, 1 + j, AnalysisStatistics.Mean(blocks[j]));
            Value(grid, r + 3, 1 + j, AnalysisStatistics.SampleVariance(blocks[j]));
        }

        return r + 4;
    }

    private static string LabelOrDefault(ScalarValue value, string fallback) =>
        value is BlankValue ? fallback : AnalysisText.Display(value);

    private static void WriteHeader(AnalysisOutputGrid grid, int row, int col, IReadOnlyList<string> header)
    {
        for (var i = 0; i < header.Count; i++)
            grid.Text(row, col + i, header[i]);
    }

    private static void WriteSummaryRow(AnalysisOutputGrid grid, int row, string name, double[] data)
    {
        grid.Text(row, 0, name);
        grid.Number(row, 1, data.Length);
        grid.Number(row, 2, AnalysisStatistics.Sum(data));
        Value(grid, row, 3, AnalysisStatistics.Mean(data));
        Value(grid, row, 4, AnalysisStatistics.SampleVariance(data));
    }

    private static void WriteAnovaSourceRow(AnalysisOutputGrid grid, int row, string name, double ss, int df, double ssError, int dfError, double alpha)
    {
        grid.Text(row, 0, name);
        grid.Number(row, 1, ss);
        grid.Number(row, 2, df);
        var ms = ss / df;
        var msError = ssError / dfError;
        var f = ms / msError;
        Value(grid, row, 3, ms);
        Value(grid, row, 4, f);
        Value(grid, row, 5, AnalysisStatistics.FDistRight(f, df, dfError));
        Value(grid, row, 6, AnalysisStatistics.FCritRight(alpha, df, dfError));
    }

    private static void WriteAnovaErrorRow(AnalysisOutputGrid grid, int row, string name, double ss, int df)
    {
        grid.Text(row, 0, name);
        grid.Number(row, 1, ss);
        grid.Number(row, 2, df);
        Value(grid, row, 3, ss / df);
    }

    private static void WriteAnovaTotalRow(AnalysisOutputGrid grid, int row, double ss, int df)
    {
        grid.Text(row, 0, "Total");
        grid.Number(row, 1, ss);
        grid.Number(row, 2, df);
    }
}
