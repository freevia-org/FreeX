using FluentAssertions;
using FreeX.Core.Calc.AnalysisToolPak;
using FreeX.Core.Model;
using static FreeX.Core.Calc.Tests.AnalysisToolPak.AnalysisToolPakTestSupport;

namespace FreeX.Core.Calc.Tests.AnalysisToolPak;

public sealed class AnalysisToolPakEngineTests
{
    private static readonly double[] A = [12, 15, 11, 18, 15, 14, 16, 13];
    private static readonly double[] B = [14, 17, 13, 20, 16, 15, 19, 14];
    private static readonly double[] C = [10, 12, 15, 11, 13, 9, 12, 14];
    private const double Tolerance = 1e-9;

    [Fact]
    public void DescriptiveStatistics_LaysOutExcelRowsAndMatchesWorksheetFunctions()
    {
        var grid = AnalysisToolPakEngine.DescriptiveStatistics(
            Columns(A, B),
            new DescriptiveStatisticsOptions(ConfidenceLevelPercent: 95, KthLargest: 2, KthSmallest: 1)).Grid();

        grid.Column(0).Should().Equal(
            "Column1", "", "Mean", "Standard Error", "Median", "Mode", "Standard Deviation", "Sample Variance",
            "Kurtosis", "Skewness", "Range", "Minimum", "Maximum", "Sum", "Count", "Largest(2)", "Smallest(1)",
            "Confidence Level(95.0%)");
        grid.TextAt(0, 2).Should().Be("Column2");
        grid.ColumnCount.Should().Be(4);

        grid.NumberAt(2, 1).Should().BeApproximately(Excel("AVERAGE(A1:A8)", A), Tolerance);
        grid.NumberAt(3, 1).Should().BeApproximately(Excel("STDEV.S(A1:A8)/SQRT(8)", A), Tolerance);
        grid.NumberAt(4, 1).Should().BeApproximately(Excel("MEDIAN(A1:A8)", A), Tolerance);
        grid.NumberAt(5, 1).Should().Be(15);
        grid.NumberAt(8, 1).Should().BeApproximately(Excel("KURT(A1:A8)", A), Tolerance);
        grid.NumberAt(9, 1).Should().BeApproximately(Excel("SKEW(A1:A8)", A), Tolerance);
        grid.NumberAt(15, 1).Should().Be(16);
        grid.NumberAt(16, 1).Should().Be(11);
        grid.NumberAt(17, 1).Should().BeApproximately(Excel("CONFIDENCE.T(0.05,STDEV.S(A1:A8),8)", A), 1e-9);
        grid.NumberAt(17, 3).Should().BeApproximately(Excel("CONFIDENCE.T(0.05,STDEV.S(A1:A8),8)", B), 1e-9);
    }

    [Fact]
    public void DescriptiveStatistics_UsesLabelsAndShowsNaForMissingMode()
    {
        var input = AnalysisRangeData.FromRows(["Sales"], [1], [2], [3]);
        var grid = AnalysisToolPakEngine.DescriptiveStatistics(input, new DescriptiveStatisticsOptions(Labels: true)).Grid();

        grid.TextAt(0, 0).Should().Be("Sales");
        grid[5, 1].Should().Be(AnalysisOutputCell.NotAvailable);
        grid[8, 1].Kind.Should().Be(AnalysisOutputCellKind.Error, "kurtosis needs four values");
    }

    [Fact]
    public void DescriptiveStatistics_RejectsText()
    {
        var input = AnalysisRangeData.FromRows([1], ["x"], [3]);
        var result = AnalysisToolPakEngine.DescriptiveStatistics(input, new DescriptiveStatisticsOptions());

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("Input range contains non-numeric data.");
    }

