using FreeX.Core.Calc.AnalysisToolPak;

namespace FreeX.App.Presentation.DataAnalysis;

public enum DataAnalysisControlKind
{
    /// <summary>A group caption ("Input", "Output options").</summary>
    Heading,

    /// <summary>A cell/range reference box with a worksheet picker button.</summary>
    Range,

    /// <summary>A plain text box (numbers, names).</summary>
    Text,

    /// <summary>A check box.</summary>
    Check,

    /// <summary>An option button with no box of its own ("New Workbook").</summary>
    Option,

    /// <summary>A check box followed by a text box that is only used while checked.</summary>
    CheckWithText,

    /// <summary>A group of mutually exclusive options; <see cref="DataAnalysisControl.Choices"/> lists them.</summary>
    Choice,

    /// <summary>A radio option followed by a box (Output Range / New Worksheet Ply, Period / Number of Samples).</summary>
    OptionWithText,

    /// <summary>A drop-down list (Random Number Generation's Distribution).</summary>
    DropDown,
}

public sealed record DataAnalysisChoice(string Id, string LabelKey, string Label);

/// <summary>
/// One row of a tool dialog. Label text carries an access key marker (<c>_</c>) like the rest of
/// FreeX's dialog strings; hosts resolve <see cref="LabelKey"/> and fall back to <see cref="Label"/>.
/// </summary>
public sealed record DataAnalysisControl(
    string Id,
    DataAnalysisControlKind Kind,
    string LabelKey,
    string Label,
    string? DefaultText = null,
    bool DefaultChecked = false,
    IReadOnlyList<DataAnalysisChoice>? Choices = null,
    string? OptionGroup = null,
    string? Suffix = null);

/// <summary>What the host read back from the dialog's controls, keyed by control id.</summary>
public sealed class DataAnalysisDialogValues
{
    public Dictionary<string, string?> Texts { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, bool> Checks { get; } = new(StringComparer.Ordinal);

    /// <summary>Selected choice id for Choice/DropDown controls and option groups.</summary>
    public Dictionary<string, string> Choices { get; } = new(StringComparer.Ordinal);

    public string? Text(string id) => Texts.TryGetValue(id, out var v) ? v : null;

    public bool Check(string id) => Checks.TryGetValue(id, out var v) && v;

    public string? Choice(string id) => Choices.TryGetValue(id, out var v) ? v : null;
}

/// <summary>
/// The Data Analysis dialogs in host-neutral form: the tool list, and per tool the rows of its
/// dialog in Excel's order (Input group, tool options, Output options). WPF and Avalonia render
/// these rows and hand the values back to <see cref="ToRequest"/>.
/// </summary>
public static class DataAnalysisDialogSchema
{
    public const string InputRange = "InputRange";
    public const string SecondRange = "SecondRange";
    public const string GroupedBy = "GroupedBy";
    public const string Labels = "Labels";
    public const string Alpha = "Alpha";
    public const string SummaryStatistics = "SummaryStatistics";
    public const string ConfidenceLevel = "ConfidenceLevel";
    public const string KthLargest = "KthLargest";
    public const string KthSmallest = "KthSmallest";
    public const string Pareto = "Pareto";
    public const string Cumulative = "Cumulative";
    public const string ChartOutput = "ChartOutput";
    public const string RowsPerSample = "RowsPerSample";
    public const string HypothesizedMeanDifference = "HypothesizedMeanDifference";
    public const string Variable1Variance = "Variable1Variance";
    public const string Variable2Variance = "Variable2Variance";
    public const string ConstantIsZero = "ConstantIsZero";
    public const string Residuals = "Residuals";
    public const string StandardizedResiduals = "StandardizedResiduals";
    public const string ResidualPlots = "ResidualPlots";
    public const string LineFitPlots = "LineFitPlots";
    public const string NormalProbabilityPlots = "NormalProbabilityPlots";
    public const string Interval = "Interval";
    public const string StandardErrors = "StandardErrors";
    public const string DampingFactor = "DampingFactor";
    public const string SamplingGroup = "SamplingMethod";
    public const string Period = "Period";
    public const string RandomSamples = "RandomSamples";
    public const string NumberOfVariables = "NumberOfVariables";
    public const string NumberOfRandomNumbers = "NumberOfRandomNumbers";
    public const string Distribution = "Distribution";
    public const string Parameter = "Parameter";
    public const string RandomSeed = "RandomSeed";
    public const string Inverse = "Inverse";
    public const string OutputGroup = "Output";
    public const string OutputRange = "OutputRange";
    public const string NewWorksheet = "NewWorksheet";
    public const string NewWorkbook = "NewWorkbook";
    public const string Columns = "Columns";
    public const string Rows = "Rows";

