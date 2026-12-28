using Avalonia.Controls;
using Avalonia.Headless;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaAutomaticChartTitleTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task AutomaticTitleRendersCurrentSeriesNameWithoutChangingSavedChart()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Book");
            var sheet = workbook.AddSheet("Sheet1");
            var chart = new ChartModel
            {
                Type = ChartType.Column, DataRange = GridRange.Parse("A1:A3", sheet.Id),
                FirstColIsCategories = false, FirstRowIsHeader = true, AutoTitleKept = true, ShowLegend = false
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A", "B"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Revenue", Values = [10, 20] }],
                PlotArea = new PlotRect(40, 20, 280, 170), TextMeasurer = new AvaloniaTextMeasurer()
            };
            var projected = LiveChartRangeDataLabelResolver.Apply(workbook, request, sheet.Id);
            var visual = AvaloniaChartVisualFactory.Render(chart, projected, WorkbookTheme.Office, 360, 240);
            Assert.Contains(visual.Canvas.Children.OfType<TextBlock>(), title => title.Text == "Revenue");
            Assert.Null(chart.Title);
            return true;
        }, CancellationToken.None);
    }
}
