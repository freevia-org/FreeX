using System.Globalization;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public enum ForecastSheetWorkflowState
{
    Ready,
    Deferred
}

public enum ForecastSheetPlanStatus
{
    Ready,
    NoWorkbook,
    NoSelection,
    WorkbookStructureProtected,
    SourceRangeOutsideWorkbook,
    SourceRangeRequiresTwoColumns,
    SourceRangeRequiresHeaderAndTwoDataRows,
    InvalidForecastPeriods,
    InvalidForecastStart,
    InvalidConfidenceLevel,
    InvalidSeasonality,
    InvalidDataCompletion,
    InvalidAggregation
}

public sealed record ForecastSheetInputExpectation(
    GridRange SourceRange,
    GridRange TimelineRange,
    GridRange ValueRange,
    CellAddress TimelineHeaderCell,
    CellAddress ValueHeaderCell,
    GridRange TimelineDataRange,
    GridRange ValueDataRange,
    uint HistoricalDataRowCount);

public sealed record ForecastSheetPlan(
    ForecastSheetWorkflowState WorkflowState,
    ForecastSheetPlanStatus Status,
    string StatusText,
    GridRange? SourceRange,
    ForecastSheetInputExpectation? InputExpectation,
    uint ForecastPeriods,
    string InvalidText = "",
    ChartType ChartType = ChartType.Line,
    bool IncludeConfidenceInterval = true,
    double ConfidenceLevel = 0.95,
    int SeasonalityOption = 1,
    bool IncludeForecastStatistics = false,
    int DataCompletionOption = 1,
    int AggregationOption = 0,
    uint? ForecastStartObservation = null,
    string ForecastStartText = "")
{
    public bool IsReady => WorkflowState == ForecastSheetWorkflowState.Ready &&
                           Status == ForecastSheetPlanStatus.Ready;

    public bool IsDeferred => WorkflowState == ForecastSheetWorkflowState.Deferred;

    public ForecastSheetCommand? TryCreateCommand() =>
        IsReady && SourceRange is { } sourceRange
            ? new ForecastSheetCommand(
                sourceRange,
                ForecastPeriods,
                ChartType,
                IncludeConfidenceInterval,
                ConfidenceLevel,
                SeasonalityOption,
                IncludeForecastStatistics,
                DataCompletionOption,
                AggregationOption,
                ForecastStartObservation)
            : null;
}

public static class ForecastSheetPlanner
{
    public const uint DefaultForecastPeriods = 3;
    public const uint RequiredColumnCount = 2;
    public const uint MinimumHistoricalDataRows = 2;
    public const uint MinimumSourceRowCount = MinimumHistoricalDataRows + 1;

    public static ForecastSheetPlan CreatePlan(
        Workbook? workbook,
        GridRange? selectedRange,
        uint forecastPeriods = DefaultForecastPeriods,
        ChartType chartType = ChartType.Line,
        bool includeConfidenceInterval = true,
        double confidenceLevel = 0.95,
        int seasonalityOption = 1,
        bool includeForecastStatistics = false,
        int dataCompletionOption = 1,
        int aggregationOption = 0,
        string? forecastStartText = null) =>
        SetAggregationOption(SetDataCompletionOption(SetSeasonalityOption(SetConfidenceLevel(CreatePlanCore(
            workbook,
            selectedRange,
            forecastPeriods,
            hasInvalidForecastPeriods: forecastPeriods == 0,
            invalidText: forecastPeriods == 0 ? "0" : "",
            forecastStartText) with
        {
            ChartType = NormalizeChartType(chartType),
            IncludeConfidenceInterval = includeConfidenceInterval,
            IncludeForecastStatistics = includeForecastStatistics
        }, confidenceLevel), seasonalityOption), dataCompletionOption), aggregationOption);

    public static ForecastSheetPlan CreatePlan(
        Workbook? workbook,
        GridRange? selectedRange,
        string? forecastPeriodsText,
        ChartType chartType = ChartType.Line,
        bool includeConfidenceInterval = true,
        double confidenceLevel = 0.95,
        int seasonalityOption = 1,
        bool includeForecastStatistics = false,
        int dataCompletionOption = 1,
        int aggregationOption = 0,
        string? forecastStartText = null)
    {
        var periodInput = NormalizeInput(forecastPeriodsText);
        var hasInvalidForecastPeriods = !TryParseForecastPeriods(periodInput, out var forecastPeriods);
        return SetAggregationOption(SetDataCompletionOption(SetSeasonalityOption(SetConfidenceLevel(CreatePlanCore(
            workbook,
            selectedRange,
            forecastPeriods,
            hasInvalidForecastPeriods,
            hasInvalidForecastPeriods ? periodInput : "",
            forecastStartText) with
        {
            ChartType = NormalizeChartType(chartType),
            IncludeConfidenceInterval = includeConfidenceInterval,
            IncludeForecastStatistics = includeForecastStatistics
        }, confidenceLevel), seasonalityOption), dataCompletionOption), aggregationOption);
    }