    [Fact]
    public void Histogram_CountsLikeFrequencyAndAddsMoreParetoAndCumulative()
    {
        var bins = AnalysisRangeData.FromRows([12], [14], [16]);
        var grid = AnalysisToolPakEngine.Histogram(Columns(A), bins, new HistogramOptions(Pareto: true, CumulativePercentage: true)).Grid();

        grid.Column(0).Should().Equal("Bin", "", "", "", "More");
        Enumerable.Range(1, 4).Select(r => grid.NumberAt(r, 1)).Should().Equal(2, 2, 3, 1);
        grid[4, 2].Number.Should().Be(1);
        grid[4, 2].NumberFormat.Should().Be("0.00%");
        grid.TextAt(0, 3).Should().Be("Bin");
        grid.NumberAt(1, 3).Should().Be(16, "Pareto lists the fullest bin first");
        grid.Column(3).Last().Should().Be("More");
        grid.NumberAt(2, 5).Should().BeApproximately(5 / 8.0, Tolerance);
    }

    [Fact]
    public void Histogram_WithoutBinRange_UsesSqrtCountEqualWidthBinsFromMinimum()
    {
        var data = Enumerable.Range(0, 29).Select(i => 204.0 + i * (171.0 / 28)).ToArray();
        var grid = AnalysisToolPakEngine.Histogram(Columns(data), null, new HistogramOptions()).Grid();

        Enumerable.Range(1, 5).Select(r => Math.Round(grid.NumberAt(r, 0), 6)).Should().Equal(204, 238.2, 272.4, 306.6, 340.8);
        grid.TextAt(6, 0).Should().Be("More");
    }

    [Fact]
    public void AnovaSingleFactor_MatchesHandComputedTableAndExcelLayout()
    {
        var grid = AnalysisToolPakEngine.AnovaSingleFactor(Columns(A, B, C), new AnovaSingleFactorOptions()).Grid();

        grid.Column(0).Should().Equal(
            "Anova: Single Factor", "", "SUMMARY", "Groups", "Column 1", "Column 2", "Column 3", "", "",
            "ANOVA", "Source of Variation", "Between Groups", "Within Groups", "", "Total");
        grid.Column(1, 3).Take(1).Should().Equal("Count");
        Enumerable.Range(1, 6).Select(c => grid.TextAt(10, c)).Should().Equal("SS", "df", "MS", "F", "P-value", "F crit");

        var all = A.Concat(B).Concat(C).ToArray();
        var grand = all.Average();
        var ssb = new[] { A, B, C }.Sum(g => g.Length * Math.Pow(g.Average() - grand, 2));
        var ssw = new[] { A, B, C }.Sum(g => g.Sum(v => Math.Pow(v - g.Average(), 2)));
        grid.NumberAt(11, 1).Should().BeApproximately(ssb, 1e-9);
        grid.NumberAt(12, 1).Should().BeApproximately(ssw, 1e-9);
        grid.NumberAt(11, 2).Should().Be(2);
        grid.NumberAt(12, 2).Should().Be(21);
        var f = ssb / 2 / (ssw / 21);
        grid.NumberAt(11, 4).Should().BeApproximately(f, 1e-9);
        grid.NumberAt(11, 5).Should().BeApproximately(Excel($"F.DIST.RT({f},2,21)"), 1e-12);
        grid.NumberAt(11, 6).Should().BeApproximately(Excel("F.INV.RT(0.05,2,21)"), 1e-9);
        grid.NumberAt(14, 1).Should().BeApproximately(ssb + ssw, 1e-9);
        grid.NumberAt(14, 2).Should().Be(23);
    }

