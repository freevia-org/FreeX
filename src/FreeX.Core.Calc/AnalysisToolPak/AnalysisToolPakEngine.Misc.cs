using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.AnalysisToolPak;

public static partial class AnalysisToolPakEngine
{
    // ---------------------------------------------------------------- Rank and Percentile

    public static AnalysisToolResult RankAndPercentile(AnalysisRangeData input, RankAndPercentileOptions options) => Run(() =>
    {
        var grid = new AnalysisOutputGrid();
        var count = input.SeriesCount(options.Grouping);
        for (var s = 0; s < count; s++)
        {
            var series = input.GetSeries(s, options.Grouping, options.Labels);
            var points = new List<(int Point, double Value)>();
            for (var i = 0; i < series.Cells.Length; i++)
            {
                var cell = series.Cells[i];
                if (cell is BlankValue) continue;
                Require(AnalysisStatistics.TryNumber(cell, out var v), AnalysisStatistics.NonNumericMessage);
                points.Add((i + 1, v));
            }

            Require(points.Count > 0, "Input range must contain numbers.");
            var ascending = points.Select(p => p.Value).OrderBy(v => v).ToArray();
            var c = s * 4;
            grid.Text(0, c, "Point");
            grid.Text(0, c + 1, SeriesName(series, options.Grouping, s, spaced: false));
            grid.Text(0, c + 2, "Rank");
            grid.Text(0, c + 3, "Percent");
            var r = 1;
            foreach (var (point, value) in points.OrderByDescending(p => p.Value).ThenBy(p => p.Point))
            {
                grid.Number(r, c, point);
                grid.Number(r, c + 1, value);
                grid.Number(r, c + 2, 1 + points.Count(p => p.Value > value));
                grid.Number(r, c + 3, AnalysisStatistics.PercentRank(ascending, value), PercentFormat);
                r++;
            }
        }

        return AnalysisToolResult.Ok(grid);
    });

    // ---------------------------------------------------------------- Sampling

    public static AnalysisToolResult Sampling(AnalysisRangeData input, SamplingOptions options) => Run(() =>
    {
        var cells = new List<ScalarValue>();
        for (var c = 0; c < input.ColumnCount; c++)
        for (var r = options.Labels ? 1 : 0; r < input.RowCount; r++)
            cells.Add(input[r, c]);
        var data = AnalysisStatistics.Numbers(cells);
        Require(data.Length > 0, "Input range must contain numbers.");
        Require(options.PeriodOrCount >= 1, options.Method == SamplingMethod.Periodic ? "Period must be a positive integer." : "Number of samples must be a positive integer.");

        var grid = new AnalysisOutputGrid();
        if (options.Method == SamplingMethod.Periodic)
        {
            Require(options.PeriodOrCount <= data.Length, "Period must not exceed the number of input values.");
            var r = 0;
            for (var i = options.PeriodOrCount - 1; i < data.Length; i += options.PeriodOrCount)
                grid.Number(r++, 0, data[i]);
        }
        else
        {
            var random = options.Seed is { } seed ? new Random(seed) : new Random();
            for (var r = 0; r < options.PeriodOrCount; r++)
                grid.Number(r, 0, data[random.Next(data.Length)]);
        }

        return AnalysisToolResult.Ok(grid);
    });

    // ---------------------------------------------------------------- Random Number Generation

