using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class ChartBoxWhiskerSlotTests
{
    [Fact]
    public void EmptyMiddleSeriesRetainsItsCategorySlot()
    {
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = new ChartModel { Type = ChartType.BoxAndWhisker, ShowLegend = false },
            Categories = ["row one", "row two", "row three"],
            Series =
            [
                new ChartSeriesData { SeriesIndex = 0, Name = "A", Values = [1, 2, 3, 4, 5] },
                new ChartSeriesData { SeriesIndex = 1, Name = "B", Values = [null, null, null, null, null] },
                new ChartSeriesData { SeriesIndex = 2, Name = "C", Values = [1, 2, 3, 4, 100] },
            ],
            PlotArea = new PlotRect(0, 0, 400, 300),
            TextMeasurer = new FixedTextMeasurer(),
        });

        var ticks = layout.CategoryAxis!.Ticks;
        Assert.Equal(new[] { "A", "B", "C" }, ticks.Select(tick => tick.Label));
        var boxes = layout.Series.Single(series => series.Kind == SeriesGeometryKind.Columns).Bars;
        Assert.Equal(2, boxes.Count);
        Assert.Equal(ticks[0].Position, boxes[0].Rect.Left + boxes[0].Rect.Width / 2, 6);
        Assert.Equal(ticks[2].Position, boxes[1].Rect.Left + boxes[1].Rect.Width / 2, 6);

        var whiskers = layout.Series.Single(series => series.Kind == SeriesGeometryKind.BoxWhiskers).Points;
        Assert.Equal(12, whiskers.Count);
        Assert.Equal(ticks[2].Position, whiskers[8].Position.X, 6);
        var outlier = Assert.Single(layout.Series.Single(series => series.Kind == SeriesGeometryKind.ScatterPoints).Points);
        Assert.Equal(100, outlier.DataY);
        Assert.Equal(ticks[2].Position, outlier.Position.X, 6);
    }

    private sealed class FixedTextMeasurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) =>
            new((text?.Length ?? 0) * fontSize * 0.6, fontSize);
    }
}
