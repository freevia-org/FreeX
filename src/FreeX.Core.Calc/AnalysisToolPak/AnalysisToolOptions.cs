namespace FreeX.Core.Calc.AnalysisToolPak;

/// <summary>The tools listed in Excel's Data Analysis dialog, in Excel's order.</summary>
public enum AnalysisToolKind
{
    AnovaSingleFactor,
    AnovaTwoFactorWithReplication,
    AnovaTwoFactorWithoutReplication,
    Correlation,
    Covariance,
    DescriptiveStatistics,
    ExponentialSmoothing,
    FTestTwoSampleForVariances,
    FourierAnalysis,
    Histogram,
    MovingAverage,
    RandomNumberGeneration,
    RankAndPercentile,
    Regression,
    Sampling,
    TTestPairedTwoSampleForMeans,
    TTestTwoSampleAssumingEqualVariances,
    TTestTwoSampleAssumingUnequalVariances,
    ZTestTwoSampleForMeans,
}

public sealed record DescriptiveStatisticsOptions(
    AnalysisGrouping Grouping = AnalysisGrouping.Columns,
    bool Labels = false,
    bool SummaryStatistics = true,
    double? ConfidenceLevelPercent = null,
    int? KthLargest = null,
    int? KthSmallest = null);

public sealed record HistogramOptions(
    bool Labels = false,
    bool Pareto = false,
    bool CumulativePercentage = false,
    bool ChartOutput = false);

public sealed record AnovaSingleFactorOptions(
    AnalysisGrouping Grouping = AnalysisGrouping.Columns,
    bool Labels = false,
    double Alpha = 0.05);

public sealed record AnovaTwoFactorWithReplicationOptions(int RowsPerSample, double Alpha = 0.05);

public sealed record AnovaTwoFactorWithoutReplicationOptions(bool Labels = false, double Alpha = 0.05);

public sealed record MatrixOptions(
    AnalysisGrouping Grouping = AnalysisGrouping.Columns,
    bool Labels = false);

public sealed record TwoSampleTestOptions(
    bool Labels = false,
    double Alpha = 0.05,
    double HypothesizedMeanDifference = 0,
    double Variable1Variance = 0,
    double Variable2Variance = 0);

public sealed record RegressionOptions(
    bool Labels = false,
    bool ConstantIsZero = false,
    double? ConfidenceLevelPercent = null,
    bool Residuals = false,
    bool StandardizedResiduals = false,
    bool ResidualPlots = false,
    bool LineFitPlots = false,
    bool NormalProbabilityPlots = false);

public sealed record MovingAverageOptions(
    int Interval = 3,
    bool Labels = false,
    bool ChartOutput = false,
    bool StandardErrors = false);

public sealed record ExponentialSmoothingOptions(
    double DampingFactor = 0.3,
    bool Labels = false,
    bool ChartOutput = false,
    bool StandardErrors = false);

public sealed record RankAndPercentileOptions(
    AnalysisGrouping Grouping = AnalysisGrouping.Columns,
    bool Labels = false);

public enum SamplingMethod
{
    Periodic,
    Random,
}

public sealed record SamplingOptions(
    SamplingMethod Method,
    int PeriodOrCount,
    bool Labels = false,
    int? Seed = null);

public enum RandomDistribution
{
    Uniform,
    Normal,
    Bernoulli,
    Binomial,
    Poisson,
    Patterned,
    Discrete,
}

/// <summary>
/// Random Number Generation settings. Parameters follow Excel's dialog per distribution:
/// Uniform (Between, And), Normal (Mean, StandardDeviation), Bernoulli (P), Binomial (P, Trials),
/// Poisson (Lambda), Patterned (From, To, Step, RepeatEachNumber, RepeatEachSequence),
/// Discrete (value and probability input range, passed separately).
/// </summary>
public sealed record RandomNumberGenerationOptions(
    int NumberOfVariables,
    int? NumberOfRandomNumbers,
    RandomDistribution Distribution,
    int? Seed = null,
    double Between = 0,
    double And = 1,
    double Mean = 0,
    double StandardDeviation = 1,
    double P = 0.5,
    int Trials = 1,
    double Lambda = 1,
    double From = 1,
    double To = 1,
    double Step = 1,
    int RepeatEachNumber = 1,
    int RepeatEachSequence = 1);

public sealed record FourierAnalysisOptions(bool Labels = false, bool Inverse = false);
