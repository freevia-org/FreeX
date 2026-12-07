using System.Globalization;
using FreeX.Core.Calc.AnalysisToolPak;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.DataAnalysis;

public enum DataAnalysisOutputMode
{
    OutputRange,
    NewWorksheet,

    /// <summary>A new workbook with the output on its first sheet at A1 (values only).</summary>
    NewWorkbook,
}

/// <summary>
/// What a Data Analysis tool dialog collected, as typed. Numbers stay text so both hosts share
/// one parser and the same validation messages.
/// </summary>
public sealed record DataAnalysisRequest(AnalysisToolKind Tool)
{
    public string? InputRange { get; init; }
    public string? SecondRange { get; init; }
    public AnalysisGrouping Grouping { get; init; } = AnalysisGrouping.Columns;
    public bool Labels { get; init; }
    public string? Alpha { get; init; }

    public bool SummaryStatistics { get; init; }
    public bool ConfidenceLevel { get; init; }
    public string? ConfidenceLevelPercent { get; init; } = "95";
    public bool KthLargest { get; init; }
    public string? KthLargestValue { get; init; } = "1";
    public bool KthSmallest { get; init; }
    public string? KthSmallestValue { get; init; } = "1";

    public bool Pareto { get; init; }
    public bool CumulativePercentage { get; init; }
    public bool ChartOutput { get; init; }

    public string? RowsPerSample { get; init; }
    public string? HypothesizedMeanDifference { get; init; }
    public string? Variable1Variance { get; init; }
    public string? Variable2Variance { get; init; }

    public bool ConstantIsZero { get; init; }
    public bool Residuals { get; init; }
    public bool StandardizedResiduals { get; init; }
    public bool ResidualPlots { get; init; }
    public bool LineFitPlots { get; init; }
    public bool NormalProbabilityPlots { get; init; }

    public string? Interval { get; init; }
    public bool StandardErrors { get; init; }
    public string? DampingFactor { get; init; }

    public SamplingMethod SamplingMethod { get; init; } = SamplingMethod.Periodic;
    public string? SamplingValue { get; init; }

    public string? NumberOfVariables { get; init; }
    public string? NumberOfRandomNumbers { get; init; }
    public RandomDistribution Distribution { get; init; } = RandomDistribution.Uniform;

    /// <summary>
    /// Distribution parameters in the order Excel's dialog shows them: Uniform (Between, And),
    /// Normal (Mean, Standard deviation), Bernoulli (p), Binomial (p, Number of trials),
    /// Poisson (Lambda), Patterned (From, To, in steps of, repeating each number, repeating the sequence).
    /// </summary>
    public IReadOnlyList<string?> DistributionParameters { get; init; } = [];

    public string? RandomSeed { get; init; }
    public bool Inverse { get; init; }

    public DataAnalysisOutputMode OutputMode { get; init; } = DataAnalysisOutputMode.OutputRange;
    public string? OutputRange { get; init; }
    public string? NewWorksheetName { get; init; }
}

public enum DataAnalysisPlanStatus
{
    Ready,
    InvalidInput,
    ToolFailed,
}

/// <summary>The outcome of validating and running a tool, ready to apply as one undoable command.</summary>
public sealed record DataAnalysisPlan(
    DataAnalysisPlanStatus Status,
    string? ErrorMessage,
    AnalysisToolResult? Result,
    AnalysisToolOutputCommand? Command,
    GridRange? OutputRange,
    bool OverwritesExistingData,
    bool CreatesNewWorkbook = false,
    string? ToolName = null)
{
    /// <summary>
    /// Ready to apply: <see cref="Command"/> writes into this workbook, or, for New Workbook output,
    /// the host opens a new workbook and writes <see cref="Result"/> there.
    /// </summary>
    public bool IsReady => Status == DataAnalysisPlanStatus.Ready && (Command is not null || (CreatesNewWorkbook && Result?.Output is not null));

    internal static DataAnalysisPlan Invalid(string message) =>
        new(DataAnalysisPlanStatus.InvalidInput, message, null, null, null, false);
}

public static class DataAnalysisPlanner
{
    public const string OverwritePromptFormat = "Output range will overwrite existing data. Press OK to overwrite data in range:\n{0}";