    /// <summary>Patterned has the most parameters (five); hosts create this many parameter rows.</summary>
    public const int MaxDistributionParameters = 5;

    public const string PickerTitleKey = "DataAnalysis_Title";
    public const string PickerTitle = "Data Analysis";
    public const string PickerListLabelKey = "DataAnalysis_ToolsLabel";
    public const string PickerListLabel = "_Analysis Tools";

    public static IReadOnlyList<DataAnalysisChoice> Distributions { get; } =
    [
        new(nameof(RandomDistribution.Uniform), "DataAnalysis_Distribution_Uniform", "Uniform"),
        new(nameof(RandomDistribution.Normal), "DataAnalysis_Distribution_Normal", "Normal"),
        new(nameof(RandomDistribution.Bernoulli), "DataAnalysis_Distribution_Bernoulli", "Bernoulli"),
        new(nameof(RandomDistribution.Binomial), "DataAnalysis_Distribution_Binomial", "Binomial"),
        new(nameof(RandomDistribution.Poisson), "DataAnalysis_Distribution_Poisson", "Poisson"),
        new(nameof(RandomDistribution.Patterned), "DataAnalysis_Distribution_Patterned", "Patterned"),
        new(nameof(RandomDistribution.Discrete), "DataAnalysis_Distribution_Discrete", "Discrete"),
    ];

    /// <summary>
    /// The parameter rows Excel shows for a distribution: (label key, English label, default).
    /// Discrete uses the second range row instead of parameters.
    /// </summary>
    public static IReadOnlyList<(string LabelKey, string Label, string Default)> DistributionParameters(RandomDistribution distribution) => distribution switch
    {
        RandomDistribution.Uniform => [("DataAnalysis_Param_Between", "Bet_ween", "0"), ("DataAnalysis_Param_And", "an_d", "1")],
        RandomDistribution.Normal => [("DataAnalysis_Param_Mean", "M_ean =", "0"), ("DataAnalysis_Param_StandardDeviation", "_Standard deviation =", "1")],
        RandomDistribution.Bernoulli => [("DataAnalysis_Param_P", "p Val_ue =", "0.5")],
        RandomDistribution.Binomial => [("DataAnalysis_Param_P", "p Val_ue =", "0.5"), ("DataAnalysis_Param_Trials", "Number of tria_ls =", "1")],
        RandomDistribution.Poisson => [("DataAnalysis_Param_Lambda", "_Lambda =", "1")],
        RandomDistribution.Patterned =>
        [
            ("DataAnalysis_Param_From", "F_rom", "1"),
            ("DataAnalysis_Param_To", "_to", "1"),
            ("DataAnalysis_Param_Step", "in steps o_f", "1"),
            ("DataAnalysis_Param_RepeatNumber", "repeating each n_umber", "1"),
            ("DataAnalysis_Param_RepeatSequence", "repeating the se_quence", "1"),
        ],
        _ => [],
    };

