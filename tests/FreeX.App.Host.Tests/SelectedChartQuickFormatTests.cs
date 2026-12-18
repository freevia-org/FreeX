using FluentAssertions;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed class SelectedChartQuickFormatTests
{
    [Theory]
    [InlineData(ChartQuickCommand.SeriesWidth, ChartElementKind.Series)]
    [InlineData(ChartQuickCommand.SeriesDash, ChartElementKind.DataPoint)]
    [InlineData(ChartQuickCommand.SeriesMarkerSize, ChartElementKind.Series)]
    public void QuickFormat_UsesSelectedSeriesAndSupportsHistory(ChartQuickCommand kind, ChartElementKind elementKind)
    {
        var (workbook, sheet, chart) = CreateChart();
        var first = new ChartSeriesFormat(0, StrokeThickness: 2, DashStyle: ChartLineDashStyle.Solid, MarkerSize: 5);
        var second = new ChartSeriesFormat(1, StrokeThickness: 2.25, DashStyle: ChartLineDashStyle.Dash, MarkerSize: 7);
        chart.SeriesFormats.AddRange([first, second]);
        var bus = new CommandBus(_ => new TestCommandContext(workbook));
        var plan = MainWindow.PlanSelectedChartQuickCommand(
            sheet.Id, sheet, chart.Id, Descriptor(kind), new ChartElementRef(elementKind, 1));

        bus.Execute(workbook.Id, plan.Command!).Success.Should().BeTrue();
        chart.SeriesFormats.Single(f => f.SeriesIndex == 0).Should().Be(first);
        var changed = chart.SeriesFormats.Single(f => f.SeriesIndex == 1);
        changed.Should().NotBe(second);
        bus.Undo(workbook.Id).Success.Should().BeTrue();
        chart.SeriesFormats.Single(f => f.SeriesIndex == 1).Should().Be(second);
        bus.Redo(workbook.Id).Success.Should().BeTrue();
        chart.SeriesFormats.Single(f => f.SeriesIndex == 1).Should().Be(changed);
    }

    [Theory]
    [InlineData(ChartElementKind.ChartTitle, 1)]
    [InlineData(ChartElementKind.Series, 99)]
    public void QuickFormat_UnknownSelectionFallsBackToFirstSeries(ChartElementKind kind, int index)
    {
        var (workbook, sheet, chart) = CreateChart();
        var bus = new CommandBus(_ => new TestCommandContext(workbook));
        var plan = MainWindow.PlanSelectedChartQuickCommand(
            sheet.Id, sheet, chart.Id, ChartQuickCommandCatalog.SeriesWidth, new ChartElementRef(kind, index));
        bus.Execute(workbook.Id, plan.Command!).Success.Should().BeTrue();
        chart.SeriesFormats.Should().ContainSingle(f => f.SeriesIndex == 0);
    }

    private static ChartQuickCommandDescriptor Descriptor(ChartQuickCommand kind) => kind switch
    {
        ChartQuickCommand.SeriesWidth => ChartQuickCommandCatalog.SeriesWidth,
        ChartQuickCommand.SeriesDash => ChartQuickCommandCatalog.SeriesDash,
        _ => ChartQuickCommandCatalog.SeriesMarkerSize
    };

    private static (Workbook Workbook, Sheet Sheet, ChartModel Chart) CreateChart()
    {
        var workbook = new Workbook("Charts");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel
        {
            Type = ChartType.Line,
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3)),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            IsVisible = true
        };
        sheet.Charts.Add(chart);
        return (workbook, sheet, chart);
    }
}