    private static ForecastSheetPlan SetSeasonalityOption(ForecastSheetPlan plan, int seasonalityOption)
    {
        if (seasonalityOption is >= 0 and <= 8760)
            return plan with { SeasonalityOption = seasonalityOption };

        return plan with
        {
            WorkflowState = ForecastSheetWorkflowState.Deferred,
            Status = ForecastSheetPlanStatus.InvalidSeasonality,
            StatusText = "Seasonality must be automatic, zero, or a whole number from 2 to 8760.",
            SeasonalityOption = seasonalityOption
        };
    }

    private static ForecastSheetPlan SetDataCompletionOption(ForecastSheetPlan plan, int option) => option is 0 or 1
        ? plan with { DataCompletionOption = option }
        : plan with
        {
            WorkflowState = ForecastSheetWorkflowState.Deferred,
            Status = ForecastSheetPlanStatus.InvalidDataCompletion,
            StatusText = "Missing timeline points must be filled using interpolation or zero.",
            DataCompletionOption = option
        };

    private static ForecastSheetPlan SetAggregationOption(ForecastSheetPlan plan, int option) => option is >= 0 and <= 7
        ? plan with { AggregationOption = option }
        : plan with
        {
            WorkflowState = ForecastSheetWorkflowState.Deferred,
            Status = ForecastSheetPlanStatus.InvalidAggregation,
            StatusText = "Duplicate timeline points must use a supported aggregation method.",
            AggregationOption = option
        };