    public static IReadOnlyList<DataAnalysisControl> Build(AnalysisToolKind kind)
    {
        var tool = DataAnalysisToolCatalog.Get(kind);
        var rows = new List<DataAnalysisControl>
        {
            new("InputHeading", DataAnalysisControlKind.Heading, "DataAnalysis_InputGroup", "Input"),
        };

        if (kind == AnalysisToolKind.RandomNumberGeneration)
        {
            rows.Add(new(NumberOfVariables, DataAnalysisControlKind.Text, "DataAnalysis_NumberOfVariables", "Number of _Variables:"));
            rows.Add(new(NumberOfRandomNumbers, DataAnalysisControlKind.Text, "DataAnalysis_NumberOfRandomNumbers", "Number of Random Num_bers:"));
            rows.Add(new(Distribution, DataAnalysisControlKind.DropDown, "DataAnalysis_Distribution", "Dis_tribution:", nameof(RandomDistribution.Uniform), Choices: Distributions));
            rows.Add(new("ParametersHeading", DataAnalysisControlKind.Heading, "DataAnalysis_ParametersGroup", "Parameters"));
            for (var i = 0; i < MaxDistributionParameters; i++)
                rows.Add(new(Parameter + i, DataAnalysisControlKind.Text, string.Empty, string.Empty));
            rows.Add(new(SecondRange, DataAnalysisControlKind.Range, "DataAnalysis_ValueProbabilityRange", "Value and Probability Input Range:"));
            rows.Add(new(RandomSeed, DataAnalysisControlKind.Text, "DataAnalysis_RandomSeed", "_Random Seed:"));
        }
        else
        {
            rows.Add(new(InputRange, DataAnalysisControlKind.Range, RangeLabelKey(tool.InputRangeLabel), Accelerate(tool.InputRangeLabel)));
            if (tool.Has(DataAnalysisFields.SecondRange))
                rows.Add(new(SecondRange, DataAnalysisControlKind.Range, RangeLabelKey(tool.SecondRangeLabel!), Accelerate(tool.SecondRangeLabel!)));
        }

        if (tool.Has(DataAnalysisFields.GroupedBy))
        {
            rows.Add(new(GroupedBy, DataAnalysisControlKind.Choice, "DataAnalysis_GroupedBy", "Grouped By:", Columns, Choices:
            [
                new(Columns, "DataAnalysis_GroupedByColumns", "_Columns"),
                new(Rows, "DataAnalysis_GroupedByRows", "_Rows"),
            ]));
        }

        if (tool.Has(DataAnalysisFields.RowsPerSample))
            rows.Add(new(RowsPerSample, DataAnalysisControlKind.Text, "DataAnalysis_RowsPerSample", "_Rows per sample:"));
        if (tool.Has(DataAnalysisFields.HypothesizedMeanDifference))
            rows.Add(new(HypothesizedMeanDifference, DataAnalysisControlKind.Text, "DataAnalysis_HypothesizedMeanDifference", "Hypoth_esized Mean Difference:"));
        if (tool.Has(DataAnalysisFields.KnownVariances))
        {
            rows.Add(new(Variable1Variance, DataAnalysisControlKind.Text, "DataAnalysis_Variable1Variance", "Variable 1 _Variance (known):"));
            rows.Add(new(Variable2Variance, DataAnalysisControlKind.Text, "DataAnalysis_Variable2Variance", "Variable 2 V_ariance (known):"));
        }

        if (tool.Has(DataAnalysisFields.DampingFactor))
            rows.Add(new(DampingFactor, DataAnalysisControlKind.Text, "DataAnalysis_DampingFactor", "_Damping factor:"));
        if (tool.Has(DataAnalysisFields.Labels))
            rows.Add(new(Labels, DataAnalysisControlKind.Check, LabelsKey(kind), LabelsText(kind)));
        if (tool.Has(DataAnalysisFields.Interval))
            rows.Add(new(Interval, DataAnalysisControlKind.Text, "DataAnalysis_Interval", "I_nterval:"));
        if (tool.Has(DataAnalysisFields.Alpha))
            rows.Add(new(Alpha, DataAnalysisControlKind.Text, "DataAnalysis_Alpha", "_Alpha:", "0.05"));
        if (tool.Has(DataAnalysisFields.ConstantIsZero))
            rows.Add(new(ConstantIsZero, DataAnalysisControlKind.Check, "DataAnalysis_ConstantIsZero", "Constant is _Zero"));
        if (kind == AnalysisToolKind.Regression)
            rows.Add(new(ConfidenceLevel, DataAnalysisControlKind.CheckWithText, "DataAnalysis_ConfidenceLevel", "Con_fidence Level:", "95", Suffix: "%"));
        if (tool.Has(DataAnalysisFields.SamplingMethod))
        {
            rows.Add(new("SamplingHeading", DataAnalysisControlKind.Heading, "DataAnalysis_SamplingMethodGroup", "Sampling Method"));
            rows.Add(new(Period, DataAnalysisControlKind.OptionWithText, "DataAnalysis_Periodic", "Per_iodic  Period:", DefaultChecked: true, OptionGroup: SamplingGroup));
            rows.Add(new(RandomSamples, DataAnalysisControlKind.OptionWithText, "DataAnalysis_RandomSamples", "Rando_m  Number of Samples:", OptionGroup: SamplingGroup));
        }

        if (tool.Has(DataAnalysisFields.Inverse))
            rows.Add(new(Inverse, DataAnalysisControlKind.Check, "DataAnalysis_Inverse", "In_verse"));

        rows.Add(new("OutputHeading", DataAnalysisControlKind.Heading, "DataAnalysis_OutputGroup", "Output options"));
        rows.Add(new(OutputRange, DataAnalysisControlKind.OptionWithText, "DataAnalysis_OutputRange", "_Output Range:", DefaultChecked: true, OptionGroup: OutputGroup));
        // Moving Average and Exponential Smoothing write formulas aligned with their input, so
        // Excel offers them an output range only.
        if (kind is not (AnalysisToolKind.MovingAverage or AnalysisToolKind.ExponentialSmoothing))
        {
            rows.Add(new(NewWorksheet, DataAnalysisControlKind.OptionWithText, "DataAnalysis_NewWorksheet", "New Worksheet _Ply:", OptionGroup: OutputGroup));
            rows.Add(new(NewWorkbook, DataAnalysisControlKind.Option, "DataAnalysis_NewWorkbook", "New _Workbook", OptionGroup: OutputGroup));
        }

        if (tool.Has(DataAnalysisFields.SummaryStatistics))
        {
            rows.Add(new(SummaryStatistics, DataAnalysisControlKind.Check, "DataAnalysis_SummaryStatistics", "_Summary statistics"));
            rows.Add(new(ConfidenceLevel, DataAnalysisControlKind.CheckWithText, "DataAnalysis_ConfidenceLevelForMean", "Co_nfidence Level for Mean:", "95", Suffix: "%"));
            rows.Add(new(KthLargest, DataAnalysisControlKind.CheckWithText, "DataAnalysis_KthLargest", "Kth L_argest:", "1"));
            rows.Add(new(KthSmallest, DataAnalysisControlKind.CheckWithText, "DataAnalysis_KthSmallest", "Kth S_mallest:", "1"));
        }

        if (tool.Has(DataAnalysisFields.Residuals))
        {
            rows.Add(new("ResidualsHeading", DataAnalysisControlKind.Heading, "DataAnalysis_ResidualsGroup", "Residuals"));
            rows.Add(new(Residuals, DataAnalysisControlKind.Check, "DataAnalysis_Residuals", "_Residuals"));
            rows.Add(new(StandardizedResiduals, DataAnalysisControlKind.Check, "DataAnalysis_StandardizedResiduals", "Standardi_zed Residuals"));
            rows.Add(new(ResidualPlots, DataAnalysisControlKind.Check, "DataAnalysis_ResidualPlots", "Resi_dual Plots"));
            rows.Add(new(LineFitPlots, DataAnalysisControlKind.Check, "DataAnalysis_LineFitPlots", "L_ine Fit Plots"));
        }

        if (tool.Has(DataAnalysisFields.NormalProbability))
        {
            rows.Add(new("NormalProbabilityHeading", DataAnalysisControlKind.Heading, "DataAnalysis_NormalProbabilityGroup", "Normal Probability"));
            rows.Add(new(NormalProbabilityPlots, DataAnalysisControlKind.Check, "DataAnalysis_NormalProbabilityPlots", "_Normal Probability Plots"));
        }

        if (tool.Has(DataAnalysisFields.Pareto))
            rows.Add(new(Pareto, DataAnalysisControlKind.Check, "DataAnalysis_Pareto", "P_areto (sorted histogram)"));
        if (tool.Has(DataAnalysisFields.CumulativePercentage))
            rows.Add(new(Cumulative, DataAnalysisControlKind.Check, "DataAnalysis_CumulativePercentage", "Cumulative Percen_tage"));
        if (tool.Has(DataAnalysisFields.ChartOutput))
            rows.Add(new(ChartOutput, DataAnalysisControlKind.Check, "DataAnalysis_ChartOutput", "_Chart Output"));
        if (tool.Has(DataAnalysisFields.StandardErrors))
            rows.Add(new(StandardErrors, DataAnalysisControlKind.Check, "DataAnalysis_StandardErrors", "_Standard Errors"));

        return rows;
    }