    [Fact]
    public void AnovaTwoFactorWithoutReplication_PartitionsRowsColumnsAndError()
    {
        var input = Columns(A, B, C);
        var grid = AnalysisToolPakEngine.AnovaTwoFactorWithoutReplication(input, new AnovaTwoFactorWithoutReplicationOptions()).Grid();

        grid.TextAt(0, 0).Should().Be("Anova: Two-Factor Without Replication");
        grid.TextAt(3, 0).Should().Be("Row 1");
        grid.TextAt(12, 0).Should().Be("Column 1");
        var anova = grid.RowOf("ANOVA");
        grid.Column(0, anova).Should().Equal("ANOVA", "Source of Variation", "Rows", "Columns", "Error", "", "Total");
        var rows = grid.NumberAt(anova + 2, 1);
        var cols = grid.NumberAt(anova + 3, 1);
        var error = grid.NumberAt(anova + 4, 1);
        (rows + cols + error).Should().BeApproximately(grid.NumberAt(anova + 6, 1), 1e-9);
        grid.NumberAt(anova + 4, 2).Should().Be(14);
    }

    [Fact]
    public void AnovaTwoFactorWithReplication_ProducesSampleColumnsInteractionWithin()
    {
        var input = AnalysisRangeData.FromRows(
            [null, "Low", "High"],
            ["Male", 4, 7],
            [null, 5, 8],
            [null, 6, 9],
            ["Female", 3, 9],
            [null, 4, 10],
            [null, 5, 12]);
        var grid = AnalysisToolPakEngine.AnovaTwoFactorWithReplication(input, new AnovaTwoFactorWithReplicationOptions(3)).Grid();

        grid.TextAt(2, 1).Should().Be("Low");
        grid.TextAt(2, 3).Should().Be("Total");
        grid.TextAt(3, 0).Should().Be("Male");
        grid.Column(0, 4).Take(4).Should().Equal("Count", "Sum", "Average", "Variance");
        grid.NumberAt(4, 3).Should().Be(6);
        var anova = grid.RowOf("ANOVA");
        grid.Column(0, anova + 2).Take(5).Should().Equal("Sample", "Columns", "Interaction", "Within", "");
        // Hand check: cell means 5, 8, 4, 10.33.. ; grand mean 6.8333.
        grid.NumberAt(anova + 3, 1).Should().BeApproximately(6 * Math.Pow(4.5 - 41.0 / 6, 2) + 6 * Math.Pow(55.0 / 6 - 41.0 / 6, 2), 1e-9);
        grid.NumberAt(anova + 5, 1).Should().BeApproximately(2 + 2 + 2 + 2 * 7.0 / 3 * 1, 1e-9);
        grid.NumberAt(anova + 5, 2).Should().Be(8);
        grid.NumberAt(anova + 7, 2).Should().Be(11);
    }

    [Fact]
    public void CorrelationAndCovariance_AreLowerTriangularMatrices()
    {
        var corr = AnalysisToolPakEngine.Correlation(Columns(A, B, C), new MatrixOptions()).Grid();
        corr.TextAt(0, 1).Should().Be("Column 1");
        corr.TextAt(3, 0).Should().Be("Column 3");
        corr.NumberAt(1, 1).Should().Be(1);
        corr.NumberAt(2, 1).Should().BeApproximately(Excel("CORREL(A1:A8,B1:B8)", A, B), 1e-12);
        corr[1, 2].Kind.Should().Be(AnalysisOutputCellKind.Blank);

        var cov = AnalysisToolPakEngine.Covariance(Columns(A, B, C), new MatrixOptions()).Grid();
        cov.NumberAt(1, 1).Should().BeApproximately(Excel("VAR.P(A1:A8)", A), 1e-12);
        cov.NumberAt(3, 2).Should().BeApproximately(Excel("COVARIANCE.P(A1:A8,B1:B8)", B, C), 1e-12);
    }