    public static bool TryParseSeasonalityPeriod(string? input, out int seasonalityPeriod)
    {
        if (int.TryParse(NormalizeInput(input), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed is >= 2 and <= 8760)
        {
            seasonalityPeriod = parsed;
            return true;
        }

        seasonalityPeriod = 0;
        return false;
    }

    private static ForecastSheetPlan SetConfidenceLevel(ForecastSheetPlan plan, double confidenceLevel)
    {
        if (double.IsFinite(confidenceLevel) && confidenceLevel is > 0 and < 1)
            return plan with { ConfidenceLevel = confidenceLevel };

        return plan with
        {
            WorkflowState = ForecastSheetWorkflowState.Deferred,
            Status = ForecastSheetPlanStatus.InvalidConfidenceLevel,
            StatusText = "Confidence level must be greater than 0% and less than 100%.",
            ConfidenceLevel = confidenceLevel
        };
    }

    private static ChartType NormalizeChartType(ChartType chartType) =>
        chartType is ChartType.Line or ChartType.Column ? chartType : ChartType.Line;

    public static bool TryParseForecastPeriods(string? input, out uint forecastPeriods)
    {
        var normalized = NormalizeInput(input);
        if (uint.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            forecastPeriods = parsed;
            return true;
        }

        forecastPeriods = 0;
        return false;
    }

    private static ForecastSheetPlan CreatePlanCore(
        Workbook? workbook,
        GridRange? selectedRange,
        uint forecastPeriods,
        bool hasInvalidForecastPeriods,
        string invalidText,
        string? forecastStartText)
    {
        if (workbook is null)
            return Deferred(
                ForecastSheetPlanStatus.NoWorkbook,
                "Open a workbook before creating a Forecast Sheet.",
                null,
                null,
                forecastPeriods,
                invalidText);

        if (selectedRange is not { } sourceRange)
            return Deferred(
                ForecastSheetPlanStatus.NoSelection,
                "Select a two-column timeline and value range before creating a Forecast Sheet.",
                null,
                null,
                forecastPeriods,
                invalidText);

        if (workbook.IsStructureProtected)
            return Deferred(
                ForecastSheetPlanStatus.WorkbookStructureProtected,
                "Forecast Sheet is deferred because the workbook structure is protected.",
                sourceRange,
                null,
                forecastPeriods,
                invalidText);

        if (workbook.GetSheet(sourceRange.Start.Sheet) is not { } sourceSheet)
            return Deferred(
                ForecastSheetPlanStatus.SourceRangeOutsideWorkbook,
                "Forecast Sheet source range must belong to this workbook.",
                sourceRange,
                null,
                forecastPeriods,
                invalidText);

        sourceRange = ForecastSheetSourceRangePlanner.Create(sourceSheet, sourceRange);

        if (sourceRange.ColCount != RequiredColumnCount)
            return Deferred(
                ForecastSheetPlanStatus.SourceRangeRequiresTwoColumns,
                "Forecast Sheet requires exactly two columns: timeline followed by values.",
                sourceRange,
                null,
                forecastPeriods,
                invalidText);

        if (sourceRange.RowCount < MinimumSourceRowCount)
            return Deferred(
                ForecastSheetPlanStatus.SourceRangeRequiresHeaderAndTwoDataRows,
                "Forecast Sheet requires a header row and at least two data rows.",
                sourceRange,
                null,
                forecastPeriods,
                invalidText);

        var inputExpectation = CreateInputExpectation(sourceRange);
        if (hasInvalidForecastPeriods)
            return Deferred(
                ForecastSheetPlanStatus.InvalidForecastPeriods,
                "Forecast periods must be a positive whole number.",
                sourceRange,
                inputExpectation,
                forecastPeriods,
                invalidText);

        var normalizedForecastStart = NormalizeInput(forecastStartText);
        if (!TryResolveForecastStart(
                workbook,
                sourceSheet,
                sourceRange,
                normalizedForecastStart,
                out var forecastStartObservation))
        {
            return Deferred(
                ForecastSheetPlanStatus.InvalidForecastStart,
                "Forecast Start must match a timeline value that has at least two earlier observations.",
                sourceRange,
                inputExpectation,
                forecastPeriods,
                normalizedForecastStart) with { ForecastStartText = normalizedForecastStart };
        }

        return new ForecastSheetPlan(
            ForecastSheetWorkflowState.Ready,
            ForecastSheetPlanStatus.Ready,
            $"Ready to create Forecast Sheet from {sourceRange} with {inputExpectation.HistoricalDataRowCount} {Pluralize(inputExpectation.HistoricalDataRowCount, "historical data row")} and {forecastPeriods} {Pluralize(forecastPeriods, "forecast period")}.",
            sourceRange,
            inputExpectation,
            forecastPeriods,
            ForecastStartText: normalizedForecastStart,
            ForecastStartObservation: forecastStartObservation);
    }

    private static bool TryResolveForecastStart(
        Workbook workbook,
        Sheet sourceSheet,
        GridRange sourceRange,
        string input,
        out uint? observationIndex)
    {
        observationIndex = null;
        if (input.Length == 0)
            return true;

        for (uint offset = 0; offset < sourceRange.RowCount - 1; offset++)
        {
            var value = sourceSheet.GetValue(sourceRange.Start.Row + 1 + offset, sourceRange.Start.Col);
            if (!TimelineValueMatches(workbook, value, input))
                continue;

            // Excel needs at least two observations before the chosen start date to fit a forecast.
            if (offset < 2)
                return false;

            observationIndex = offset + 1;
            return true;
        }

        return false;
    }

    private static bool TimelineValueMatches(Workbook workbook, ScalarValue value, string input)
    {
        if (value is TextValue text && string.Equals(text.Value.Trim(), input, StringComparison.OrdinalIgnoreCase))
            return true;

        if (TryParseTimelineNumber(input, out var number))
        {
            var numericValue = value switch
            {
                NumberValue numeric => numeric.Value,
                DateTimeValue date => date.Value,
                _ => double.NaN
            };
            if (double.IsFinite(numericValue) && Math.Abs(numericValue - number) < 1e-9)
                return true;
        }

        if (value is DateTimeValue dateValue &&
            DateTime.TryParse(input, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var parsedDate))
        {
            var serial = DateTimeValue.FromDateTime(parsedDate).Value - (workbook.Uses1904DateSystem ? 1462d : 0d);
            return Math.Abs(dateValue.Value - serial) < 1e-9;
        }

        return false;
    }

    private static bool TryParseTimelineNumber(string input, out double value) =>
        double.TryParse(input, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out value) ||
        double.TryParse(input, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value);

    private static ForecastSheetInputExpectation CreateInputExpectation(GridRange sourceRange)
    {
        var timelineHeaderCell = sourceRange.Start;
        var valueHeaderCell = new CellAddress(
            sourceRange.Start.Sheet,
            sourceRange.Start.Row,
            sourceRange.Start.Col + 1);
        var timelineDataStart = new CellAddress(
            sourceRange.Start.Sheet,
            sourceRange.Start.Row + 1,
            sourceRange.Start.Col);
        var valueDataStart = new CellAddress(
            sourceRange.Start.Sheet,
            sourceRange.Start.Row + 1,
            sourceRange.Start.Col + 1);
        var timelineEnd = new CellAddress(
            sourceRange.Start.Sheet,
            sourceRange.End.Row,
            sourceRange.Start.Col);
        var valueEnd = sourceRange.End;

        return new ForecastSheetInputExpectation(
            sourceRange,
            new GridRange(timelineHeaderCell, timelineEnd),
            new GridRange(valueHeaderCell, valueEnd),
            timelineHeaderCell,
            valueHeaderCell,
            new GridRange(timelineDataStart, timelineEnd),
            new GridRange(valueDataStart, valueEnd),
            sourceRange.RowCount - 1);
    }

    private static ForecastSheetPlan Deferred(
        ForecastSheetPlanStatus status,
        string statusText,
        GridRange? sourceRange,
        ForecastSheetInputExpectation? inputExpectation,
        uint forecastPeriods,
        string invalidText) =>
        new(
            ForecastSheetWorkflowState.Deferred,
            status,
            statusText,
            sourceRange,
            inputExpectation,
            forecastPeriods,
            invalidText);

    private static string NormalizeInput(string? input) => input?.Trim() ?? "";

    private static string Pluralize(uint count, string singular) =>
        count == 1 ? singular : $"{singular}s";
}