    /// <summary>Turns what the host read from the controls into a planner request.</summary>
    public static DataAnalysisRequest ToRequest(AnalysisToolKind kind, DataAnalysisDialogValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var distribution = Enum.TryParse<RandomDistribution>(values.Choice(Distribution), out var d) ? d : RandomDistribution.Uniform;
        var sampling = values.Choice(SamplingGroup) == RandomSamples ? SamplingMethod.Random : SamplingMethod.Periodic;
        return new DataAnalysisRequest(kind)
        {
            InputRange = values.Text(InputRange),
            SecondRange = values.Text(SecondRange),
            Grouping = values.Choice(GroupedBy) == Rows ? AnalysisGrouping.Rows : AnalysisGrouping.Columns,
            Labels = values.Check(Labels),
            Alpha = values.Text(Alpha),
            SummaryStatistics = values.Check(SummaryStatistics),
            ConfidenceLevel = values.Check(ConfidenceLevel),
            ConfidenceLevelPercent = values.Text(ConfidenceLevel),
            KthLargest = values.Check(KthLargest),
            KthLargestValue = values.Text(KthLargest),
            KthSmallest = values.Check(KthSmallest),
            KthSmallestValue = values.Text(KthSmallest),
            Pareto = values.Check(Pareto),
            CumulativePercentage = values.Check(Cumulative),
            ChartOutput = values.Check(ChartOutput),
            RowsPerSample = values.Text(RowsPerSample),
            HypothesizedMeanDifference = values.Text(HypothesizedMeanDifference),
            Variable1Variance = values.Text(Variable1Variance),
            Variable2Variance = values.Text(Variable2Variance),
            ConstantIsZero = values.Check(ConstantIsZero),
            Residuals = values.Check(Residuals),
            StandardizedResiduals = values.Check(StandardizedResiduals),
            ResidualPlots = values.Check(ResidualPlots),
            LineFitPlots = values.Check(LineFitPlots),
            NormalProbabilityPlots = values.Check(NormalProbabilityPlots),
            Interval = values.Text(Interval),
            StandardErrors = values.Check(StandardErrors),
            DampingFactor = values.Text(DampingFactor),
            SamplingMethod = sampling,
            SamplingValue = values.Text(sampling == SamplingMethod.Random ? RandomSamples : Period),
            NumberOfVariables = values.Text(NumberOfVariables),
            NumberOfRandomNumbers = values.Text(NumberOfRandomNumbers),
            Distribution = distribution,
            DistributionParameters = Enumerable.Range(0, MaxDistributionParameters).Select(i => values.Text(Parameter + i)).ToArray(),
            RandomSeed = values.Text(RandomSeed),
            Inverse = values.Check(Inverse),
            OutputMode = values.Choice(OutputGroup) switch
            {
                NewWorksheet => DataAnalysisOutputMode.NewWorksheet,
                NewWorkbook => DataAnalysisOutputMode.NewWorkbook,
                _ => DataAnalysisOutputMode.OutputRange,
            },
            OutputRange = values.Text(OutputRange),
            NewWorksheetName = values.Text(NewWorksheet),
        };
    }

