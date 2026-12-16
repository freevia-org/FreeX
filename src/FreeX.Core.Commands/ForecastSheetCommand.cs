using FreeX.Core.Model;
using FreeX.Core.Formula;
using System.Globalization;

namespace FreeX.Core.Commands;

public sealed class ForecastSheetCommand : IWorkbookCommand
{
    private readonly GridRange _sourceRange;
    private readonly uint _forecastPeriods;
    private readonly ChartType _chartType;
    private readonly bool _includeConfidenceInterval;
    private readonly double _confidenceLevel;
    private readonly int _seasonalityOption;
    private readonly bool _includeForecastStatistics;
    private readonly int _dataCompletionOption;
    private readonly int _aggregationOption;
    private readonly uint? _forecastStartObservation;
    private SheetId? _addedSheetId;
    private SheetId? _statisticsSheetId;
    private string? _assignedCodeName;
    private string? _statisticsCodeName;
    private readonly List<CellAddress> _affectedFormulaCells = [];

    public string Label => "Forecast Sheet";

    public ForecastSheetCommand(
        GridRange sourceRange,
        uint forecastPeriods,
        ChartType chartType = ChartType.Line,
        bool includeConfidenceInterval = true,
        double confidenceLevel = 0.95,
        int seasonalityOption = 1,
        bool includeForecastStatistics = false,
        int dataCompletionOption = 1,
        int aggregationOption = 0,
        uint? forecastStartObservation = null)
    {
        _sourceRange = sourceRange;
        _forecastPeriods = forecastPeriods;
        _chartType = chartType is ChartType.Line or ChartType.Column ? chartType : ChartType.Line;
        _includeConfidenceInterval = includeConfidenceInterval;
        _confidenceLevel = confidenceLevel;
        _seasonalityOption = seasonalityOption;
        _includeForecastStatistics = includeForecastStatistics;
        _dataCompletionOption = dataCompletionOption;
        _aggregationOption = aggregationOption;
        _forecastStartObservation = forecastStartObservation;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        _affectedFormulaCells.Clear();

        if (CommandGuards.RejectIfWorkbookStructureProtected(ctx.Workbook) is { } protectedOutcome)
            return protectedOutcome;
        if (_sourceRange.ColCount != 2 || _sourceRange.RowCount < 3)
            return new CommandOutcome(false, "Forecast Sheet requires a two-column range with headers and at least two data rows.");
        if (_forecastPeriods == 0)
            return new CommandOutcome(false, "Forecast periods must be greater than zero.");
        var dataRowCount = _sourceRange.RowCount - 1;
        if (_forecastStartObservation is { } selectedStart &&
            (selectedStart < 3 || selectedStart > dataRowCount))
            return new CommandOutcome(false, "Forecast Start must leave at least two earlier observations.");
        if (_includeConfidenceInterval && (!double.IsFinite(_confidenceLevel) || _confidenceLevel <= 0 || _confidenceLevel >= 1))
            return new CommandOutcome(false, "Forecast confidence level must be greater than 0% and less than 100%.");
        if (_seasonalityOption is < 0 or > 8760)
            return new CommandOutcome(false, "Forecast seasonality must be automatic, zero, or a whole number from 2 to 8760.");
        if (_dataCompletionOption is not (0 or 1))
            return new CommandOutcome(false, "Forecast missing-point completion must be interpolation or zero.");
        if (_aggregationOption is < 0 or > 7)
            return new CommandOutcome(false, "Forecast duplicate aggregation method is invalid.");

        var sourceSheet = ctx.Workbook.GetSheet(_sourceRange.Start.Sheet);
        if (sourceSheet is null)
            return new CommandOutcome(false, "Forecast Sheet source range must belong to this workbook.");

        var sourceSheetIndex = ctx.Workbook.Sheets.ToList().FindIndex(sheet => sheet.Id == sourceSheet.Id);
        if (sourceSheetIndex < 0)
            return new CommandOutcome(false, "Forecast Sheet source range must belong to this workbook.");

        Sheet forecastSheet;
        if (_addedSheetId is { } existingSheetId)
        {
            // R17: redo. Workbook.AddSheet always mints a brand-new SheetId, which would give
            // the re-created forecast sheet a DIFFERENT id than the first Apply produced --
            // breaking any later redo-stack command that captured the original id. Re-create
            // with the SAME id captured below instead, via the "reinsert an existing sheet
            // instance" overload (mirrors AddSheetCommand's R16 redo fix).
            forecastSheet = new Sheet(existingSheetId, GetForecastSheetName(ctx.Workbook));
            ctx.Workbook.InsertSheet(sourceSheetIndex, forecastSheet);
        }
        else
        {
            forecastSheet = ctx.Workbook.InsertSheet(sourceSheetIndex, GetForecastSheetName(ctx.Workbook));
            _addedSheetId = forecastSheet.Id;
        }
        if (ctx.Workbook.HasVbaProjectPackage)
            forecastSheet.CodeName = _assignedCodeName ??= DuplicateSheetCodeNameGenerator.GenerateUniqueCodeName(ctx.Workbook);
        forecastSheet.ResetViewStateToA1();

        var timelineHeader = sourceSheet.GetCell(_sourceRange.Start)?.Clone()
            ?? Cell.FromValue(new TextValue("Timeline"));
        var valuesHeader = sourceSheet.GetCell(new CellAddress(
            _sourceRange.Start.Sheet,
            _sourceRange.Start.Row,
            _sourceRange.Start.Col + 1))?.Clone()
            ?? Cell.FromValue(new TextValue("Values"));
        forecastSheet.SetCell(new CellAddress(forecastSheet.Id, 1, 1), timelineHeader);
        forecastSheet.SetCell(new CellAddress(forecastSheet.Id, 1, 2), valuesHeader);
        forecastSheet.SetCell(new CellAddress(forecastSheet.Id, 1, 3), new TextValue("Forecast"));
        if (_includeConfidenceInterval)
        {
            forecastSheet.SetCell(new CellAddress(forecastSheet.Id, 1, 4), new TextValue("Lower Confidence Bound"));
            forecastSheet.SetCell(new CellAddress(forecastSheet.Id, 1, 5), new TextValue("Upper Confidence Bound"));
        }
        ApplyForecastSheetColumnWidths(forecastSheet, _includeConfidenceInterval);

        for (uint offset = 0; offset < dataRowCount; offset++)
        {
            var sourceRow = _sourceRange.Start.Row + 1 + offset;
            var targetRow = 2 + offset;
            CopyCell(sourceSheet, forecastSheet, sourceRow, _sourceRange.Start.Col, targetRow, 1);
            CopyCell(sourceSheet, forecastSheet, sourceRow, _sourceRange.Start.Col + 1, targetRow, 2);
        }

        var timeline = CreateTimelineProjection(ctx.Workbook, sourceSheet);
        var lastTimelineCell = sourceSheet.GetCell(new CellAddress(
            sourceSheet.Id,
            _sourceRange.End.Row,
            _sourceRange.Start.Col));
        var lastTimelineStyleId = lastTimelineCell?.StyleId ?? StyleId.Default;
        var trainingLastRow = _forecastStartObservation ?? dataRowCount + 1;
        var knownX = $"A2:A{trainingLastRow}";
        var knownY = $"B2:B{trainingLastRow}";
        var lastHistoricalRow = dataRowCount + 1;
        if (_forecastStartObservation is { } startObservation)
        {
            for (var observation = startObservation; observation <= dataRowCount; observation++)
            {
                var row = observation + 1;
                SetForecastFormulas(forecastSheet, row, knownX, knownY);
            }
            if (_chartType == ChartType.Line)
                SeedForecastChartJoinPoint(forecastSheet, startObservation, _includeConfidenceInterval);
        }
        else if (_chartType == ChartType.Line)
        {
            SeedForecastChartJoinPoint(forecastSheet, lastHistoricalRow, _includeConfidenceInterval);
        }

        for (uint offset = 1; offset <= _forecastPeriods; offset++)
        {
            var row = dataRowCount + 1 + offset;
            forecastSheet.SetCell(
                new CellAddress(forecastSheet.Id, row, 1),
                new Cell
                {
                    Value = new NumberValue(timeline.ValueAt(offset)),
                    StyleId = lastTimelineStyleId
                });
            SetForecastFormulas(forecastSheet, row, knownX, knownY);
        }

        // Insert the accompanying forecast chart (Excel parity). Reverting removes the whole
        // generated sheet, so the chart is torn down with it.
        var lastRow = dataRowCount + 1 + _forecastPeriods;
        forecastSheet.Charts.Add(ForecastChartPlanner.Plan(
            new ForecastChartLayout(
                forecastSheet.Id,
                HeaderRow: 1,
                LastRow: lastRow,
                IncludeConfidenceInterval: _includeConfidenceInterval),
            _chartType));

        if (_includeForecastStatistics)
            CreateStatisticsSheet(
                ctx.Workbook,
                forecastSheet,
                _forecastStartObservation is { } start ? start - 1 : dataRowCount);

        return new CommandOutcome(true, AffectedCells: _affectedFormulaCells.ToArray());
    }

