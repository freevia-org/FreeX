using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class ForecastSheetCommandTests
{
    [Fact]
    public void ForecastSheetCommand_HindcastsFromSelectedTimelinePointUsingOnlyEarlierObservations()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sales");
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Revenue"));
        for (uint observation = 1; observation <= 4; observation++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, observation + 1, 1), new NumberValue(observation));
            sheet.SetCell(new CellAddress(sheet.Id, observation + 1, 2), new NumberValue(observation * 10));
        }

        var command = new ForecastSheetCommand(
            new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 2)),
            forecastPeriods: 2,
            forecastStartObservation: 3);

        command.Apply(ctx).Success.Should().BeTrue();

        var forecast = workbook.GetSheetAt(0);
        forecast.GetValue(3, 3).Should().Be(new NumberValue(20));
        forecast.GetValue(3, 4).Should().Be(new NumberValue(20));
        forecast.GetValue(3, 5).Should().Be(new NumberValue(20));
        forecast.GetCell(4, 3)!.FormulaText.Should().Be("FORECAST.ETS(A4,B2:B3,A2:A3)");
        forecast.GetCell(4, 4)!.FormulaText.Should().Be("C4-FORECAST.ETS.CONFINT(A4,B2:B3,A2:A3)");
        forecast.GetCell(4, 5)!.FormulaText.Should().Be("C4+FORECAST.ETS.CONFINT(A4,B2:B3,A2:A3)");
        forecast.GetCell(5, 3)!.FormulaText.Should().Be("FORECAST.ETS(A5,B2:B3,A2:A3)");
        forecast.GetCell(6, 3)!.FormulaText.Should().Be("FORECAST.ETS(A6,B2:B3,A2:A3)");
        forecast.GetCell(7, 3)!.FormulaText.Should().Be("FORECAST.ETS(A7,B2:B3,A2:A3)");
        forecast.GetValue(5, 2).Should().Be(new NumberValue(40));
    }

    [Fact]
    public void ForecastSheetCommand_CreatesForecastWorksheetAndUndoRemovesIt()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sales");
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Revenue"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new NumberValue(3));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(30));

        var command = new ForecastSheetCommand(
            new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
            forecastPeriods: 2);

        var outcome = command.Apply(ctx);

        outcome.Success.Should().BeTrue();
        var forecastSheetId = workbook.GetSheetAt(0).Id;
        outcome.AffectedCells.Should().Equal(
            new CellAddress(forecastSheetId, 5, 3),
            new CellAddress(forecastSheetId, 5, 4),
            new CellAddress(forecastSheetId, 5, 5),
            new CellAddress(forecastSheetId, 6, 3),
            new CellAddress(forecastSheetId, 6, 4),
            new CellAddress(forecastSheetId, 6, 5));

        workbook.SheetCount.Should().Be(2);
        var forecast = workbook.GetSheetAt(0);
        forecast.Name.Should().Be("Forecast");
        forecast.GetValue(1, 1).Should().Be(new TextValue("Month"));
        forecast.GetValue(1, 2).Should().Be(new TextValue("Revenue"));
        forecast.GetValue(1, 3).Should().Be(new TextValue("Forecast"));
        forecast.GetValue(1, 4).Should().Be(new TextValue("Lower Confidence Bound"));
        forecast.GetValue(1, 5).Should().Be(new TextValue("Upper Confidence Bound"));
        forecast.ColumnWidths[3].Should().BeGreaterThan(forecast.DefaultColumnWidth);
        forecast.ColumnWidths[4].Should().BeGreaterThanOrEqualTo(21);
        forecast.ColumnWidths[5].Should().BeGreaterThanOrEqualTo(21);
        forecast.GetValue(4, 3).Should().Be(new NumberValue(30));
        forecast.GetValue(4, 4).Should().Be(new NumberValue(30));
        forecast.GetValue(4, 5).Should().Be(new NumberValue(30));
        forecast.GetValue(5, 1).Should().Be(new NumberValue(4));
        forecast.GetCell(5, 3)!.FormulaText.Should().Be("FORECAST.ETS(A5,B2:B4,A2:A4)");
        forecast.GetCell(5, 4)!.FormulaText.Should().Be("C5-FORECAST.ETS.CONFINT(A5,B2:B4,A2:A4)");
        forecast.GetCell(5, 5)!.FormulaText.Should().Be("C5+FORECAST.ETS.CONFINT(A5,B2:B4,A2:A4)");
        forecast.GetValue(6, 1).Should().Be(new NumberValue(5));
        forecast.GetCell(6, 3)!.FormulaText.Should().Be("FORECAST.ETS(A6,B2:B4,A2:A4)");
        forecast.GetCell(6, 4)!.FormulaText.Should().Be("C6-FORECAST.ETS.CONFINT(A6,B2:B4,A2:A4)");
        forecast.GetCell(6, 5)!.FormulaText.Should().Be("C6+FORECAST.ETS.CONFINT(A6,B2:B4,A2:A4)");

        command.Revert(ctx);

        workbook.SheetCount.Should().Be(1);
        workbook.GetSheetAt(0).Id.Should().Be(sheet.Id);
    }

    [Fact]
    public void ForecastSheetCommand_InsertsForecastChartOnGeneratedSheetAndUndoRemovesIt()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sales");
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Revenue"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new NumberValue(3));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(30));

        var command = new ForecastSheetCommand(
            new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
            forecastPeriods: 2);

        command.Apply(ctx).Success.Should().BeTrue();

        var forecast = workbook.GetSheetAt(0);
        forecast.Charts.Should().HaveCount(1);
        var chart = forecast.Charts[0];
        chart.Type.Should().Be(ChartType.Line);
        // Full layout: A..E across all data rows (3 historical + 2 forecast => rows 1..6).
        chart.DataRange.Start.Should().Be(new CellAddress(forecast.Id, 1, 1));
        chart.DataRange.End.Should().Be(new CellAddress(forecast.Id, 6, 5));
        ChartTypeSupport.GetDataSeriesCount(chart).Should().Be(4);
        chart.LegendPosition.Should().Be(ChartLegendPosition.Bottom);
        chart.Left.Should().BeGreaterThanOrEqualTo(550);
        chart.Width.Should().BeInRange(380, 420);
        chart.SeriesFormats.Should().Contain(f => f.SeriesIndex == 2 && f.DashStyle == ChartLineDashStyle.Dash);
        chart.SeriesFormats.Should().Contain(f => f.SeriesIndex == 3 && f.DashStyle == ChartLineDashStyle.Dash);

        command.Revert(ctx);

        workbook.SheetCount.Should().Be(1);
    }

    [Fact]
    public void ForecastSheetCommand_UsesSelectedColumnChartType()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sales");
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Revenue"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));

        var command = new ForecastSheetCommand(
            new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
            forecastPeriods: 1,
            ChartType.Column);

        command.Apply(ctx).Success.Should().BeTrue();
        var forecast = workbook.GetSheetAt(0);
        forecast.Charts.Should().ContainSingle().Which.Type.Should().Be(ChartType.Column);
        forecast.GetValue(4, 3).Should().Be(BlankValue.Instance);
        forecast.GetValue(4, 4).Should().Be(BlankValue.Instance);
        forecast.GetValue(4, 5).Should().Be(BlankValue.Instance);
    }

    [Fact]
    public void ForecastSheetCommand_OmitsConfidenceBoundsAndLimitsChartWhenOptionIsOff()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sales");
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Revenue"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));

        var command = new ForecastSheetCommand(
            new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
            forecastPeriods: 2,
            ChartType.Line,
            includeConfidenceInterval: false);

        var outcome = command.Apply(ctx);

        outcome.Success.Should().BeTrue();
        var forecast = workbook.GetSheetAt(0);
        outcome.AffectedCells.Should().Equal(
            new CellAddress(forecast.Id, 4, 3),
            new CellAddress(forecast.Id, 5, 3));
        forecast.GetValue(1, 4).Should().Be(BlankValue.Instance);
        forecast.GetValue(1, 5).Should().Be(BlankValue.Instance);
        forecast.GetCell(4, 3)!.FormulaText.Should().Be("FORECAST.ETS(A4,B2:B3,A2:A3)");
        forecast.GetCell(4, 4).Should().BeNull();
        forecast.GetCell(4, 5).Should().BeNull();
        forecast.GetValue(3, 3).Should().Be(new NumberValue(20));
        forecast.GetCell(3, 4).Should().BeNull();
        forecast.GetCell(3, 5).Should().BeNull();
        var chart = forecast.Charts.Single();
        chart.DataRange.End.Should().Be(new CellAddress(forecast.Id, 5, ForecastChartLayout.ForecastColumn));
        ChartTypeSupport.GetDataSeriesCount(chart).Should().Be(2);
    }

    [Fact]
    public void ForecastSheetCommand_UsesSelectedConfidenceLevelInBoundFormulas()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sales");
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Revenue"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));

        var command = new ForecastSheetCommand(
            new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
            forecastPeriods: 1,
            confidenceLevel: 0.9);

        command.Apply(ctx).Success.Should().BeTrue();
        var forecast = workbook.GetSheetAt(0);
        forecast.GetCell(4, 4)!.FormulaText.Should().Be("C4-FORECAST.ETS.CONFINT(A4,B2:B3,A2:A3,0.9)");
        forecast.GetCell(4, 5)!.FormulaText.Should().Be("C4+FORECAST.ETS.CONFINT(A4,B2:B3,A2:A3,0.9)");
    }

    [Theory]
    [InlineData(0, "FORECAST.ETS(A4,B2:B3,A2:A3,0)", "FORECAST.ETS.CONFINT(A4,B2:B3,A2:A3,0.95,0)")]
    [InlineData(12, "FORECAST.ETS(A4,B2:B3,A2:A3,12)", "FORECAST.ETS.CONFINT(A4,B2:B3,A2:A3,0.95,12)")]
    public void ForecastSheetCommand_UsesSelectedSeasonalityInForecastAndConfidenceFormulas(
        int seasonalityOption,
        string expectedForecastFormula,
        string expectedConfidenceFormula)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sales");
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Revenue"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));

        var command = new ForecastSheetCommand(
            new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
            forecastPeriods: 1,
            seasonalityOption: seasonalityOption);

        command.Apply(ctx).Success.Should().BeTrue();
        var forecast = workbook.GetSheetAt(0);
        forecast.GetCell(4, 3)!.FormulaText.Should().Be(expectedForecastFormula);
        forecast.GetCell(4, 4)!.FormulaText.Should().Be($"C4-{expectedConfidenceFormula}");
        forecast.GetCell(4, 5)!.FormulaText.Should().Be($"C4+{expectedConfidenceFormula}");
    }

    [Fact]
    public void ForecastSheetCommand_UsesMissingPointAndDuplicateOptionsAndCreatesUndoableStatisticsSheet()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sales");
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Revenue"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));

        var command = new ForecastSheetCommand(
            new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
            forecastPeriods: 1,
            confidenceLevel: 0.9,
            seasonalityOption: 12,
            includeForecastStatistics: true,
            dataCompletionOption: 0,
            aggregationOption: 7);

        command.Apply(ctx).Success.Should().BeTrue();
        workbook.SheetCount.Should().Be(3);
        var forecast = workbook.GetSheetAt(0);
        forecast.GetCell(4, 3)!.FormulaText.Should().Be("FORECAST.ETS(A4,B2:B3,A2:A3,12,0,7)");
        forecast.GetCell(4, 4)!.FormulaText.Should().Be("C4-FORECAST.ETS.CONFINT(A4,B2:B3,A2:A3,0.9,12,0,7)");
        var statistics = workbook.GetSheetAt(1);
        statistics.Name.Should().Be("Forecast Statistics");
        statistics.GetCell(2, 2)!.FormulaText.Should().Be("FORECAST.ETS.STAT('Forecast'!$B$2:$B$3,'Forecast'!$A$2:$A$3,1,12,0,7)");
        statistics.GetCell(9, 2)!.FormulaText.Should().Be("FORECAST.ETS.STAT('Forecast'!$B$2:$B$3,'Forecast'!$A$2:$A$3,8,12,0,7)");

        command.Revert(ctx);
        workbook.SheetCount.Should().Be(1);
        workbook.GetSheetAt(0).Id.Should().Be(sheet.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ForecastSheetCommand_ExtendsMonthlyDateTimelineAndCopiesDateFormat(bool uses1904DateSystem)
    {
        var workbook = new Workbook("test") { Uses1904DateSystem = uses1904DateSystem };
        var sheet = workbook.AddSheet("Sales");
        var ctx = new TestCommandContext(workbook);
        var dateStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "mmm-yy" });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Revenue"));

        var months = new[]
        {
            new DateTime(2024, 1, 31),
            new DateTime(2024, 2, 29),
            new DateTime(2024, 3, 31)
        };
        for (var index = 0; index < months.Length; index++)
        {
            var serial = DateTimeValue.FromDateTime(months[index]).Value - (uses1904DateSystem ? 1462 : 0);
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 1), new Cell
            {
                Value = new NumberValue(serial),
                StyleId = dateStyle
            });
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 2), new NumberValue((index + 1) * 100));
        }

        var command = new ForecastSheetCommand(
            new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
            forecastPeriods: 2);

        command.Apply(ctx).Success.Should().BeTrue();

        var forecast = workbook.GetSheetAt(0);
        forecast.GetValue(5, 1).Should().Be(new NumberValue(
            DateTimeValue.FromDateTime(new DateTime(2024, 4, 30)).Value - (uses1904DateSystem ? 1462 : 0)));
        forecast.GetValue(6, 1).Should().Be(new NumberValue(
            DateTimeValue.FromDateTime(new DateTime(2024, 5, 31)).Value - (uses1904DateSystem ? 1462 : 0)));
        forecast.GetCell(5, 1)!.StyleId.Should().Be(dateStyle);
        forecast.GetCell(6, 1)!.StyleId.Should().Be(dateStyle);
    }

    [Fact]
    public void ForecastSheetCommand_ExtendsQuarterlyCalendarTimelineFromNonFirstColumn()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sales");
        var ctx = new TestCommandContext(workbook);
        var dateStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "mmm-yy" });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 4), new TextValue("Quarter"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 5), new TextValue("Revenue"));

        var quarters = new[]
        {
            new DateTime(2024, 1, 31),
            new DateTime(2024, 4, 30),
            new DateTime(2024, 7, 31)
        };
        for (var index = 0; index < quarters.Length; index++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 4), new Cell
            {
                Value = new NumberValue(DateTimeValue.FromDateTime(quarters[index]).Value),
                StyleId = dateStyle
            });
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 5), new NumberValue((index + 1) * 100));
        }

        var command = new ForecastSheetCommand(
            new GridRange(new CellAddress(sheet.Id, 1, 4), new CellAddress(sheet.Id, 4, 5)),
            forecastPeriods: 2);

        command.Apply(ctx).Success.Should().BeTrue();

        var forecast = workbook.GetSheetAt(0);
        forecast.GetValue(5, 1).Should().Be(new NumberValue(
            DateTimeValue.FromDateTime(new DateTime(2024, 10, 31)).Value));
        forecast.GetValue(6, 1).Should().Be(new NumberValue(
            DateTimeValue.FromDateTime(new DateTime(2025, 1, 31)).Value));
        forecast.GetCell(5, 1)!.StyleId.Should().Be(dateStyle);
        forecast.GetCell(6, 1)!.StyleId.Should().Be(dateStyle);
    }

    [Fact]
    public void ForecastSheetCommand_InsertsImmediatelyBeforeSourceSheet()
    {
        var workbook = new Workbook("test");
        var overview = workbook.AddSheet("Overview");
        var sheet = workbook.AddSheet("Sales");
        var ctx = new TestCommandContext(workbook);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Revenue"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));

        var command = new ForecastSheetCommand(
            new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
            forecastPeriods: 1);

        command.Apply(ctx).Success.Should().BeTrue();

        workbook.Sheets.Select(candidate => candidate.Name).Should().Equal("Overview", "Forecast", "Sales");

        command.Revert(ctx);

        workbook.Sheets.Select(candidate => candidate.Id).Should().Equal(overview.Id, sheet.Id);
    }

    [Fact]
    public void ForecastSheetCommand_RejectsSourceRangeOutsideWorkbook()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sales");
        var ctx = new TestCommandContext(workbook);
        var staleSheetId = SheetId.New();

        var command = new ForecastSheetCommand(
            new GridRange(new CellAddress(staleSheetId, 1, 1), new CellAddress(staleSheetId, 4, 2)),
            forecastPeriods: 2);

        var outcome = command.Apply(ctx);

        outcome.Success.Should().BeFalse();
        outcome.ErrorMessage.Should().Contain("source range");
        workbook.SheetCount.Should().Be(1);
        workbook.GetSheetAt(0).Should().BeSameAs(sheet);
    }
}
