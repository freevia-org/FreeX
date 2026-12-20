using FluentAssertions;
using Free.Shared.Drawing;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartDepthSelectionTests
{
    [Theory]
    [InlineData(ChartType.ThreeDArea)]
    [InlineData(ChartType.ThreeDLine)]
    public void Projected_faces_are_selectable(ChartType type)
    {
        var chart = Chart(type, c => c.ShowLegend = false);
        var request = Request(chart, ["A", "B", "C", "D", "E"],
            [Series(0, "Values", 20, 20, null, 20, 20)], new PlotRect(50, 40, 300, 200));
        var layout = ChartLayoutEngine.Layout(request);
        var map = ChartElementMapPlanner.Plan(chart, layout, 400, 300, request.TextMeasurer);
        var series = layout.Series[0];
        var shapes = map.Regions.Single(r => r.Element == ChartElementRef.ForSeries(0)).Shapes;
        var faces = type == ChartType.ThreeDArea
            ? ThreeDAreaProjection.Faces(series).Select(f => f.Points).ToArray()
            : ThreeDLineProjection.Ribbons(series).ToArray();

        faces.Should().NotBeEmpty();
        foreach (var face in faces)
        {
            var center = new LayoutPoint(face.Average(p => p.X), face.Average(p => p.Y));
            shapes.OfType<PolygonHitShape>().Should().Contain(s => s.Contains(center));
        }
    }
}