    public void Revert(ICommandContext ctx)
    {
        if (_statisticsSheetId is { } statisticsSheetId)
            ctx.Workbook.RemoveSheet(statisticsSheetId);
        if (_addedSheetId is { } sheetId)
            ctx.Workbook.RemoveSheet(sheetId);
    }

    private void CreateStatisticsSheet(Workbook workbook, Sheet forecastSheet, uint dataRowCount)
    {
        var forecastIndex = workbook.Sheets.ToList().FindIndex(sheet => sheet.Id == forecastSheet.Id);
        Sheet statisticsSheet;
        if (_statisticsSheetId is { } existingId)
        {
            statisticsSheet = new Sheet(existingId, GetUniqueSheetName(workbook, "Forecast Statistics"));
            workbook.InsertSheet(forecastIndex + 1, statisticsSheet);
        }
        else
        {
            statisticsSheet = workbook.InsertSheet(forecastIndex + 1, GetUniqueSheetName(workbook, "Forecast Statistics"));
            _statisticsSheetId = statisticsSheet.Id;
        }

        if (workbook.HasVbaProjectPackage)
            statisticsSheet.CodeName = _statisticsCodeName ??= DuplicateSheetCodeNameGenerator.GenerateUniqueCodeName(workbook);

        statisticsSheet.ResetViewStateToA1();
        statisticsSheet.SetCell(new CellAddress(statisticsSheet.Id, 1, 1), new TextValue("Statistic"));
        statisticsSheet.SetCell(new CellAddress(statisticsSheet.Id, 1, 2), new TextValue("Value"));
        var sheetReference = $"'{forecastSheet.Name.Replace("'", "''", StringComparison.Ordinal)}'!";
        var lastHistoricalRow = dataRowCount + 1;
        var values = $"{sheetReference}$B$2:$B${lastHistoricalRow}";
        var timeline = $"{sheetReference}$A$2:$A${lastHistoricalRow}";
        var statisticsOptions = CreateForecastOptionArguments();
        string[] labels = ["Alpha", "Beta", "Gamma", "MASE", "SMAPE", "MAE", "RMSE", "Step size"];
        for (var index = 0; index < labels.Length; index++)
        {
            var row = (uint)(index + 2);
            statisticsSheet.SetCell(new CellAddress(statisticsSheet.Id, row, 1), new TextValue(labels[index]));
            var formulaAddress = new CellAddress(statisticsSheet.Id, row, 2);
            statisticsSheet.SetCell(
                formulaAddress,
                Cell.FromFormula($"FORECAST.ETS.STAT({values},{timeline},{index + 1}{statisticsOptions})"));
            _affectedFormulaCells.Add(formulaAddress);
        }
        statisticsSheet.ColumnWidths[1] = 18;
        statisticsSheet.ColumnWidths[2] = 16;
    }

