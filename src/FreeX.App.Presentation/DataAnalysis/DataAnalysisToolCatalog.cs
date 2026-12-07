using FreeX.Core.Calc.AnalysisToolPak;

namespace FreeX.App.Presentation.DataAnalysis;

/// <summary>The inputs and options a Data Analysis tool's dialog shows.</summary>
[Flags]
public enum DataAnalysisFields : long
{
    None = 0,
    InputRange = 1L << 0,
    SecondRange = 1L << 1,
    GroupedBy = 1L << 2,
    Labels = 1L << 3,
    Alpha = 1L << 4,
    ConfidenceLevel = 1L << 5,
    KthLargest = 1L << 6,
    KthSmallest = 1L << 7,
    SummaryStatistics = 1L << 8,
    Pareto = 1L << 9,
    CumulativePercentage = 1L << 10,
    ChartOutput = 1L << 11,
    RowsPerSample = 1L << 12,
    HypothesizedMeanDifference = 1L << 13,
    KnownVariances = 1L << 14,
    ConstantIsZero = 1L << 15,
    Residuals = 1L << 16,
    NormalProbability = 1L << 17,
    Interval = 1L << 18,
    StandardErrors = 1L << 19,
    DampingFactor = 1L << 20,
    SamplingMethod = 1L << 21,
    RandomGenerator = 1L << 22,
    Inverse = 1L << 23,
    Output = 1L << 24,
}

/// <summary>One entry in Excel's Data Analysis tool list.</summary>
public sealed record DataAnalysisToolDescriptor(
    AnalysisToolKind Kind,
    string DisplayName,
    string ResourceKey,
    DataAnalysisFields Fields,
    string InputRangeLabel = "Input Range:",
    string? SecondRangeLabel = null,
    double DefaultAlpha = 0.05)
{
    public bool Has(DataAnalysisFields field) => (Fields & field) == field;
}

public static class DataAnalysisToolCatalog
{
    private const DataAnalysisFields Common = DataAnalysisFields.InputRange | DataAnalysisFields.Output;