    [Fact]
    public void TTestPaired_MatchesTTestFunction()
    {
        var grid = AnalysisToolPakEngine.TTestPaired(Columns(A), Columns(B), new TwoSampleTestOptions()).Grid();

        grid.Column(0).Should().Equal(
            "t-Test: Paired Two Sample for Means", "", "", "Mean", "Variance", "Observations", "Pearson Correlation",
            "Hypothesized Mean Difference", "df", "t Stat", "P(T<=t) one-tail", "t Critical one-tail",
            "P(T<=t) two-tail", "t Critical two-tail");
        grid.TextAt(2, 1).Should().Be("Variable 1");
        grid.NumberAt(8, 1).Should().Be(7);
        grid.NumberAt(10, 1).Should().BeApproximately(Excel("T.TEST(A1:A8,B1:B8,1,1)", A, B), 1e-12);
        grid.NumberAt(12, 1).Should().BeApproximately(Excel("T.TEST(A1:A8,B1:B8,2,1)", A, B), 1e-12);
        grid.NumberAt(11, 1).Should().BeApproximately(Excel("T.INV(0.95,7)"), 1e-9);
        grid.NumberAt(13, 1).Should().BeApproximately(Excel("T.INV.2T(0.05,7)"), 1e-9);
    }

    [Fact]
    public void TTestEqualAndUnequal_MatchTTestFunctionAndRoundWelchDf()
    {
        var equal = AnalysisToolPakEngine.TTestEqualVariances(Columns(A), Columns(C), new TwoSampleTestOptions()).Grid();
        equal.TextAt(6, 0).Should().Be("Pooled Variance");
        equal.NumberAt(8, 1).Should().Be(14);
        equal.NumberAt(12, 1).Should().BeApproximately(Excel("T.TEST(A1:A8,B1:B8,2,2)", A, C), 1e-12);

        var shortC = C.Take(5).ToArray();
        var unequal = AnalysisToolPakEngine.TTestUnequalVariances(Columns(A), Columns(shortC), new TwoSampleTestOptions()).Grid();
        unequal.TextAt(7, 0).Should().Be("df");
        var df = unequal.NumberAt(7, 1);
        df.Should().Be(Math.Round(df));
        var t = unequal.NumberAt(8, 1);
        unequal.NumberAt(9, 1).Should().BeApproximately(Excel($"T.DIST.RT({Math.Abs(t)},{df})"), 1e-12);
    }

    [Fact]
    public void FTestAndZTest_MatchWorksheetFunctions()
    {
        var f = AnalysisToolPakEngine.FTest(Columns(A), Columns(C), new TwoSampleTestOptions()).Grid();
        f.TextAt(0, 0).Should().Be("F-Test Two-Sample for Variances");
        f.Column(0, 3).Should().Equal("Mean", "Variance", "Observations", "df", "F", "P(F<=f) one-tail", "F Critical one-tail");
        f.NumberAt(8, 1).Should().BeApproximately(Excel("F.TEST(A1:A8,B1:B8)/2", A, C), 1e-12);

        var z = AnalysisToolPakEngine.ZTest(Columns(A), Columns(B), new TwoSampleTestOptions(Variable1Variance: 4, Variable2Variance: 5)).Grid();
        z.TextAt(4, 0).Should().Be("Known Variance");
        var zStat = z.NumberAt(7, 1);
        zStat.Should().BeApproximately((A.Average() - B.Average()) / Math.Sqrt(4.0 / 8 + 5.0 / 8), 1e-12);
        z.NumberAt(8, 1).Should().BeApproximately(Excel($"1-NORM.S.DIST({Math.Abs(zStat)},TRUE)"), 1e-12);
        z.NumberAt(11, 1).Should().BeApproximately(Excel("NORM.S.INV(0.975)"), 1e-12);
    }

