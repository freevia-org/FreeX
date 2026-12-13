using FluentAssertions;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartSecondaryAxisFormatTests
{
    [Fact]
    public void Format_pane_uses_secondary_scale_and_does_not_offer_primary_axis_controls()
    {
        var chart = ComboChart();
        var pane = ChartFormatPanePlanner.Build(chart, new ChartElementRef(ChartElementKind.SecondaryValueAxis));

        pane.Rows.Select(row => row.Id).Should().Equal(
            ChartFormatPanePlanner.RowMinimum,
            ChartFormatPanePlanner.RowMaximum,
            ChartFormatPanePlanner.RowMajorUnit,
            ChartFormatPanePlanner.RowLogScale,
            ChartFormatPanePlanner.RowResetBounds);
        pane.Rows.Select(row => row.Value).Should().Equal("1", "1000", "100", "true", "");
        pane.MoreOptionsTarget.Should().Be(ChartElementFormatTarget.SecondaryAxis);
    }

    [Fact]
    public void Format_pane_plans_secondary_scale_edits_and_reset_without_touching_primary_scale()
    {
        var chart = ComboChart();
        var element = new ChartElementRef(ChartElementKind.SecondaryValueAxis);

        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowMinimum, "2")!
            .SecondaryAxisMinimum.Should().Be(2);
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowMaximum, "2000")!
            .SecondaryAxisMaximum.Should().Be(2000);
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowMajorUnit, "200")!
            .SecondaryAxisMajorUnit.Should().Be(200);
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowLogScale, "false")!
            .SecondaryAxisLogScale.Should().BeFalse();
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowResetBounds, "")!
            .ClearSecondaryAxisBounds.Should().BeTrue();
        ChartFormatPanePlanner.Plan(chart, element, ChartFormatPanePlanner.RowMajorUnit, "0").Should().BeNull();
    }

    [Fact]
    public void Full_axis_dialog_planner_reads_and_plans_only_secondary_axis_properties()
    {
        var chart = ComboChart();

        var input = ChartAxisPlanner.Read(chart, useXAxis: false, useSecondaryAxis: true);
        input.UseSecondaryAxis.Should().BeTrue();
        input.Minimum.Should().Be(1);
        input.Maximum.Should().Be(1000);
        input.MajorUnit.Should().Be(100);
        input.MinorUnit.Should().Be(10);
        input.LogScale.Should().BeTrue();
        input.NumberFormat.Should().Be(ChartDataLabelNumberFormat.Percent);

        var options = ChartAxisPlanner.Plan(input with { Minimum = 2, Maximum = 2000, LogScale = false });
        options.SecondaryAxisMinimum.Should().Be(2);
        options.SecondaryAxisMaximum.Should().Be(2000);
        options.SecondaryAxisMajorUnit.Should().Be(100);
        options.SecondaryAxisMinorUnit.Should().Be(10);
        options.SecondaryAxisLogScale.Should().BeFalse();
        options.SecondaryAxisNumberFormat.Should().Be(ChartDataLabelNumberFormat.Percent);
        options.YAxisMinimum.Should().BeNull();
        options.YAxisMaximum.Should().BeNull();
        options.YAxisMajorUnit.Should().BeNull();
        options.ShowYAxisMajorGridlines.Should().BeNull();
    }

    [Fact]
    public void Secondary_axis_selection_routes_to_the_secondary_axis_format_dialog()
    {
        ChartElementCommandPlanner.GetFormatTarget(
            ComboChart(),
            new ChartElementRef(ChartElementKind.SecondaryValueAxis))
            .Should().Be(ChartElementFormatTarget.SecondaryAxis);
    }

    [Fact]
    public void Layout_command_applies_and_undoes_secondary_scale_independently()
    {
        var (chart, context, sheet) = AddChart();
        var originalMinimum = chart.SecondaryAxisMinimum;
        var originalMaximum = chart.SecondaryAxisMaximum;
        var originalMajorUnit = chart.SecondaryAxisMajorUnit;
        var originalMinorUnit = chart.SecondaryAxisMinorUnit;
        var originalLogScale = chart.SecondaryAxisLogScale;
        var originalLogBase = chart.SecondaryAxisLogBase;
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions
        {
            SecondaryAxisMinimum = 2,
            SecondaryAxisMaximum = 2000,
            SecondaryAxisMajorUnit = 200,
            SecondaryAxisMinorUnit = 20,
            SecondaryAxisLogScale = false,
            SecondaryAxisNumberFormat = ChartDataLabelNumberFormat.Number,
        });

        command.Apply(context).Success.Should().BeTrue();
        chart.SecondaryAxisMinimum.Should().Be(2);
        chart.SecondaryAxisMaximum.Should().Be(2000);
        chart.SecondaryAxisMajorUnit.Should().Be(200);
        chart.SecondaryAxisMinorUnit.Should().Be(20);
        chart.SecondaryAxisLogScale.Should().BeFalse();
        chart.SecondaryAxisNumberFormat.Should().Be(ChartDataLabelNumberFormat.Number);
        chart.YAxisMinimum.Should().Be(-10);
        chart.YAxisMaximum.Should().Be(10);

        command.Revert(context);
        chart.SecondaryAxisMinimum.Should().Be(originalMinimum);
        chart.SecondaryAxisMaximum.Should().Be(originalMaximum);
        chart.SecondaryAxisMajorUnit.Should().Be(originalMajorUnit);
        chart.SecondaryAxisMinorUnit.Should().Be(originalMinorUnit);
        chart.SecondaryAxisLogScale.Should().Be(originalLogScale);
        chart.SecondaryAxisLogBase.Should().Be(originalLogBase);
        chart.SecondaryAxisNumberFormat.Should().Be(ChartDataLabelNumberFormat.Percent);
        chart.YAxisMinimum.Should().Be(-10);
        chart.YAxisMaximum.Should().Be(10);
    }

    [Fact]
    public void Resetting_secondary_bounds_clears_only_the_secondary_scale()
    {
        var (chart, context, sheet) = AddChart();
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions
        {
            ClearSecondaryAxisBounds = true,
        });

        command.Apply(context).Success.Should().BeTrue();
        chart.SecondaryAxisMinimum.Should().BeNull();
        chart.SecondaryAxisMaximum.Should().BeNull();
        chart.SecondaryAxisMajorUnit.Should().BeNull();
        chart.SecondaryAxisMinorUnit.Should().BeNull();
        chart.SecondaryAxisLogScale.Should().BeFalse();
        chart.YAxisMinimum.Should().Be(-10);
        chart.YAxisMaximum.Should().Be(10);

        command.Revert(context);
        chart.SecondaryAxisMinimum.Should().Be(1);
        chart.SecondaryAxisMaximum.Should().Be(1000);
        chart.SecondaryAxisMajorUnit.Should().Be(100);
        chart.SecondaryAxisMinorUnit.Should().Be(10);
        chart.SecondaryAxisLogScale.Should().BeTrue();
        chart.YAxisMinimum.Should().Be(-10);
        chart.YAxisMaximum.Should().Be(10);
    }

    [Fact]
    public void Undo_preserves_an_unspecified_secondary_log_scale()
    {
        var (chart, context, sheet) = AddChart();
        chart.SecondaryAxisLogScale = null;
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions
        {
            SecondaryAxisMinimum = 2,
        });

        command.Apply(context).Success.Should().BeTrue();
        command.Revert(context);

        chart.SecondaryAxisLogScale.Should().BeNull();
    }

    private static ChartModel ComboChart() => new()
    {
        Type = ChartType.Column,
        ShowSecondaryAxis = true,
        SecondaryAxisSeriesIndexes = [1],
        YAxisMinimum = -10,
        YAxisMaximum = 10,
        YAxisMajorUnit = 2,
        YAxisLogScale = false,
        SecondaryAxisMinimum = 1,
        SecondaryAxisMaximum = 1000,
        SecondaryAxisMajorUnit = 100,
        SecondaryAxisMinorUnit = 10,
        SecondaryAxisLogScale = true,
        SecondaryAxisLogBase = 10,
        SecondaryAxisNumberFormat = ChartDataLabelNumberFormat.Percent,
    };

    private static (ChartModel Chart, InMemoryCommandContext Context, Sheet Sheet) AddChart()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = ComboChart();
        chart.DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 4));
        sheet.Charts.Add(chart);
        return (chart, new InMemoryCommandContext(workbook), sheet);
    }

    private sealed class InMemoryCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }
}
