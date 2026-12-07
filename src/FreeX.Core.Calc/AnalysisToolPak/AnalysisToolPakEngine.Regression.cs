namespace FreeX.Core.Calc.AnalysisToolPak;

public static partial class AnalysisToolPakEngine
{
    public const string RegressionFailedMessage = "Regression - LINEST() function returns error. Please check input ranges again.";

    public static AnalysisToolResult Regression(AnalysisRangeData inputY, AnalysisRangeData inputX, RegressionOptions options) => Run(() =>
    {
        Require(inputY.ColumnCount == 1, "Input Y range must be a single column.");
        var top = options.Labels ? 1 : 0;
        var n = inputY.RowCount - top;
        Require(inputX.RowCount == inputY.RowCount, "Input Y range and Input X range must have the same number of rows.");
        var k = inputX.ColumnCount;
        Require(k <= 16, "Input X range is limited to 16 columns.");
        var level = options.ConfidenceLevelPercent ?? 95;
        Require(level > 0 && level < 100, "Confidence level must be greater than 0 and less than 100.");

        var y = new double[n];
        var x = new double[n, k];
        for (var i = 0; i < n; i++)
        {
            Require(AnalysisStatistics.TryNumber(inputY[i + top, 0], out y[i]), AnalysisStatistics.NonNumericMessage);
            for (var j = 0; j < k; j++)
                Require(AnalysisStatistics.TryNumber(inputX[i + top, j], out x[i, j]), AnalysisStatistics.NonNumericMessage);
        }

        var intercept = !options.ConstantIsZero;
        var dfRes = n - k - (intercept ? 1 : 0);
        Require(dfRes > 0, "Input range must contain more data points than X variables.");

        // Center when fitting an intercept: much better conditioned than the raw normal equations.
        var xMean = new double[k];
        var yMean = intercept ? AnalysisStatistics.Mean(y) : 0;
        if (intercept)
        {
            for (var j = 0; j < k; j++)
            {
                for (var i = 0; i < n; i++) xMean[j] += x[i, j];
                xMean[j] /= n;
            }
        }

        var xtx = new double[k, k];
        var xty = new double[k];
        for (var a = 0; a < k; a++)
        {
            for (var i = 0; i < n; i++)
                xty[a] += (x[i, a] - xMean[a]) * (y[i] - yMean);
            for (var b = 0; b <= a; b++)
            {
                var s = 0.0;
                for (var i = 0; i < n; i++) s += (x[i, a] - xMean[a]) * (x[i, b] - xMean[b]);
                xtx[a, b] = xtx[b, a] = s;
            }
        }

        var inverse = Invert(xtx) ?? throw new AnalysisInputException(RegressionFailedMessage);
        var beta = new double[k];
        for (var a = 0; a < k; a++)
        for (var b = 0; b < k; b++)
            beta[a] += inverse[a, b] * xty[b];
        var b0 = intercept ? yMean - Enumerable.Range(0, k).Sum(j => beta[j] * xMean[j]) : 0;

        var predicted = new double[n];
        var sse = 0.0;
        for (var i = 0; i < n; i++)
        {
            predicted[i] = b0;
            for (var j = 0; j < k; j++) predicted[i] += beta[j] * x[i, j];
            sse += (y[i] - predicted[i]) * (y[i] - predicted[i]);
        }

        var sst = intercept ? AnalysisStatistics.SumSquaredDeviations(y) : y.Sum(v => v * v);
        var ssr = sst - sse;
        var dfReg = k;
        var dfTotal = intercept ? n - 1 : n;
        var rSquare = ssr / sst;
        var mse = sse / dfRes;

        var yName = options.Labels ? LabelOrDefault(inputY[0, 0], "Y") : "Y";
        var xNames = Enumerable.Range(0, k).Select(j => options.Labels ? LabelOrDefault(inputX[0, j], "X Variable " + (j + 1)) : "X Variable " + (j + 1)).ToArray();

        var grid = new AnalysisOutputGrid();
        grid.Text(0, 0, "SUMMARY OUTPUT");
        grid.Text(2, 0, "Regression Statistics");
        Line(grid, 3, "Multiple R", Math.Sqrt(rSquare));
        Line(grid, 4, "R Square", rSquare);
        Line(grid, 5, "Adjusted R Square", 1 - (1 - rSquare) * dfTotal / dfRes);
        Line(grid, 6, "Standard Error", Math.Sqrt(mse));
        Line(grid, 7, "Observations", n);

        grid.Text(9, 0, "ANOVA");
        WriteHeader(grid, 10, 1, ["df", "SS", "MS", "F", "Significance F"]);
        var f = ssr / dfReg / mse;
        grid.Text(11, 0, "Regression");
        grid.Number(11, 1, dfReg);
        Value(grid, 11, 2, ssr);
        Value(grid, 11, 3, ssr / dfReg);
        Value(grid, 11, 4, f);
        Value(grid, 11, 5, AnalysisStatistics.FDistRight(f, dfReg, dfRes));
        grid.Text(12, 0, "Residual");
        grid.Number(12, 1, dfRes);
        Value(grid, 12, 2, sse);
        Value(grid, 12, 3, mse);
        grid.Text(13, 0, "Total");
        grid.Number(13, 1, dfTotal);
        Value(grid, 13, 2, sst);

        var levelText = AnalysisText.Percent1(level);
        WriteHeader(grid, 15, 1, ["Coefficients", "Standard Error", "t Stat", "P-value", "Lower 95%", "Upper 95%", "Lower " + levelText, "Upper " + levelText]);
        var t95 = AnalysisStatistics.TInv(0.975, dfRes);
        var tLevel = AnalysisStatistics.TInv(1 - (1 - level / 100) / 2, dfRes);
        grid.Text(16, 0, "Intercept");
        if (intercept)
        {
            var se0 = Math.Sqrt(mse * (1.0 / n + QuadraticForm(inverse, xMean)));
            WriteCoefficientRow(grid, 16, b0, se0, dfRes, t95, tLevel);
        }
        else
        {
            grid.Number(16, 1, 0);
            for (var c = 2; c <= 8; c++)
                grid.Set(16, c, AnalysisOutputCell.NotAvailable);
        }

        for (var j = 0; j < k; j++)
        {
            grid.Text(17 + j, 0, xNames[j]);
            WriteCoefficientRow(grid, 17 + j, beta[j], Math.Sqrt(mse * inverse[j, j]), dfRes, t95, tLevel);
        }

        var charts = new List<AnalysisChartRequest>();
        var outputRow = 17 + k + 3;
        var wantsResiduals = options.Residuals || options.StandardizedResiduals || options.ResidualPlots || options.LineFitPlots;
        var probabilityColumn = 0;
        if (wantsResiduals)
        {
            grid.Text(outputRow, 0, "RESIDUAL OUTPUT");
            var header = outputRow + 2;
            grid.Text(header, 0, "Observation");
            grid.Text(header, 1, "Predicted " + yName);
            grid.Text(header, 2, "Residuals");
            var width = 3;
            if (options.StandardizedResiduals)
            {
                grid.Text(header, 3, "Standard Residuals");
                width = 4;
            }

            // Excel scales residuals by their standard deviation (n - 1 in the denominator).
            var residualSd = Math.Sqrt(sse / (n - 1));
            for (var i = 0; i < n; i++)
            {
                grid.Number(header + 1 + i, 0, i + 1);
                grid.Number(header + 1 + i, 1, predicted[i]);
                grid.Number(header + 1 + i, 2, y[i] - predicted[i]);
                if (options.StandardizedResiduals)
                    Value(grid, header + 1 + i, 3, (y[i] - predicted[i]) / residualSd);
            }

            var rows = new AnalysisGridSlice(2, header + 1, header + n);
            for (var j = 0; j < k && options.ResidualPlots; j++)
            {
                charts.Add(new AnalysisChartRequest(AnalysisChartKind.ResidualPlot, xNames[j] + " Residual Plot", xNames[j], "Residuals",
                [
                    new AnalysisChartSeries("Residuals", new AnalysisGridSlice(j, top, top + n - 1, AnalysisSliceSource.SecondInput), rows),
                ]));
            }

            for (var j = 0; j < k && options.LineFitPlots; j++)
            {
                var categories = new AnalysisGridSlice(j, top, top + n - 1, AnalysisSliceSource.SecondInput);
                charts.Add(new AnalysisChartRequest(AnalysisChartKind.LineFitPlot, xNames[j] + " Line Fit Plot", xNames[j], yName,
                [
                    new AnalysisChartSeries(yName, categories, new AnalysisGridSlice(0, top, top + n - 1, AnalysisSliceSource.Input)),
                    new AnalysisChartSeries("Predicted " + yName, categories, new AnalysisGridSlice(1, header + 1, header + n)),
                ]));
            }

            probabilityColumn = width + 1;
        }

        if (options.NormalProbabilityPlots)
        {
            var c = probabilityColumn;
            grid.Text(outputRow, c, "PROBABILITY OUTPUT");
            var header = outputRow + 2;
            grid.Text(header, c, "Percentile");
            grid.Text(header, c + 1, yName);
            var sorted = y.OrderBy(v => v).ToArray();
            for (var i = 0; i < n; i++)
            {
                grid.Number(header + 1 + i, c, 100.0 * (i + 0.5) / n);
                grid.Number(header + 1 + i, c + 1, sorted[i]);
            }

            charts.Add(new AnalysisChartRequest(AnalysisChartKind.NormalProbabilityPlot, "Normal Probability Plot", "Sample Percentile", yName,
            [
                new AnalysisChartSeries(yName, new AnalysisGridSlice(c, header + 1, header + n), new AnalysisGridSlice(c + 1, header + 1, header + n)),
            ]));
        }

        return AnalysisToolResult.Ok(grid, charts);
    });

