using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class ForecastSheetPlannerTests
{
    [Fact]
    public void CreatePlan_BuildsReadyPlanWithTimelineAndValueExpectations()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data");
        var sourceRange = Range(sheet.Id, "A1:B4");

        var plan = ForecastSheetPlanner.CreatePlan(workbook, sourceRange, 2);

        plan.IsReady.Should().BeTrue();
        plan.IsDeferred.Should().BeFalse();
        plan.WorkflowState.Should().Be(ForecastSheetWorkflowState.Ready);
        plan.Status.Should().Be(ForecastSheetPlanStatus.Ready);
        plan.StatusText.Should().Be("Ready to create Forecast Sheet from A1:B4 with 3 historical data rows and 2 forecast periods.");
        plan.SourceRange.Should().Be(sourceRange);
        plan.ForecastPeriods.Should().Be(2);
        plan.ChartType.Should().Be(ChartType.Line);
        plan.InvalidText.Should().BeEmpty();

        plan.InputExpectation.Should().NotBeNull();
        var input = plan.InputExpectation!;
        input.SourceRange.Should().Be(sourceRange);
        input.TimelineHeaderCell.Should().Be(Address(sheet.Id, "A1"));
        input.ValueHeaderCell.Should().Be(Address(sheet.Id, "B1"));
        input.TimelineRange.Should().Be(Range(sheet.Id, "A1:A4"));
        input.ValueRange.Should().Be(Range(sheet.Id, "B1:B4"));
        input.TimelineDataRange.Should().Be(Range(sheet.Id, "A2:A4"));
        input.ValueDataRange.Should().Be(Range(sheet.Id, "B2:B4"));
        input.HistoricalDataRowCount.Should().Be(3);

        plan.TryCreateCommand().Should().BeOfType<ForecastSheetCommand>().Which.Label.Should().Be("Forecast Sheet");
    }

    [Fact]
    public void CreatePlan_ResolvesForecastStartDateToTimelineObservation()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        for (var index = 0; index < 4; index++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 1), new DateTimeValue(
                DateTimeValue.FromDateTime(new DateTime(2024, 1, 1).AddMonths(index)).Value));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 2), new NumberValue((index + 1) * 10));
        }

        var plan = ForecastSheetPlanner.CreatePlan(
            workbook,
            Range(sheet.Id, "A1:B5"),
            forecastStartText: "2024-03-01");

        plan.IsReady.Should().BeTrue(plan.StatusText);
        plan.ForecastStartText.Should().Be("2024-03-01");
        plan.ForecastStartObservation.Should().Be(3);
        plan.TryCreateCommand().Should().BeOfType<ForecastSheetCommand>();
    }

    [Theory]
    [InlineData("2024-01-01")]
    [InlineData("not a timeline value")]
    public void CreatePlan_DefersForecastStartWithoutTwoEarlierObservationsOrTimelineMatch(string start)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new DateTimeValue(DateTimeValue.FromDateTime(new DateTime(2024, 1, 1)).Value));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new DateTimeValue(DateTimeValue.FromDateTime(new DateTime(2024, 2, 1)).Value));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new DateTimeValue(DateTimeValue.FromDateTime(new DateTime(2024, 3, 1)).Value));

        var plan = ForecastSheetPlanner.CreatePlan(workbook, Range(sheet.Id, "A1:B4"), forecastStartText: start);

        plan.IsReady.Should().BeFalse();
        plan.Status.Should().Be(ForecastSheetPlanStatus.InvalidForecastStart);
        plan.TryCreateCommand().Should().BeNull();
    }

    [Fact]
    public void CreatePlan_PreservesSelectedForecastChartTypeInCommand()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data");
        var plan = ForecastSheetPlanner.CreatePlan(workbook, Range(sheet.Id, "A1:B4"), 2, ChartType.Column);

        plan.ChartType.Should().Be(ChartType.Column);
        plan.TryCreateCommand().Should().BeOfType<ForecastSheetCommand>();
    }

    [Fact]
    public void CreatePlan_PreservesConfidenceOptionsAndSelectedLevelInCommand()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data");
        var plan = ForecastSheetPlanner.CreatePlan(
            workbook,
            Range(sheet.Id, "A1:B4"),
            forecastPeriods: 2,
            includeConfidenceInterval: true,
            confidenceLevel: 0.9);

        plan.IsReady.Should().BeTrue();
        plan.IncludeConfidenceInterval.Should().BeTrue();
        plan.ConfidenceLevel.Should().Be(0.9);
        plan.TryCreateCommand().Should().BeOfType<ForecastSheetCommand>();
    }

    [Fact]
    public void CreatePlan_DefersOutOfRangeConfidenceLevel()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data");

        var plan = ForecastSheetPlanner.CreatePlan(
            workbook,
            Range(sheet.Id, "A1:B4"),
            confidenceLevel: 1.0);

        plan.IsReady.Should().BeFalse();
        plan.Status.Should().Be(ForecastSheetPlanStatus.InvalidConfidenceLevel);
        plan.TryCreateCommand().Should().BeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(12)]
    public void CreatePlan_PreservesExcelSeasonalityOptions(int seasonalityOption)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data");

        var plan = ForecastSheetPlanner.CreatePlan(
            workbook,
            Range(sheet.Id, "A1:B4"),
            seasonalityOption: seasonalityOption);

        plan.IsReady.Should().BeTrue();
        plan.SeasonalityOption.Should().Be(seasonalityOption);
    }

    [Theory]
    [InlineData(8761)]
    [InlineData(-1)]
    public void CreatePlan_DefersUnsupportedSeasonalityOptions(int seasonalityOption)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data");

        var plan = ForecastSheetPlanner.CreatePlan(
            workbook,
            Range(sheet.Id, "A1:B4"),
            seasonalityOption: seasonalityOption);

        plan.IsReady.Should().BeFalse();
        plan.Status.Should().Be(ForecastSheetPlanStatus.InvalidSeasonality);
    }

    [Theory]
    [InlineData("2", 2)]
    [InlineData("8760", 8760)]
    public void TryParseSeasonalityPeriod_AcceptsManualPeriods(string input, int expected)
    {
        ForecastSheetPlanner.TryParseSeasonalityPeriod(input, out var period).Should().BeTrue();
        period.Should().Be(expected);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("8761")]
    [InlineData("monthly")]
    public void TryParseSeasonalityPeriod_RejectsInvalidManualPeriods(string input)
    {
        ForecastSheetPlanner.TryParseSeasonalityPeriod(input, out _).Should().BeFalse();
    }

    [Fact]
    public void CreatePlan_ExpandsSingleCellInsideValidTwoColumnCurrentRegionForEveryRenderer()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(Address(sheet.Id, "A1"), new TextValue("Month"));
        sheet.SetCell(Address(sheet.Id, "B1"), new TextValue("Revenue"));
        sheet.SetCell(Address(sheet.Id, "A2"), new NumberValue(1));
        sheet.SetCell(Address(sheet.Id, "B2"), new NumberValue(10));
        sheet.SetCell(Address(sheet.Id, "A3"), new NumberValue(2));
        sheet.SetCell(Address(sheet.Id, "B3"), new NumberValue(20));
        sheet.SetCell(Address(sheet.Id, "A4"), new NumberValue(3));
        sheet.SetCell(Address(sheet.Id, "B4"), new NumberValue(30));

        var plan = ForecastSheetPlanner.CreatePlan(
            workbook,
            new GridRange(Address(sheet.Id, "B3"), Address(sheet.Id, "B3")),
            forecastPeriods: 2);

        plan.IsReady.Should().BeTrue();
        plan.SourceRange.Should().Be(Range(sheet.Id, "A1:B4"));
        plan.InputExpectation!.SourceRange.Should().Be(Range(sheet.Id, "A1:B4"));
    }

    [Theory]
    [InlineData(" 12 ", 12u)]
    [InlineData("1", 1u)]
    public void CreatePlan_ParsesPositiveForecastPeriodsText(string input, uint expectedPeriods)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data");

        var plan = ForecastSheetPlanner.CreatePlan(workbook, Range(sheet.Id, "C5:D7"), input);

        plan.IsReady.Should().BeTrue();
        plan.ForecastPeriods.Should().Be(expectedPeriods);
    }

    [Theory]
    [InlineData("1", 1u)]
    [InlineData(" 12 ", 12u)]
    public void TryParseForecastPeriods_AcceptsPositiveWholeNumbers(string input, uint expected)
    {
        ForecastSheetPlanner.TryParseForecastPeriods(input, out var periods).Should().BeTrue();
        periods.Should().Be(expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("three")]
    public void TryParseForecastPeriods_RejectsBlankNonNumericAndNonPositiveInput(string input)
    {
        ForecastSheetPlanner.TryParseForecastPeriods(input, out var periods).Should().BeFalse();
        periods.Should().Be(0);
    }

    [Theory]
    [InlineData(null, ForecastSheetPlanStatus.NoSelection, "")]
    [InlineData("A1:A3", ForecastSheetPlanStatus.SourceRangeRequiresTwoColumns, "A1:A3")]
    [InlineData("A1:C3", ForecastSheetPlanStatus.SourceRangeRequiresTwoColumns, "A1:C3")]
    [InlineData("A1:B2", ForecastSheetPlanStatus.SourceRangeRequiresHeaderAndTwoDataRows, "A1:B2")]
    public void CreatePlan_DefersWhenSelectionIsMissingOrNotForecastSheetShaped(
        string? rangeText,
        ForecastSheetPlanStatus expectedStatus,
        string expectedRangeText)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data");
        GridRange? sourceRange = rangeText is null ? null : Range(sheet.Id, rangeText);

        var plan = ForecastSheetPlanner.CreatePlan(workbook, sourceRange, 3);

        plan.IsReady.Should().BeFalse();
        plan.IsDeferred.Should().BeTrue();
        plan.WorkflowState.Should().Be(ForecastSheetWorkflowState.Deferred);
        plan.Status.Should().Be(expectedStatus);
        plan.InputExpectation.Should().BeNull();
        plan.TryCreateCommand().Should().BeNull();
        plan.SourceRange?.ToString().Should().Be(string.IsNullOrEmpty(expectedRangeText) ? null : expectedRangeText);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("0", "0")]
    [InlineData("-1", "-1")]
    [InlineData("1.5", "1.5")]
    [InlineData("three", "three")]
    public void CreatePlan_DefersInvalidForecastPeriodsButKeepsValidRangeExpectations(
        string periodsText,
        string expectedInvalidText)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Data");
        var sourceRange = Range(sheet.Id, "A1:B3");

        var plan = ForecastSheetPlanner.CreatePlan(workbook, sourceRange, periodsText);

        plan.IsReady.Should().BeFalse();
        plan.IsDeferred.Should().BeTrue();
        plan.Status.Should().Be(ForecastSheetPlanStatus.InvalidForecastPeriods);
        plan.InvalidText.Should().Be(expectedInvalidText);
        plan.SourceRange.Should().Be(sourceRange);
        plan.InputExpectation.Should().NotBeNull();
        plan.InputExpectation!.HistoricalDataRowCount.Should().Be(2);
        plan.TryCreateCommand().Should().BeNull();
    }

    [Fact]
    public void CreatePlan_DefersWhenSourceRangeDoesNotBelongToWorkbook()
    {
        var workbook = new Workbook();
        workbook.AddSheet("Data");
        var sourceRange = Range(SheetId.New(), "A1:B3");

        var plan = ForecastSheetPlanner.CreatePlan(workbook, sourceRange, 3);

        plan.IsReady.Should().BeFalse();
        plan.Status.Should().Be(ForecastSheetPlanStatus.SourceRangeOutsideWorkbook);
        plan.SourceRange.Should().Be(sourceRange);
        plan.InputExpectation.Should().BeNull();
    }

    [Fact]
    public void CreatePlan_DefersWhenWorkbookStructureIsProtected()
    {
        var workbook = new Workbook { IsStructureProtected = true };
        var sheet = workbook.AddSheet("Data");
        var sourceRange = Range(sheet.Id, "A1:B3");

        var plan = ForecastSheetPlanner.CreatePlan(workbook, sourceRange, 3);

        plan.IsReady.Should().BeFalse();
        plan.Status.Should().Be(ForecastSheetPlanStatus.WorkbookStructureProtected);
        plan.SourceRange.Should().Be(sourceRange);
        plan.InputExpectation.Should().BeNull();
    }

    [Fact]
    public void CreatePlan_DefersWhenWorkbookIsMissing()
    {
        var sourceRange = Range(SheetId.New(), "A1:B3");

        var plan = ForecastSheetPlanner.CreatePlan(null, sourceRange, 3);

        plan.IsReady.Should().BeFalse();
        plan.Status.Should().Be(ForecastSheetPlanStatus.NoWorkbook);
        plan.SourceRange.Should().BeNull();
        plan.InputExpectation.Should().BeNull();
    }

    private static CellAddress Address(SheetId sheetId, string address) =>
        CellAddress.Parse(address, sheetId);

    private static GridRange Range(SheetId sheetId, string range) =>
        GridRange.Parse(range, sheetId);
}