    private static string GetUniqueSheetName(Workbook workbook, string baseName)
    {
        if (workbook.ValidateSheetName(baseName) is null)
            return baseName;
        for (var suffix = 2; suffix < 10_000; suffix++)
        {
            var candidate = $"{baseName} {suffix}";
            if (workbook.ValidateSheetName(candidate) is null)
                return candidate;
        }
        return $"Forecast Stats {Guid.NewGuid():N}"[..31];
    }

    private bool HasNonDefaultForecastOptions() =>
        _seasonalityOption != 1 || _dataCompletionOption != 1 || _aggregationOption != 0;

    private string CreateForecastOptionArguments()
    {
        var seasonality = _seasonalityOption.ToString(CultureInfo.InvariantCulture);
        if (_aggregationOption != 0)
            return $",{seasonality},{_dataCompletionOption.ToString(CultureInfo.InvariantCulture)},{_aggregationOption.ToString(CultureInfo.InvariantCulture)}";
        if (_dataCompletionOption != 1)
            return $",{seasonality},{_dataCompletionOption.ToString(CultureInfo.InvariantCulture)}";
        return _seasonalityOption == 1 ? string.Empty : "," + seasonality;
    }

    private string CreateConfidenceOptionArguments()
    {
        if (!HasNonDefaultForecastOptions())
            return _confidenceLevel == 0.95
                ? string.Empty
                : "," + _confidenceLevel.ToString("R", CultureInfo.InvariantCulture);

        var confidence = _confidenceLevel.ToString("R", CultureInfo.InvariantCulture);
        var seasonality = _seasonalityOption.ToString(CultureInfo.InvariantCulture);
        if (_aggregationOption != 0)
            return $",{confidence},{seasonality},{_dataCompletionOption.ToString(CultureInfo.InvariantCulture)},{_aggregationOption.ToString(CultureInfo.InvariantCulture)}";
        if (_dataCompletionOption != 1)
            return $",{confidence},{seasonality},{_dataCompletionOption.ToString(CultureInfo.InvariantCulture)}";
        return _seasonalityOption == 1 ? "," + confidence : $",{confidence},{seasonality}";
    }

