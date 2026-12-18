using Free.Shared.Drawing;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartSourcePointSelectionTests
{
    [Fact]
    public void SelectionAndLabelDraggingUseSourceIndexesAfterFiltering()
    {
        var map = new ChartElementMap(400, 300, [])
        {
            NestedRegions =
            [
                new(ChartElementRef.ForDataPoint(3, 1), []),
                new(ChartElementRef.ForLegendEntry(1), [])
            ],
            LegendEntryLabels = new Dictionary<int, string?> { [1] = "Third" },
            DataLabelBoxes = [new DataLabelBox(3, 1, "Third", new LayoutPoint(), new LayoutRect())]
        };

        var translated = map.WithSourcePointIndexes([0, 2, 4], pointLegend: true);

        Assert.True(translated.Contains(ChartElementRef.ForDataPoint(3, 2)));
        Assert.True(translated.Contains(ChartElementRef.ForLegendEntry(2)));
        Assert.Equal("Third", translated.GetDisplayName(ChartElementRef.ForLegendEntry(2)));
        Assert.Equal(2, Assert.Single(translated.DataLabelBoxes).PointIndex);
        Assert.True(map.Contains(ChartElementRef.ForDataPoint(3, 1)));
    }

    [Fact]
    public void DraggingAVisibleLabelUpdatesItsOriginalSourcePoint()
    {
        var chart = new ChartModel { Type = ChartType.Column };
        chart.PointDataLabelFormats.Add(new ChartPointDataLabelFormat(3, 1));
        var bounds = new LayoutRect(20, 30, 40, 20);
        var map = new ChartElementMap(400, 300, [])
        {
            DataLabelBoxes = [new DataLabelBox(3, 1, "Third", bounds.Center, bounds)]
        }.WithSourcePointIndexes([0, 2, 4], pointLegend: false);

        var drag = ChartElementDragPlanner.Begin(chart, map, ChartElementRef.ForDataLabels(3), bounds.Center)!;
        drag.Update(new LayoutPoint(bounds.Center.X + 10, bounds.Center.Y + 10));
        var formats = drag.Complete()!.PointDataLabelFormats!;

        Assert.Equal(new[] { 1, 2 }, formats.Select(format => format.PointIndex));
    }

    [Fact]
    public void SeriesLegendIndexesRemainUnchanged()
    {
        var map = new ChartElementMap(400, 300, [])
        {
            NestedRegions = [new(ChartElementRef.ForLegendEntry(1), [])],
            LegendEntryLabels = new Dictionary<int, string?> { [1] = "Series" }
        };

        var translated = map.WithSourcePointIndexes([0, 2], pointLegend: false);

        Assert.True(translated.Contains(ChartElementRef.ForLegendEntry(1)));
        Assert.Equal("Series", translated.GetDisplayName(ChartElementRef.ForLegendEntry(1)));
    }
}