    /// <summary>The control to focus after the planner rejects the input, by matching its message.</summary>
    public static string? FocusTargetFor(string? message)
    {
        if (string.IsNullOrEmpty(message))
            return null;
        if (message.StartsWith("Output Range", StringComparison.Ordinal))
            return OutputRange;
        if (message.StartsWith("Bin Range", StringComparison.Ordinal)
            || message.StartsWith("Variable 2", StringComparison.Ordinal)
            || message.StartsWith("Input X", StringComparison.Ordinal)
            || message.StartsWith("Value and Probability", StringComparison.Ordinal))
            return SecondRange;
        if (message.StartsWith("Alpha", StringComparison.Ordinal))
            return Alpha;
        return InputRange;
    }

    private static string RangeLabelKey(string label) => label switch
    {
        "Variable 1 Range:" => "DataAnalysis_Variable1Range",
        "Variable 2 Range:" => "DataAnalysis_Variable2Range",
        "Bin Range:" => "DataAnalysis_BinRange",
        "Input Y Range:" => "DataAnalysis_InputYRange",
        "Input X Range:" => "DataAnalysis_InputXRange",
        _ => "DataAnalysis_InputRange",
    };

    private static string Accelerate(string label) => label switch
    {
        "Variable 1 Range:" => "Variable _1 Range:",
        "Variable 2 Range:" => "Variable _2 Range:",
        "Bin Range:" => "_Bin Range:",
        "Input Y Range:" => "Input _Y Range:",
        "Input X Range:" => "Input _X Range:",
        _ => "_Input Range:",
    };