    private ForecastTimelineProjection CreateTimelineProjection(Workbook workbook, Sheet sourceSheet)
    {
        var last = GetNumber(sourceSheet.GetValue(_sourceRange.End.Row, _sourceRange.Start.Col));
        var previous = GetNumber(sourceSheet.GetValue(_sourceRange.End.Row - 1, _sourceRange.Start.Col));
        var numericStep = last - previous;
        if (Math.Abs(numericStep) < double.Epsilon) numericStep = 1;

        var lastTimelineCell = sourceSheet.GetCell(new CellAddress(
            sourceSheet.Id,
            _sourceRange.End.Row,
            _sourceRange.Start.Col));
        if (lastTimelineCell is null ||
            !NumberFormatter.IsDateTimeNumberFormat(workbook.GetStyle(lastTimelineCell.StyleId).NumberFormat))
            return new ForecastTimelineProjection(last, numericStep, null, 0, 0, false, workbook.Uses1904DateSystem);

        var dateCount = _sourceRange.RowCount - 1;
        var dates = new DateTime[dateCount];
        for (uint index = 0; index < dateCount; index++)
        {
            var row = _sourceRange.Start.Row + 1 + index;
            if (!TryGetTimelineDate(workbook, sourceSheet, row, _sourceRange.Start.Col, out dates[index]))
                return new ForecastTimelineProjection(last, numericStep, null, 0, 0, false, workbook.Uses1904DateSystem);
        }

        var monthStride = int.MaxValue;
        for (var index = 1; index < dates.Length; index++)
        {
            var monthGap = GetMonthOffset(dates[0], dates[index]) - GetMonthOffset(dates[0], dates[index - 1]);
            if (monthGap <= 0)
                return new ForecastTimelineProjection(last, numericStep, null, 0, 0, false, workbook.Uses1904DateSystem);
            monthStride = Math.Min(monthStride, monthGap);
        }

        var preserveEndOfMonth = dates[0].Day == DateTime.DaysInMonth(dates[0].Year, dates[0].Month);
        var lastMonthOffset = GetMonthOffset(dates[0], dates[^1]);
        for (var index = 0; index < dates.Length; index++)
        {
            var monthOffset = GetMonthOffset(dates[0], dates[index]);
            if (monthOffset < 0 || monthOffset % monthStride != 0 ||
                AddForecastMonths(dates[0], monthOffset, preserveEndOfMonth) != dates[index])
                return new ForecastTimelineProjection(last, numericStep, null, 0, 0, false, workbook.Uses1904DateSystem);
        }

        return new ForecastTimelineProjection(
            last,
            numericStep,
            dates[0],
            monthStride,
            lastMonthOffset,
            preserveEndOfMonth,
            workbook.Uses1904DateSystem);
    }

    private static bool TryGetTimelineDate(Workbook workbook, Sheet sourceSheet, uint row, uint column, out DateTime date)
    {
        var serial = GetNumber(sourceSheet.GetValue(row, column));
        if (workbook.Uses1904DateSystem) serial += Excel1904DateOffset;
        return new DateTimeValue(serial).TryToDateTime(out date);
    }

    private static int GetMonthOffset(DateTime origin, DateTime value) =>
        (value.Year - origin.Year) * 12 + value.Month - origin.Month;

    private static DateTime AddForecastMonths(DateTime origin, int months, bool preserveEndOfMonth)
    {
        var date = origin.AddMonths(months);
        return preserveEndOfMonth
            ? date.AddDays(DateTime.DaysInMonth(date.Year, date.Month) - date.Day)
            : date;
    }