    /// <summary>
    /// Validates the request, runs the tool and prepares the command that writes its output.
    /// Nothing is written until the host executes <see cref="DataAnalysisPlan.Command"/>.
    /// </summary>
    public static DataAnalysisPlan CreatePlan(Workbook workbook, SheetId activeSheetId, DataAnalysisRequest request)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(request);
        var tool = DataAnalysisToolCatalog.Get(request.Tool);
        var parser = new Parser(workbook, activeSheetId);
        try
        {
            // Moving Average / Exponential Smoothing write formulas that point at their input, so
            // (as in Excel) they can only write into this workbook.
            if (request.OutputMode == DataAnalysisOutputMode.NewWorkbook
                && request.Tool is AnalysisToolKind.MovingAverage or AnalysisToolKind.ExponentialSmoothing)
            {
                return DataAnalysisPlan.Invalid("Output Range: please enter a reference.");
            }

            // Where the output goes decides how formulas written by the tool address the input.
            CellAddress? outputTopLeft = null;
            if (request.OutputMode == DataAnalysisOutputMode.OutputRange)
            {
                var output = parser.Range(request.OutputRange, "Output Range");
                outputTopLeft = output.Start;
            }
            else if (request.OutputMode == DataAnalysisOutputMode.NewWorksheet
                     && !string.IsNullOrWhiteSpace(request.NewWorksheetName)
                     && workbook.ValidateSheetName(request.NewWorksheetName.Trim()) is { } invalidName)
            {
                return DataAnalysisPlan.Invalid(invalidName);
            }

            var outputSheet = outputTopLeft?.Sheet;
            var sources = new ChartSources();
            var result = Run(tool, request, parser, outputTopLeft, outputSheet, sources);
            if (!result.Success || result.Output is null)
                return new DataAnalysisPlan(DataAnalysisPlanStatus.ToolFailed, result.ErrorMessage, result, null, null, false);

            if (request.OutputMode == DataAnalysisOutputMode.NewWorkbook)
            {
                return new DataAnalysisPlan(DataAnalysisPlanStatus.Ready, null, result, null, null, false, CreatesNewWorkbook: true, ToolName: tool.DisplayName);
            }

            AnalysisToolOutputCommand command;
            GridRange? outputRange = null;
            var overwrites = false;
            if (outputTopLeft is { } anchor)
            {
                outputRange = new GridRange(
                    anchor,
                    new CellAddress(anchor.Sheet, anchor.Row + (uint)result.Output.RowCount - 1, anchor.Col + (uint)result.Output.ColumnCount - 1));
                overwrites = HasContent(workbook.GetSheet(anchor.Sheet), outputRange.Value);
                command = new AnalysisToolOutputCommand(tool.DisplayName, result.Output, anchor);
            }
            else
            {
                command = new AnalysisToolOutputCommand(tool.DisplayName, result.Output, activeSheetId, request.NewWorksheetName);
            }

            if (result.Charts.Count > 0)
                command.WithCharts(result.Charts, sources.Input, sources.Second);

            return new DataAnalysisPlan(DataAnalysisPlanStatus.Ready, null, result, command, outputRange, overwrites, ToolName: tool.DisplayName);
        }
        catch (DataAnalysisInputException ex)
        {
            return DataAnalysisPlan.Invalid(ex.Message);
        }
    }

    private static AnalysisToolResult Run(
        DataAnalysisToolDescriptor tool,
        DataAnalysisRequest request,
        Parser parser,
        CellAddress? outputTopLeft,
        SheetId? outputSheet,
        ChartSources sources)
    {
        AnalysisRangeData Input()
        {
            var data = parser.Data(request.InputRange, tool.InputRangeLabel, outputSheet, out var sheet);
            sources.Input = new AnalysisChartInput(sheet.Id, sheet.Name, data);
            return data;
        }

        AnalysisRangeData Second()
        {
            var data = parser.Data(request.SecondRange, tool.SecondRangeLabel ?? "Input Range:", outputSheet, out var sheet);
            sources.Second = new AnalysisChartInput(sheet.Id, sheet.Name, data);
            return data;
        }

        double Alpha() => parser.Number(request.Alpha, "Alpha", tool.DefaultAlpha);
        TwoSampleTestOptions TwoSample() => new(
            request.Labels,
            Alpha(),
            parser.Number(request.HypothesizedMeanDifference, "Hypothesized Mean Difference", 0),
            tool.Has(DataAnalysisFields.KnownVariances) ? parser.Number(request.Variable1Variance, "Variable 1 Variance (known)", null) : 0,
            tool.Has(DataAnalysisFields.KnownVariances) ? parser.Number(request.Variable2Variance, "Variable 2 Variance (known)", null) : 0);
        int? Seed() => parser.OptionalInteger(request.RandomSeed, "Random Seed");
        var anchorRow = outputTopLeft?.Row ?? 1;
        var anchorCol = outputTopLeft?.Col ?? 1;

        return request.Tool switch
        {
            AnalysisToolKind.AnovaSingleFactor => AnalysisToolPakEngine.AnovaSingleFactor(Input(), new(request.Grouping, request.Labels, Alpha())),
            AnalysisToolKind.AnovaTwoFactorWithReplication => AnalysisToolPakEngine.AnovaTwoFactorWithReplication(
                Input(), new(parser.Integer(request.RowsPerSample, "Rows per sample", null), Alpha())),
            AnalysisToolKind.AnovaTwoFactorWithoutReplication => AnalysisToolPakEngine.AnovaTwoFactorWithoutReplication(Input(), new(request.Labels, Alpha())),
            AnalysisToolKind.Correlation => AnalysisToolPakEngine.Correlation(Input(), new(request.Grouping, request.Labels)),
            AnalysisToolKind.Covariance => AnalysisToolPakEngine.Covariance(Input(), new(request.Grouping, request.Labels)),
            AnalysisToolKind.DescriptiveStatistics => AnalysisToolPakEngine.DescriptiveStatistics(Input(), new(
                request.Grouping,
                request.Labels,
                request.SummaryStatistics,
                request.ConfidenceLevel ? parser.Number(request.ConfidenceLevelPercent, "Confidence Level for Mean", 95) : null,
                request.KthLargest ? parser.Integer(request.KthLargestValue, "Kth Largest", 1) : null,
                request.KthSmallest ? parser.Integer(request.KthSmallestValue, "Kth Smallest", 1) : null)),
            AnalysisToolKind.ExponentialSmoothing => AnalysisToolPakEngine.ExponentialSmoothing(Input(), new(
                parser.Number(request.DampingFactor, "Damping factor", 0.3), request.Labels, request.ChartOutput, request.StandardErrors), anchorRow, anchorCol),
            AnalysisToolKind.FTestTwoSampleForVariances => AnalysisToolPakEngine.FTest(Input(), Second(), TwoSample()),
            AnalysisToolKind.FourierAnalysis => AnalysisToolPakEngine.FourierAnalysis(Input(), new(request.Labels, request.Inverse)),
            AnalysisToolKind.Histogram => AnalysisToolPakEngine.Histogram(
                Input(),
                string.IsNullOrWhiteSpace(request.SecondRange) ? null : Second(),
                new(request.Labels, request.Pareto, request.CumulativePercentage, request.ChartOutput)),
            AnalysisToolKind.MovingAverage => AnalysisToolPakEngine.MovingAverage(Input(), new(
                parser.Integer(request.Interval, "Interval", 3), request.Labels, request.ChartOutput, request.StandardErrors), anchorRow, anchorCol),
            AnalysisToolKind.RandomNumberGeneration => RandomNumbers(request, parser, Seed(),
                request.Distribution == RandomDistribution.Discrete ? Second() : null),
            AnalysisToolKind.RankAndPercentile => AnalysisToolPakEngine.RankAndPercentile(Input(), new(request.Grouping, request.Labels)),
            AnalysisToolKind.Regression => AnalysisToolPakEngine.Regression(Input(), Second(), new(
                request.Labels,
                request.ConstantIsZero,
                request.ConfidenceLevel ? parser.Number(request.ConfidenceLevelPercent, "Confidence Level", 95) : null,
                request.Residuals,
                request.StandardizedResiduals,
                request.ResidualPlots,
                request.LineFitPlots,
                request.NormalProbabilityPlots)),
            AnalysisToolKind.Sampling => AnalysisToolPakEngine.Sampling(Input(), new(
                request.SamplingMethod,
                parser.Integer(request.SamplingValue, request.SamplingMethod == SamplingMethod.Periodic ? "Period" : "Number of Samples", null),
                request.Labels,
                Seed())),
            AnalysisToolKind.TTestPairedTwoSampleForMeans => AnalysisToolPakEngine.TTestPaired(Input(), Second(), TwoSample()),
            AnalysisToolKind.TTestTwoSampleAssumingEqualVariances => AnalysisToolPakEngine.TTestEqualVariances(Input(), Second(), TwoSample()),
            AnalysisToolKind.TTestTwoSampleAssumingUnequalVariances => AnalysisToolPakEngine.TTestUnequalVariances(Input(), Second(), TwoSample()),
            AnalysisToolKind.ZTestTwoSampleForMeans => AnalysisToolPakEngine.ZTest(Input(), Second(), TwoSample()),
            _ => AnalysisToolResult.Fail("Unknown analysis tool."),
        };
    }

    private static AnalysisToolResult RandomNumbers(DataAnalysisRequest request, Parser parser, int? seed, AnalysisRangeData? discrete)
    {
        var p = request.DistributionParameters;
        string? At(int i) => i < p.Count ? p[i] : null;
        var options = new RandomNumberGenerationOptions(
            parser.Integer(request.NumberOfVariables, "Number of Variables", 1),
            parser.OptionalInteger(request.NumberOfRandomNumbers, "Number of Random Numbers"),
            request.Distribution,
            seed);
        options = request.Distribution switch
        {
            RandomDistribution.Uniform => options with { Between = parser.Number(At(0), "Between", 0), And = parser.Number(At(1), "and", 1) },
            RandomDistribution.Normal => options with { Mean = parser.Number(At(0), "Mean", 0), StandardDeviation = parser.Number(At(1), "Standard deviation", 1) },
            RandomDistribution.Bernoulli => options with { P = parser.Number(At(0), "p Value", 0.5) },
            RandomDistribution.Binomial => options with { P = parser.Number(At(0), "p Value", 0.5), Trials = parser.Integer(At(1), "Number of trials", 1) },
            RandomDistribution.Poisson => options with { Lambda = parser.Number(At(0), "Lambda", 1) },
            RandomDistribution.Patterned => options with
            {
                From = parser.Number(At(0), "From", null),
                To = parser.Number(At(1), "to", null),
                Step = parser.Number(At(2), "in steps of", 1),
                RepeatEachNumber = parser.Integer(At(3), "repeating each number", 1),
                RepeatEachSequence = parser.Integer(At(4), "repeating the sequence", 1),
            },
            _ => options,
        };
        return AnalysisToolPakEngine.RandomNumberGeneration(options, discrete);
    }

    private static bool HasContent(Sheet? sheet, GridRange range)
    {
        if (sheet is null)
            return false;
        for (var row = range.Start.Row; row <= range.End.Row; row++)
        for (var col = range.Start.Col; col <= range.End.Col; col++)
        {
            var cell = sheet.GetCell(new CellAddress(sheet.Id, row, col));
            if (cell is not null && (cell.HasFormula || cell.Value is not BlankValue))
                return true;
        }

        return false;
    }

    private sealed class ChartSources
    {
        public AnalysisChartInput? Input { get; set; }
        public AnalysisChartInput? Second { get; set; }
    }

    private sealed class DataAnalysisInputException(string message) : Exception(message);

    private sealed class Parser(Workbook workbook, SheetId activeSheetId)
    {
        public GridRange Range(string? text, string label)
        {
            var trimmed = text?.Trim().TrimStart('=') ?? string.Empty;
            var name = label.TrimEnd(':');
            if (trimmed.Length == 0)
                throw new DataAnalysisInputException($"{name}: please enter a reference.");
            if (!WorkbookRangeTextCodec.TryParse(activeSheetId, trimmed, ResolveSheet, out var range))
                throw new DataAnalysisInputException($"{name} must be a contiguous reference.");
            return range;
        }

        public AnalysisRangeData Data(string? text, string label, SheetId? outputSheet, out Sheet sheet)
        {
            var range = Range(text, label);
            sheet = workbook.GetSheet(range.Start.Sheet)
                ?? throw new DataAnalysisInputException($"{label.TrimEnd(':')} refers to a sheet that does not exist.");

            // Whole columns/rows: trim to the data actually there, as Excel does.
            var endRow = range.End.Row;
            var endCol = range.End.Col;
            if (sheet.GetUsedRange() is { } used)
            {
                endRow = Math.Min(endRow, Math.Max(range.Start.Row, used.End.Row));
                endCol = Math.Min(endCol, Math.Max(range.Start.Col, used.End.Col));
            }
            else
            {
                endRow = range.Start.Row;
                endCol = range.Start.Col;
            }

            var rows = (int)(endRow - range.Start.Row + 1);
            var cols = (int)(endCol - range.Start.Col + 1);
            if ((long)rows * cols > 4_000_000)
                throw new DataAnalysisInputException($"{label.TrimEnd(':')} is too large.");
            var values = new ScalarValue[rows, cols];
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
                values[r, c] = sheet.GetValue(range.Start.Row + (uint)r, range.Start.Col + (uint)c);

            var sheetName = outputSheet is { } target && target == sheet.Id ? null : sheet.Name;
            return new AnalysisRangeData(values, range.Start.Row, range.Start.Col, sheetName);
        }

        public double Number(string? text, string label, double? fallback)
        {
            var trimmed = text?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                return fallback ?? throw new DataAnalysisInputException($"{label}: please enter a number.");
            }

            if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
                || double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                if (double.IsFinite(value))
                    return value;
            }

            throw new DataAnalysisInputException($"{label} must be a number.");
        }

        public int Integer(string? text, string label, int? fallback)
        {
            var value = Number(text, label, fallback);
            if (value != Math.Floor(value) || value < int.MinValue || value > int.MaxValue)
                throw new DataAnalysisInputException($"{label} must be a whole number.");
            return (int)value;
        }

        public int? OptionalInteger(string? text, string label) =>
            string.IsNullOrWhiteSpace(text) ? null : Integer(text, label, null);

        private SheetId? ResolveSheet(string name) =>
            workbook.Sheets.FirstOrDefault(sheet => string.Equals(sheet.Name, name, StringComparison.OrdinalIgnoreCase))?.Id;
    }
}