    public static AnalysisToolResult RandomNumberGeneration(RandomNumberGenerationOptions options, AnalysisRangeData? valueAndProbabilityRange = null) => Run(() =>
    {
        var variables = options.NumberOfVariables;
        Require(variables >= 1, "Number of Variables must be a positive integer.");
        var random = options.Seed is { } seed ? new Random(seed) : new Random();
        var grid = new AnalysisOutputGrid();

        if (options.Distribution == RandomDistribution.Patterned)
        {
            Require(options.Step != 0 && (options.To - options.From) / options.Step >= 0, "Patterned values: the step must move From toward To.");
            Require(options.RepeatEachNumber >= 1 && options.RepeatEachSequence >= 1, "Repeat counts must be positive integers.");
            var pattern = new List<double>();
            for (var rep = 0; rep < options.RepeatEachSequence; rep++)
            {
                for (var v = options.From; options.Step > 0 ? v <= options.To + 1e-9 * Math.Abs(options.Step) : v >= options.To - 1e-9 * Math.Abs(options.Step); v += options.Step)
                {
                    for (var e = 0; e < options.RepeatEachNumber; e++)
                        pattern.Add(Math.Round(v, 12));
                }
            }

            var rows = options.NumberOfRandomNumbers ?? pattern.Count;
            Require(rows >= 1, "Number of Random Numbers must be a positive integer.");
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < variables; c++)
                grid.Number(r, c, pattern[r % pattern.Count]);
            return AnalysisToolResult.Ok(grid);
        }

        Require(options.NumberOfRandomNumbers is >= 1, "Number of Random Numbers must be a positive integer.");
        Func<double> draw = options.Distribution switch
        {
            RandomDistribution.Uniform => () => options.Between + (options.And - options.Between) * random.NextDouble(),
            RandomDistribution.Normal => Validate(options.StandardDeviation >= 0, "Standard deviation must not be negative.",
                () => options.Mean + options.StandardDeviation * StandardNormal(random)),
            RandomDistribution.Bernoulli => Validate(options.P is >= 0 and <= 1, "p Value must be between 0 and 1.",
                () => random.NextDouble() < options.P ? 1 : 0),
            RandomDistribution.Binomial => Validate(options.P is >= 0 and <= 1 && options.Trials >= 1, "p Value must be between 0 and 1 and Number of trials a positive integer.",
                () => Binomial(random, options.P, options.Trials)),
            RandomDistribution.Poisson => Validate(options.Lambda > 0, "Lambda must be greater than zero.",
                () => Poisson(random, options.Lambda)),
            RandomDistribution.Discrete => DiscreteSampler(random, valueAndProbabilityRange),
            _ => throw new AnalysisInputException("Unknown distribution."),
        };

        for (var r = 0; r < options.NumberOfRandomNumbers!.Value; r++)
        for (var c = 0; c < variables; c++)
            grid.Number(r, c, draw());
        return AnalysisToolResult.Ok(grid);
    });

    private static Func<double> Validate(bool ok, string message, Func<double> draw)
    {
        Require(ok, message);
        return draw;
    }

    private static double StandardNormal(Random random)
    {
        var u1 = 1.0 - random.NextDouble();
        var u2 = random.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    private static double Binomial(Random random, double p, int trials)
    {
        var successes = 0;
        for (var i = 0; i < trials; i++)
            if (random.NextDouble() < p) successes++;
        return successes;
    }

    private static double Poisson(Random random, double lambda)
    {
        // Inversion by sequential search in log space, stable for large lambda as well.
        var u = random.NextDouble();
        var k = 0;
        var logP = -lambda;
        var cumulative = Math.Exp(logP);
        while (u > cumulative && k < 10_000_000)
        {
            k++;
            logP += Math.Log(lambda / k);
            cumulative += Math.Exp(logP);
            if (cumulative >= 1 - 1e-15) break;
        }

        return k;
    }

    private static Func<double> DiscreteSampler(Random random, AnalysisRangeData? range)
    {
        Require(range is not null && range.ColumnCount == 2, "Value and Probability Input Range must be two columns: values and probabilities.");
        var values = new double[range!.RowCount];
        var cumulative = new double[range.RowCount];
        var total = 0.0;
        for (var r = 0; r < range.RowCount; r++)
        {
            var ok = AnalysisStatistics.TryNumber(range[r, 0], out values[r]);
            ok &= AnalysisStatistics.TryNumber(range[r, 1], out var probability);
            Require(ok && probability >= 0, "Value and Probability Input Range must contain numbers and non-negative probabilities.");
            total += probability;
            cumulative[r] = total;
        }

        Require(Math.Abs(total - 1) < 1e-6, "Probabilities must sum to 1.");
        return () =>
        {
            var u = random.NextDouble() * total;
            for (var i = 0; i < cumulative.Length; i++)
                if (u < cumulative[i]) return values[i];
            return values[^1];
        };
    }

    // ---------------------------------------------------------------- Fourier Analysis

    public static AnalysisToolResult FourierAnalysis(AnalysisRangeData input, FourierAnalysisOptions options) => Run(() =>
    {
        Require(input.ColumnCount == 1 || input.RowCount == 1, "Input range must be a single row or column.");
        var byColumn = input.ColumnCount == 1;
        var length = byColumn ? input.RowCount : input.ColumnCount;
        var start = options.Labels ? 1 : 0;
        var n = length - start;
        Require(n >= 1 && n <= 4096 && (n & (n - 1)) == 0, "Fourier Analysis: input range must have 2^n data points (up to 4096).");

        var re = new double[n];
        var im = new double[n];
        var suffix = "i";
        for (var i = 0; i < n; i++)
        {
            var cell = byColumn ? input[i + start, 0] : input[0, i + start];
            Require(cell is not BlankValue, AnalysisStatistics.NonNumericMessage);
            Require(BuiltInFunctions.AnalysisMath.TryParseComplex(cell, out re[i], out im[i], out var cellSuffix), AnalysisStatistics.NonNumericMessage);
            if (cellSuffix == "j") suffix = "j";
        }

        Fft(re, im, options.Inverse);
        var grid = new AnalysisOutputGrid();
        var row = 0;
        if (options.Labels)
        {
            var label = input[0, 0];
            if (label is not BlankValue) grid.Text(0, 0, AnalysisText.Display(label));
            row = 1;
        }

        for (var i = 0; i < n; i++)
            grid.Text(row + i, 0, BuiltInFunctions.AnalysisMath.FormatComplex(re[i], im[i], suffix));
        return AnalysisToolResult.Ok(grid);
    });

    private static void Fft(double[] re, double[] im, bool inverse)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (var len = 2; len <= n; len <<= 1)
        {
            var angle = 2 * Math.PI / len * (inverse ? 1 : -1);
            for (var i = 0; i < n; i += len)
            {
                for (var k = 0; k < len / 2; k++)
                {
                    var wr = Math.Cos(angle * k);
                    var wi = Math.Sin(angle * k);
                    var ur = re[i + k];
                    var ui = im[i + k];
                    var vr = re[i + k + len / 2] * wr - im[i + k + len / 2] * wi;
                    var vi = re[i + k + len / 2] * wi + im[i + k + len / 2] * wr;
                    re[i + k] = ur + vr;
                    im[i + k] = ui + vi;
                    re[i + k + len / 2] = ur - vr;
                    im[i + k + len / 2] = ui - vi;
                }
            }
        }

        if (inverse)
        {
            for (var i = 0; i < n; i++)
            {
                re[i] /= n;
                im[i] /= n;
            }
        }
    }
}
