using Avalonia.Controls;
using Avalonia.Headless;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class LiveChartAxisNumberFormatTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task LinkedAxisUpdatesFromSourceStyleWithoutChangingSavedChart()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Linked axis");
            var sheet = workbook.AddSheet("Data");
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(0.25));
            var percent = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00%" });
            sheet.GetCell(2, 2)!.StyleId = percent;
            var chart = new ChartModel
            {
                Type = ChartType.Column, DataRange = GridRange.Parse("A1:B3", sheet.Id),
                YAxisNumberFormatSourceLinked = true, ShowLegend = false
            };
            ChartLayoutRequest Project()
            {
                var request = new ChartLayoutRequest
                {
                    Chart = chart, Categories = ["A", "B"],
                    Series = [new ChartSeriesData { SeriesIndex = 0, Values = [0.25, 0.5] }],
                    PlotArea = new PlotRect(40, 20, 300, 180), TextMeasurer = new AvaloniaTextMeasurer()
                };
                return LiveChartRangeDataLabelResolver.Apply(workbook, request, sheet.Id);
            }
            var projected = Project();
            Assert.Equal("0.00%", projected.Chart.YAxisNumberFormatCode);
            var layout = ChartLayoutEngine.Layout(projected);
            var canvas = new AvaloniaChartRenderer(projected.Chart, workbook.Theme).Render(layout, 400, 250);
            Assert.Contains(canvas.Children.OfType<TextBlock>(), label => label.Text?.Contains('%') == true);
            Assert.Null(chart.YAxisNumberFormatCode);

            sheet.GetCell(2, 2)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.000" });
            Assert.Equal("0.000", Project().Chart.YAxisNumberFormatCode);
            chart.YAxisNumberFormatSourceLinked = false;
            chart.YAxisNumberFormatCode = "0.0";
            Assert.Equal("0.0", Project().Chart.YAxisNumberFormatCode);
        }, CancellationToken.None);
    }

    [Fact]
    public void SecondaryAxisUsesItsReferencedSeriesOnAnotherSheet()
    {
        var workbook = new Workbook("Linked axes");
        var host = workbook.AddSheet("Host");
        var data = workbook.AddSheet("Data");
        data.SetCell(new CellAddress(data.Id, 2, 2), new NumberValue(12));
        data.SetCell(new CellAddress(data.Id, 2, 3), new NumberValue(0.5));
        data.GetCell(2, 2)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.0" });
        data.GetCell(2, 3)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0%" });
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:C3", host.Id),
            YAxisNumberFormatSourceLinked = true, SecondaryAxisNumberFormatSourceLinked = true,
            SecondaryAxisSeriesIndexes = [1],
            VerbatimSeriesFormulas = [new(0, "Data!$B$2:$B$3", null, null), new(1, "Data!$C$2:$C$3", null, null)]
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A"], Series = [],
            PlotArea = new PlotRect(0, 0, 200, 100), TextMeasurer = new AvaloniaTextMeasurer()
        };
        var projected = LiveChartAxisNumberFormatResolver.Apply(workbook, request).Chart;
        Assert.Equal("0.0", projected.YAxisNumberFormatCode);
        Assert.Equal("0%", projected.SecondaryAxisNumberFormatCode);
        Assert.Null(chart.SecondaryAxisNumberFormatCode);
    }
}
