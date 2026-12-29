using Avalonia.Headless;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class LiveChartDataLabelNumberFormatTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task LinkedLabelsFollowIndividualSourceCellsAndPreserveOverrides()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Linked labels");
            var host = workbook.AddSheet("Host");
            var data = workbook.AddSheet("Data");
            data.SetCell(new CellAddress(data.Id, 2, 2), new NumberValue(0.25));
            data.SetCell(new CellAddress(data.Id, 4, 2), new NumberValue(0.5));
            data.GetCell(2, 2)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00%" });
            data.GetCell(4, 2)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.0%" });
            var chart = new ChartModel
            {
                Type = ChartType.Column, DataRange = GridRange.Parse("A1:B4", host.Id),
                ShowDataLabels = true, ShowDataLabelValue = true, DataLabelNumberFormatSourceLinked = true,
                VerbatimSeriesFormulas = [new(0, "Data!$B$2:$B$4", null, null)],
                PointDataLabelFormats = [new(0, 1, NumberFormatCode: "0.000", NumberFormatSourceLinked: false)]
            };
            ChartLayoutRequest Request() => new()
            {
                Chart = chart, Categories = ["A", "C"], SourcePointIndexes = [0, 2],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [0.25, 0.5] }],
                PlotArea = new PlotRect(40, 20, 300, 180), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var projected = LiveChartDataLabelNumberFormatResolver.Apply(workbook, Request());
            Assert.Equal("0.00%", projected.SourceDataLabelNumberFormats![(0, 0)]);
            Assert.Equal("0.000", projected.Chart.PointDataLabelFormats.Single(item => item.PointIndex == 1).NumberFormatCode);
            var labels = ChartLayoutEngine.Layout(projected).DataLabels.Select(label => label.Text).ToArray();
            Assert.Contains("25.00%", labels);
            Assert.Contains("0.500", labels);
            Assert.Single(chart.PointDataLabelFormats);

            chart.PointDataLabelFormats = [];
            projected = LiveChartDataLabelNumberFormatResolver.Apply(workbook, Request());
            Assert.Equal("0.0%", projected.SourceDataLabelNumberFormats![(0, 1)]);
            data.GetCell(4, 2)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.000%" });
            projected = LiveChartDataLabelNumberFormatResolver.Apply(workbook, Request());
            Assert.Equal("0.000%", projected.SourceDataLabelNumberFormats![(0, 1)]);
        }, CancellationToken.None);
    }

    [Fact]
    public void SeriesAndPointLinkSettingsOverrideChartSetting()
    {
        var workbook = new Workbook("Overrides");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(2));
        sheet.GetCell(2, 2)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.0" });
        sheet.GetCell(2, 3)!.StyleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00" });
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:C2", sheet.Id),
            DataLabelNumberFormatSourceLinked = false,
            SeriesDataLabelFormats = [new(0, NumberFormatSourceLinked: true), new(1, NumberFormatCode: "0%")],
            PointDataLabelFormats = [new(0, 0, NumberFormatCode: "0.000")]
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1] }, new ChartSeriesData { SeriesIndex = 1, Values = [2] }],
            PlotArea = new PlotRect(0, 0, 200, 100), TextMeasurer = new AvaloniaTextMeasurer()
        };
        Assert.Same(request, LiveChartDataLabelNumberFormatResolver.Apply(workbook, request));
    }
}