    private static void WriteCoefficientRow(AnalysisOutputGrid grid, int row, double b, double se, int df, double t95, double tLevel)
    {
        var t = b / se;
        grid.Number(row, 1, b);
        Value(grid, row, 2, se);
        Value(grid, row, 3, t);
        Value(grid, row, 4, 2 * AnalysisStatistics.TDistRight(Math.Abs(t), df));
        Value(grid, row, 5, b - t95 * se);
        Value(grid, row, 6, b + t95 * se);
        Value(grid, row, 7, b - tLevel * se);
        Value(grid, row, 8, b + tLevel * se);
    }

    private static double QuadraticForm(double[,] m, double[] v)
    {
        var s = 0.0;
        for (var a = 0; a < v.Length; a++)
        for (var b = 0; b < v.Length; b++)
            s += v[a] * m[a, b] * v[b];
        return s;
    }

    /// <summary>Gauss-Jordan inverse with partial pivoting; null when the matrix is (numerically) singular.</summary>
    internal static double[,]? Invert(double[,] matrix)
    {
        var n = matrix.GetLength(0);
        var a = (double[,])matrix.Clone();
        var inv = new double[n, n];
        var scale = 0.0;
        for (var i = 0; i < n; i++)
        {
            inv[i, i] = 1;
            scale = Math.Max(scale, Math.Abs(a[i, i]));
        }

        if (n > 0 && scale == 0)
            return null;
        for (var col = 0; col < n; col++)
        {
            var pivot = col;
            for (var r = col + 1; r < n; r++)
                if (Math.Abs(a[r, col]) > Math.Abs(a[pivot, col])) pivot = r;
            if (Math.Abs(a[pivot, col]) <= 1e-12 * scale)
                return null;
            if (pivot != col)
            {
                for (var c = 0; c < n; c++)
                {
                    (a[pivot, c], a[col, c]) = (a[col, c], a[pivot, c]);
                    (inv[pivot, c], inv[col, c]) = (inv[col, c], inv[pivot, c]);
                }
            }

            var d = a[col, col];
            for (var c = 0; c < n; c++)
            {
                a[col, c] /= d;
                inv[col, c] /= d;
            }

            for (var r = 0; r < n; r++)
            {
                if (r == col) continue;
                var factor = a[r, col];
                if (factor == 0) continue;
                for (var c = 0; c < n; c++)
                {
                    a[r, c] -= factor * a[col, c];
                    inv[r, c] -= factor * inv[col, c];
                }
            }
        }

        return inv;
    }
}
