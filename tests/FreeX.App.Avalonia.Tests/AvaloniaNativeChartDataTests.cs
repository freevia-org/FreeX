using Avalonia.Controls;
using Avalonia.Headless;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaNativeChartDataTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ReloadedNoncontiguousSeriesUseTheirOriginalColumns()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Mapped chart");
            var sheet = workbook.AddSheet("Data");
            sheet.Charts.Add(new ChartModel
            {
                Type = ChartType.Column,
                DataRange = GridRange.Parse("A1:D3", sheet.Id),
                SeriesColumnMappings = [new(0, 2), new(1, 4)]
            });
            using var stream = new MemoryStream();
            var adapter = new FreeX.Core.IO.NativeJsonAdapter();
            adapter.Save(workbook, stream);
            stream.Position = 0;
            var loaded = adapter.Load(stream).GetSheetAt(0).Charts.Single();
            static bool Cell(uint row, uint column, out double value, out string text)
            {
                value = row == 1 ? 0 : column * 10 + row;
                text = row == 1 ? new[] { "Month", "Sales", "Ignored", "Cost" }[column - 1]
                    : column == 1 ? (row == 2 ? "Jan" : "Feb") : value.ToString();
                return true;
            }
            var request = ChartLayoutRequestBuilder.TryBuild(loaded, new PlotRect(40, 20, 240, 150),
                Cell, new AvaloniaTextMeasurer());
            Assert.NotNull(request);
            Assert.Equal(2, request.Series.Count);
            Assert.Equal(new double?[] { 22, 23 }, request.Series.Single(series => series.SeriesIndex == 0).Values);
            Assert.Equal(new double?[] { 42, 43 }, request.Series.Single(series => series.SeriesIndex == 1).Values);
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ReloadedCachedSeriesRemainRenderable()
    {
        await Session.Dispatch(() =>
        {
            var workbook = new Workbook("Cached chart");
            var sheet = workbook.AddSheet("Data");
            sheet.Charts.Add(new ChartModel
            {
                Type = ChartType.Line,
                DataRange = new(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1)),
                ShowLegend = true,
                EmbeddedSeriesData =
                [
                    new(0, "Revenue", ["Jan", "Feb", "Mar"], [10, null, 30]),
                    new(1, "Cost", ["Jan", "Feb", "Mar"], [4, 5, 6])
                ]
            });
            using var stream = new MemoryStream();
            var adapter = new FreeX.Core.IO.NativeJsonAdapter();
            adapter.Save(workbook, stream);
            stream.Position = 0;
            var loaded = adapter.Load(stream).GetSheetAt(0).Charts.Single();
            static bool NoCell(uint row, uint column, out double value, out string text)
            {
                value = 0;
                text = "";
                return false;
            }
            var request = ChartLayoutRequestBuilder.TryBuild(loaded, new PlotRect(40, 20, 240, 150),
                NoCell, new AvaloniaTextMeasurer());
            Assert.NotNull(request);
            Assert.Equal(2, request.Series.Count);
            Assert.Equal(new[] { "Jan", "Feb", "Mar" }, request.Categories);
            var canvas = new AvaloniaChartRenderer(loaded, WorkbookTheme.Office)
                .Render(ChartLayoutEngine.Layout(request), 360, 240);
            Assert.Contains(canvas.Children.OfType<TextBlock>(), text => text.Text == "Revenue");
            Assert.Contains(canvas.Children.OfType<TextBlock>(), text => text.Text == "Cost");
            return true;
        }, CancellationToken.None);
    }
}