    [Fact]
    public void Regression_MatchesLinestAndLaysOutSummaryOutput()
    {
        double[] y = [3, 5, 7, 6, 9, 11, 12, 14];
        double[] x1 = [1, 2, 3, 4, 5, 6, 7, 8];
        double[] x2 = [2, 1, 4, 3, 6, 5, 8, 9];
        var grid = AnalysisToolPakEngine.Regression(Columns(y), Columns(x1, x2), new RegressionOptions(
            ConfidenceLevelPercent: 90, Residuals: true, StandardizedResiduals: true, NormalProbabilityPlots: true)).Grid();

        grid.Column(0).Take(20).Should().Equal(
            "SUMMARY OUTPUT", "", "Regression Statistics", "Multiple R", "R Square", "Adjusted R Square", "Standard Error",
            "Observations", "", "ANOVA", "", "Regression", "Residual", "Total", "", "", "Intercept", "X Variable 1", "X Variable 2", "");
        Enumerable.Range(1, 8).Select(c => grid.TextAt(15, c)).Should().Equal(
            "Coefficients", "Standard Error", "t Stat", "P-value", "Lower 95%", "Upper 95%", "Lower 90.0%", "Upper 90.0%");

        // LINEST returns coefficients right-to-left: {b2, b1, b0}.
        grid.NumberAt(16, 1).Should().BeApproximately(Excel("INDEX(LINEST(A1:A8,B1:C8,TRUE,TRUE),1,3)", y, x1, x2), 1e-9);
        grid.NumberAt(17, 1).Should().BeApproximately(Excel("INDEX(LINEST(A1:A8,B1:C8,TRUE,TRUE),1,2)", y, x1, x2), 1e-9);
        grid.NumberAt(18, 2).Should().BeApproximately(Excel("INDEX(LINEST(A1:A8,B1:C8,TRUE,TRUE),2,1)", y, x1, x2), 1e-9);
        grid.NumberAt(4, 1).Should().BeApproximately(Excel("INDEX(LINEST(A1:A8,B1:C8,TRUE,TRUE),3,1)", y, x1, x2), 1e-9);
        grid.NumberAt(11, 4).Should().BeApproximately(Excel("INDEX(LINEST(A1:A8,B1:C8,TRUE,TRUE),4,1)", y, x1, x2), 1e-7);
        grid.NumberAt(12, 1).Should().Be(5);

        var residualTitle = grid.RowOf("RESIDUAL OUTPUT");
        residualTitle.Should().Be(22);
        grid.TextAt(residualTitle + 2, 1).Should().Be("Predicted Y");
        grid.TextAt(residualTitle + 2, 3).Should().Be("Standard Residuals");
        grid.TextAt(residualTitle, 5).Should().Be("PROBABILITY OUTPUT");
        grid.NumberAt(residualTitle + 3, 5).Should().Be(6.25);
        grid.NumberAt(residualTitle + 3, 6).Should().Be(3);
        var residualSum = Enumerable.Range(residualTitle + 3, 8).Sum(r => grid.NumberAt(r, 2));
        residualSum.Should().BeApproximately(0, 1e-9);
    }

    [Fact]
    public void Regression_ConstantIsZero_ShowsNaForIntercept()
    {
        double[] y = [2, 4.1, 5.9, 8.2];
        double[] x = [1, 2, 3, 4];
        var grid = AnalysisToolPakEngine.Regression(Columns(y), Columns(x), new RegressionOptions(ConstantIsZero: true)).Grid();

        grid.NumberAt(16, 1).Should().Be(0);
        grid[16, 2].Should().Be(AnalysisOutputCell.NotAvailable);
        grid.NumberAt(17, 1).Should().BeApproximately(Excel("INDEX(LINEST(A1:A4,B1:B4,FALSE,TRUE),1,1)", y, x), 1e-9);
        grid.NumberAt(13, 1).Should().Be(4, "total df is n without an intercept");
    }

    [Fact]
    public void Regression_CollinearInput_ReportsExcelMessage()
    {
        double[] x = [1, 2, 3, 4, 5];
        var result = AnalysisToolPakEngine.Regression(Columns([1, 3, 2, 5, 4]), Columns(x, x.Select(v => v * 2).ToArray()), new RegressionOptions());

        result.ErrorMessage.Should().Be(AnalysisToolPakEngine.RegressionFailedMessage);
    }