    /// <summary>The tools in the order Excel's Data Analysis list shows them.</summary>
    public static IReadOnlyList<DataAnalysisToolDescriptor> Tools { get; } =
    [
        new(AnalysisToolKind.AnovaSingleFactor, "Anova: Single Factor", "DataAnalysis_Tool_AnovaSingleFactor",
            Common | DataAnalysisFields.GroupedBy | DataAnalysisFields.Labels | DataAnalysisFields.Alpha),
        new(AnalysisToolKind.AnovaTwoFactorWithReplication, "Anova: Two-Factor With Replication", "DataAnalysis_Tool_AnovaTwoFactorWithReplication",
            Common | DataAnalysisFields.RowsPerSample | DataAnalysisFields.Alpha),
        new(AnalysisToolKind.AnovaTwoFactorWithoutReplication, "Anova: Two-Factor Without Replication", "DataAnalysis_Tool_AnovaTwoFactorWithoutReplication",
            Common | DataAnalysisFields.Labels | DataAnalysisFields.Alpha),
        new(AnalysisToolKind.Correlation, "Correlation", "DataAnalysis_Tool_Correlation",
            Common | DataAnalysisFields.GroupedBy | DataAnalysisFields.Labels),
        new(AnalysisToolKind.Covariance, "Covariance", "DataAnalysis_Tool_Covariance",
            Common | DataAnalysisFields.GroupedBy | DataAnalysisFields.Labels),
        new(AnalysisToolKind.DescriptiveStatistics, "Descriptive Statistics", "DataAnalysis_Tool_DescriptiveStatistics",
            Common | DataAnalysisFields.GroupedBy | DataAnalysisFields.Labels | DataAnalysisFields.SummaryStatistics
            | DataAnalysisFields.ConfidenceLevel | DataAnalysisFields.KthLargest | DataAnalysisFields.KthSmallest),
        new(AnalysisToolKind.ExponentialSmoothing, "Exponential Smoothing", "DataAnalysis_Tool_ExponentialSmoothing",
            Common | DataAnalysisFields.DampingFactor | DataAnalysisFields.Labels | DataAnalysisFields.ChartOutput | DataAnalysisFields.StandardErrors),
        new(AnalysisToolKind.FTestTwoSampleForVariances, "F-Test Two-Sample for Variances", "DataAnalysis_Tool_FTest",
            Common | DataAnalysisFields.SecondRange | DataAnalysisFields.Labels | DataAnalysisFields.Alpha,
            "Variable 1 Range:", "Variable 2 Range:"),
        new(AnalysisToolKind.FourierAnalysis, "Fourier Analysis", "DataAnalysis_Tool_FourierAnalysis",
            Common | DataAnalysisFields.Labels | DataAnalysisFields.Inverse),
        new(AnalysisToolKind.Histogram, "Histogram", "DataAnalysis_Tool_Histogram",
            Common | DataAnalysisFields.SecondRange | DataAnalysisFields.Labels | DataAnalysisFields.Pareto
            | DataAnalysisFields.CumulativePercentage | DataAnalysisFields.ChartOutput,
            "Input Range:", "Bin Range:"),
        new(AnalysisToolKind.MovingAverage, "Moving Average", "DataAnalysis_Tool_MovingAverage",
            Common | DataAnalysisFields.Labels | DataAnalysisFields.Interval | DataAnalysisFields.ChartOutput | DataAnalysisFields.StandardErrors),
        new(AnalysisToolKind.RandomNumberGeneration, "Random Number Generation", "DataAnalysis_Tool_RandomNumberGeneration",
            DataAnalysisFields.RandomGenerator | DataAnalysisFields.Output,
            "Input Range:", "Value and Probability Input Range:"),
        new(AnalysisToolKind.RankAndPercentile, "Rank and Percentile", "DataAnalysis_Tool_RankAndPercentile",
            Common | DataAnalysisFields.GroupedBy | DataAnalysisFields.Labels),
        new(AnalysisToolKind.Regression, "Regression", "DataAnalysis_Tool_Regression",
            Common | DataAnalysisFields.SecondRange | DataAnalysisFields.Labels | DataAnalysisFields.ConstantIsZero
            | DataAnalysisFields.ConfidenceLevel | DataAnalysisFields.Residuals | DataAnalysisFields.NormalProbability,
            "Input Y Range:", "Input X Range:"),
        new(AnalysisToolKind.Sampling, "Sampling", "DataAnalysis_Tool_Sampling",
            Common | DataAnalysisFields.Labels | DataAnalysisFields.SamplingMethod),
        new(AnalysisToolKind.TTestPairedTwoSampleForMeans, "t-Test: Paired Two Sample for Means", "DataAnalysis_Tool_TTestPaired",
            Common | DataAnalysisFields.SecondRange | DataAnalysisFields.HypothesizedMeanDifference | DataAnalysisFields.Labels | DataAnalysisFields.Alpha,
            "Variable 1 Range:", "Variable 2 Range:"),
        new(AnalysisToolKind.TTestTwoSampleAssumingEqualVariances, "t-Test: Two-Sample Assuming Equal Variances", "DataAnalysis_Tool_TTestEqual",
            Common | DataAnalysisFields.SecondRange | DataAnalysisFields.HypothesizedMeanDifference | DataAnalysisFields.Labels | DataAnalysisFields.Alpha,
            "Variable 1 Range:", "Variable 2 Range:"),
        new(AnalysisToolKind.TTestTwoSampleAssumingUnequalVariances, "t-Test: Two-Sample Assuming Unequal Variances", "DataAnalysis_Tool_TTestUnequal",
            Common | DataAnalysisFields.SecondRange | DataAnalysisFields.HypothesizedMeanDifference | DataAnalysisFields.Labels | DataAnalysisFields.Alpha,
            "Variable 1 Range:", "Variable 2 Range:"),
        new(AnalysisToolKind.ZTestTwoSampleForMeans, "z-Test: Two Sample for Means", "DataAnalysis_Tool_ZTest",
            Common | DataAnalysisFields.SecondRange | DataAnalysisFields.HypothesizedMeanDifference | DataAnalysisFields.KnownVariances
            | DataAnalysisFields.Labels | DataAnalysisFields.Alpha,
            "Variable 1 Range:", "Variable 2 Range:"),
    ];

    public static DataAnalysisToolDescriptor Get(AnalysisToolKind kind) => Tools.First(tool => tool.Kind == kind);
}