    private static double GetNumber(ScalarValue value) => value switch
    {
        NumberValue number => number.Value,
        DateTimeValue date => date.Value,
        _ => 0
    };

    private static void CopyCell(Sheet sourceSheet, Sheet forecastSheet, uint sourceRow, uint sourceCol, uint targetRow, uint targetCol)
    {
        var source = sourceSheet.GetCell(new CellAddress(sourceSheet.Id, sourceRow, sourceCol));
        forecastSheet.SetCell(
            new CellAddress(forecastSheet.Id, targetRow, targetCol),
            source?.Clone() ?? Cell.FromValue(BlankValue.Instance));
    }

    private void SetFormula(Sheet forecastSheet, uint row, uint col, string formulaText)
    {
        var address = new CellAddress(forecastSheet.Id, row, col);
        forecastSheet.SetCell(address, Cell.FromFormula(formulaText));
        _affectedFormulaCells.Add(address);
    }

    private static void SeedForecastChartJoinPoint(
        Sheet forecastSheet,
        uint lastHistoricalRow,
        bool includeConfidenceInterval)
    {
        var lastActual = forecastSheet.GetValue(lastHistoricalRow, ForecastChartLayout.ActualColumn);

        forecastSheet.SetCell(new CellAddress(forecastSheet.Id, lastHistoricalRow, ForecastChartLayout.ForecastColumn), lastActual);
        if (includeConfidenceInterval)
        {
            forecastSheet.SetCell(new CellAddress(forecastSheet.Id, lastHistoricalRow, ForecastChartLayout.LowerBoundColumn), lastActual);
            forecastSheet.SetCell(new CellAddress(forecastSheet.Id, lastHistoricalRow, ForecastChartLayout.UpperBoundColumn), lastActual);
        }
    }

    private void SetForecastFormulas(Sheet forecastSheet, uint row, string knownX, string knownY)
    {
        SetFormula(
            forecastSheet,
            row,
            3,
            $"FORECAST.ETS(A{row},{knownY},{knownX}{CreateForecastOptionArguments()})");
        if (!_includeConfidenceInterval)
            return;

        var confidence = $"FORECAST.ETS.CONFINT(A{row},{knownY},{knownX}{CreateConfidenceOptionArguments()})";
        SetFormula(forecastSheet, row, 4, $"C{row}-{confidence}");
        SetFormula(forecastSheet, row, 5, $"C{row}+{confidence}");
    }

    private static void ApplyForecastSheetColumnWidths(Sheet forecastSheet, bool includeConfidenceInterval)
    {
        forecastSheet.ColumnWidths[ForecastChartLayout.TimelineColumn] = 10;
        forecastSheet.ColumnWidths[ForecastChartLayout.ActualColumn] = 12;
        forecastSheet.ColumnWidths[ForecastChartLayout.ForecastColumn] = 14;
        if (includeConfidenceInterval)
        {
            forecastSheet.ColumnWidths[ForecastChartLayout.LowerBoundColumn] = 21;
            forecastSheet.ColumnWidths[ForecastChartLayout.UpperBoundColumn] = 21;
        }
    }

    private static string GetForecastSheetName(Workbook workbook)
    {
        if (workbook.ValidateSheetName("Forecast") is null)
            return "Forecast";

        for (var i = 2; i < 10_000; i++)
        {
            var name = $"Forecast {i}";
            if (workbook.ValidateSheetName(name) is null)
                return name;
        }

        return $"Forecast {Guid.NewGuid():N}"[..31];
    }

    private const double Excel1904DateOffset = 1462;

    private readonly record struct ForecastTimelineProjection(
        double LastValue,
        double NumericStep,
        DateTime? MonthOrigin,
        int MonthStride,
        int LastMonthOffset,
        bool PreserveEndOfMonth,
        bool Uses1904DateSystem)
    {
        public double ValueAt(uint forecastOffset)
        {
            if (MonthOrigin is not { } origin)
                return LastValue + NumericStep * forecastOffset;

            var target = AddForecastMonths(
                origin,
                LastMonthOffset + (int)forecastOffset * MonthStride,
                PreserveEndOfMonth);
            var serial = DateTimeValue.FromDateTime(target).Value;
            return Uses1904DateSystem ? serial - Excel1904DateOffset : serial;
        }
    }
}
