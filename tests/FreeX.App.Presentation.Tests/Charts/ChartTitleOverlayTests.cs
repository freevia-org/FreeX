using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;
using FreeX.Core.Commands;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartTitleOverlayTests
{
    private sealed class Measurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontName, double fontSize, bool bold, bool italic)
            => new((text?.Length ?? 0) * fontSize / 2, fontSize + 4);
    }

    private static ChartLayoutRequest Request(ChartModel chart, bool reserve = true) => new()
    {
        Chart = chart, Categories = ["A", "B"],
        Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] }],
        PlotArea = new PlotRect(28, 28, 344, 244), TextMeasurer = new Measurer(),
        ChartWidth = 400, ChartHeight = 300, ReserveLegendGutter = reserve
    };

    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId id) => Workbook.GetSheet(id)!;
    }

    [Fact]
    public void OverlaySettingIsUndoableAndUnrelatedEditsPreserveIt()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel { Type = ChartType.Column, Title = "Revenue" };
        sheet.Charts.Add(chart);
        var context = new Context(workbook);
        var command = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions { TitleOverlay = true });
        command.Apply(context).Success.Should().BeTrue();
        chart.TitleOverlay.Should().BeTrue();
        var edit = new SetChartLayoutCommand(sheet.Id, chart.Id, new ChartLayoutOptions { Title = "Updated" });
        edit.Apply(context).Success.Should().BeTrue();
        chart.TitleOverlay.Should().BeTrue();
        edit.Revert(context);
        command.Revert(context);
        chart.TitleOverlay.Should().BeFalse();
        chart.Title.Should().Be("Revenue");
    }

    [Fact]
    public void AutomaticTitleReservesSpaceOnlyWhenOverlayIsDisabled()
    {
        var chart = new ChartModel { Type = ChartType.Column, Title = "Revenue", ChartTitleFontSize = 36, ShowLegend = false };
        var request = Request(chart);
        var outside = ChartLayoutEngine.Layout(request).PlotArea;
        chart.TitleOverlay = true;
        var overlay = ChartLayoutEngine.Layout(request).PlotArea;

        outside.Top.Should().BeGreaterThan(overlay.Top);
        outside.Bottom.Should().BeApproximately(overlay.Bottom, 0.001);
        ChartTitleLayout.ReserveAutomaticSpace(request).Should().BeSameAs(request);
    }

    [Fact]
    public void ManualTitleOrPlotAndHostOwnedLayoutKeepTheirPositions()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column, Title = "Revenue", ChartTitleFontSize = 36,
            TitleLayout = new ChartManualLayoutModel { Y = 0.2 }
        };
        var request = Request(chart);
        ChartTitleLayout.ReserveAutomaticSpace(request).Should().BeSameAs(request);
        chart.TitleLayout = null;
        chart.PlotAreaLayout = new ChartManualLayoutModel { X = 0.1 };
        ChartTitleLayout.ReserveAutomaticSpace(request).Should().BeSameAs(request);
        chart.PlotAreaLayout = null;
        var hostOwned = Request(chart, reserve: false);
        ChartTitleLayout.ReserveAutomaticSpace(hostOwned).Should().BeSameAs(hostOwned);
    }

    [Fact]
    public void VeryLargeTitleLeavesSpaceForThePlot()
    {
        var chart = new ChartModel { Type = ChartType.Column, Title = "Revenue", ChartTitleFontSize = 500 };
        var plot = ChartTitleLayout.ReserveAutomaticSpace(Request(chart)).PlotArea;
        plot.Height.Should().BeGreaterThan(100);
        plot.Bottom.Should().Be(272);
    }
}