    private static string LabelsKey(AnalysisToolKind kind) => kind switch
    {
        AnalysisToolKind.Histogram or AnalysisToolKind.Regression or AnalysisToolKind.Sampling
            or AnalysisToolKind.TTestPairedTwoSampleForMeans or AnalysisToolKind.TTestTwoSampleAssumingEqualVariances
            or AnalysisToolKind.TTestTwoSampleAssumingUnequalVariances or AnalysisToolKind.ZTestTwoSampleForMeans
            or AnalysisToolKind.FTestTwoSampleForVariances or AnalysisToolKind.AnovaTwoFactorWithoutReplication
            or AnalysisToolKind.ExponentialSmoothing => "DataAnalysis_Labels",
        _ => "DataAnalysis_LabelsInFirstRow",
    };

    private static string LabelsText(AnalysisToolKind kind) =>
        LabelsKey(kind) == "DataAnalysis_Labels" ? "_Labels" : "_Labels in first row";

    /// <summary>Every resource key the dialogs use, with its English text, for the string catalog.</summary>
    public static IEnumerable<(string Key, string English)> AllStrings()
    {
        yield return (PickerTitleKey, PickerTitle);
        yield return (PickerListLabelKey, PickerListLabel);
        foreach (var tool in DataAnalysisToolCatalog.Tools)
            yield return (tool.ResourceKey, tool.DisplayName);
        foreach (var choice in Distributions)
            yield return (choice.LabelKey, choice.Label);
        foreach (var distribution in Enum.GetValues<RandomDistribution>())
            foreach (var (key, label, _) in DistributionParameters(distribution))
                yield return (key, label);
        foreach (var tool in DataAnalysisToolCatalog.Tools)
        {
            foreach (var control in Build(tool.Kind))
            {
                if (control.LabelKey.Length > 0)
                    yield return (control.LabelKey, control.Label);
                foreach (var choice in control.Choices ?? [])
                    yield return (choice.LabelKey, choice.Label);
            }
        }
    }
}