    [Fact]
    public void MovingAverage_WritesAverageAndStandardErrorFormulas()
    {
        var input = new AnalysisRangeData(new ScalarValue[,] { { new TextValue("Sales") }, { new NumberValue(1) }, { new NumberValue(2) }, { new NumberValue(3) }, { new NumberValue(4) }, { new NumberValue(5) } }, startRow: 1, startColumn: 1);
        var grid = AnalysisToolPakEngine.MovingAverage(input, new MovingAverageOptions(Interval: 2, Labels: true, StandardErrors: true), outputRow: 2, outputColumn: 3).Grid();

        grid.RowCount.Should().Be(5);
        grid[0, 0].Should().Be(AnalysisOutputCell.NotAvailable);
        grid[1, 0].Text.Should().Be("AVERAGE(A2:A3)");
        grid[4, 0].Text.Should().Be("AVERAGE(A5:A6)");
        grid[1, 1].Should().Be(AnalysisOutputCell.NotAvailable);
        grid[2, 1].Text.Should().Be("SQRT(SUMXMY2(A3:A4,C3:C4)/2)");
        grid[1, 0].NumericValue.Should().Be(1.5, "chart output plots the forecast before the sheet recalculates");
        grid[4, 0].NumericValue.Should().Be(4.5);
        grid[0, 0].NumericValue.Should().BeNull();
    }

    [Fact]
    public void ExponentialSmoothing_WritesDampedFormulas()
    {
        var input = AnalysisRangeData.FromNumbers(new double?[,] { { 3 }, { 5 }, { 9 }, { 20 } }, startRow: 4, startColumn: 2);
        var grid = AnalysisToolPakEngine.ExponentialSmoothing(input, new ExponentialSmoothingOptions(StandardErrors: true), outputRow: 4, outputColumn: 3).Grid();

        grid[0, 0].Should().Be(AnalysisOutputCell.NotAvailable);
        grid[1, 0].Text.Should().Be("B4");
        grid[2, 0].Text.Should().Be("0.7*B5+0.3*C5");
        grid[3, 0].Text.Should().Be("0.7*B6+0.3*C6");
        grid[2, 1].Should().Be(AnalysisOutputCell.NotAvailable);
        grid[3, 1].Text.Should().Be("SQRT(SUMXMY2(B5:B7,C5:C7)/3)");
        grid[1, 0].NumericValue.Should().Be(3);
        grid[2, 0].NumericValue.Should().BeApproximately(0.7 * 5 + 0.3 * 3, 1e-12);
        grid[3, 0].NumericValue.Should().BeApproximately(0.7 * 9 + 0.3 * (0.7 * 5 + 0.3 * 3), 1e-12);
    }

    [Fact]
    public void FormulasPointAtOtherSheetWhenInputComesFromIt()
    {
        var input = new AnalysisRangeData(new ScalarValue[,] { { new NumberValue(1) }, { new NumberValue(2) }, { new NumberValue(3) } }, 1, 1, "My Data");
        var grid = AnalysisToolPakEngine.MovingAverage(input, new MovingAverageOptions(), 1, 1).Grid();

        grid[2, 0].Text.Should().Be("AVERAGE('My Data'!A1:A3)");
    }

    [Fact]
    public void RankAndPercentile_SortsDescendingWithTiesSharingRank()
    {
        var grid = AnalysisToolPakEngine.RankAndPercentile(Columns([7, 9, 7, 3, 10]), new RankAndPercentileOptions()).Grid();

        Enumerable.Range(0, 4).Select(c => grid.TextAt(0, c)).Should().Equal("Point", "Column1", "Rank", "Percent");
        Enumerable.Range(1, 5).Select(r => grid.NumberAt(r, 0)).Should().Equal(5, 2, 1, 3, 4);
        Enumerable.Range(1, 5).Select(r => grid.NumberAt(r, 2)).Should().Equal(1, 2, 3, 3, 5);
        grid.NumberAt(3, 3).Should().BeApproximately(Excel("PERCENTRANK.INC(A1:A5,7)", [7, 9, 7, 3, 10]), 1e-12);
        grid[3, 3].NumberFormat.Should().Be("0.00%");
    }

    [Fact]
    public void Sampling_PeriodicTakesEveryNthValue()
    {
        var grid = AnalysisToolPakEngine.Sampling(Columns([1, 2, 3, 4, 5, 6, 7]), new SamplingOptions(SamplingMethod.Periodic, 3)).Grid();
        Enumerable.Range(0, grid.RowCount).Select(r => grid.NumberAt(r, 0)).Should().Equal(3, 6);

        var random = AnalysisToolPakEngine.Sampling(Columns([1, 2, 3]), new SamplingOptions(SamplingMethod.Random, 10, Seed: 7)).Grid();
        random.RowCount.Should().Be(10);
        Enumerable.Range(0, 10).Select(r => random.NumberAt(r, 0)).Should().OnlyContain(v => v >= 1 && v <= 3);
    }

    [Fact]
    public void RandomNumberGeneration_HonoursShapeSeedAndPattern()
    {
        var uniform = AnalysisToolPakEngine.RandomNumberGeneration(new RandomNumberGenerationOptions(3, 50, RandomDistribution.Uniform, Seed: 1, Between: 5, And: 6)).Grid();
        uniform.RowCount.Should().Be(50);
        uniform.ColumnCount.Should().Be(3);
        uniform.Cells.Select(c => c.Cell.Number).Should().OnlyContain(v => v >= 5 && v <= 6);
        var again = AnalysisToolPakEngine.RandomNumberGeneration(new RandomNumberGenerationOptions(3, 50, RandomDistribution.Uniform, Seed: 1, Between: 5, And: 6)).Grid();
        again.NumberAt(10, 1).Should().Be(uniform.NumberAt(10, 1));

        var patterned = AnalysisToolPakEngine.RandomNumberGeneration(new RandomNumberGenerationOptions(1, null, RandomDistribution.Patterned, From: 1, To: 3, Step: 1, RepeatEachNumber: 2, RepeatEachSequence: 2)).Grid();
        Enumerable.Range(0, patterned.RowCount).Select(r => patterned.NumberAt(r, 0)).Should().Equal(1, 1, 2, 2, 3, 3, 1, 1, 2, 2, 3, 3);

        var discrete = AnalysisToolPakEngine.RandomNumberGeneration(
            new RandomNumberGenerationOptions(1, 200, RandomDistribution.Discrete, Seed: 3),
            AnalysisRangeData.FromRows([10, 0.25], [20, 0.75])).Grid();
        discrete.Cells.Select(c => c.Cell.Number).Distinct().Should().BeSubsetOf([10.0, 20.0]);

        var bernoulli = AnalysisToolPakEngine.RandomNumberGeneration(new RandomNumberGenerationOptions(1, 100, RandomDistribution.Bernoulli, Seed: 3, P: 0.5)).Grid();
        Enumerable.Range(0, 100).Select(r => bernoulli[r, 0].Number).Should().OnlyContain(v => v == 0 || v == 1);
    }

    [Fact]
    public void FourierAnalysis_ProducesComplexTextAndInverts()
    {
        var grid = AnalysisToolPakEngine.FourierAnalysis(Columns([1, 2, 3, 4]), new FourierAnalysisOptions()).Grid();
        Enumerable.Range(0, 4).Select(r => grid.TextAt(r, 0)).Should().Equal("10", "-2+2i", "-2", "-2-2i");

        var back = AnalysisToolPakEngine.FourierAnalysis(
            AnalysisRangeData.FromRows(["10"], ["-2+2i"], ["-2"], ["-2-2i"]), new FourierAnalysisOptions(Inverse: true)).Grid();
        Enumerable.Range(0, 4).Select(r => back.TextAt(r, 0)).Should().Equal("1", "2", "3", "4");

        AnalysisToolPakEngine.FourierAnalysis(Columns([1, 2, 3]), new FourierAnalysisOptions()).Success.Should().BeFalse();
    }
}
