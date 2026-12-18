using FluentAssertions;
using FreeX.App.Presentation.Sparklines;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Sparklines;

public sealed class SparklineLineMarkerColorPlannerTests
{
    [Fact]
    public void Resolve_UsesExtremeToleranceAndRolePrecedenceForFiniteValues()
    {
        var high = new CellColor(1, 2, 3);
        var low = new CellColor(4, 5, 6);
        var first = new CellColor(7, 8, 9);
        var last = new CellColor(10, 11, 12);
        var model = new SparklineModel
        {
            ShowMarkers = true,
            ShowNegativePoints = true,
            ShowFirstPoint = true,
            ShowLastPoint = true,
            ShowHighPoint = true,
            ShowLowPoint = true,
            HighPointColor = high,
            LowPointColor = low,
            FirstPointColor = first,
            LastPointColor = last,
        };

        var colors = SparklineLineMarkerColorPlanner.Resolve(model, [double.NaN, -2, -2 + 1e-11, 0, 3, 3 - 1e-11, double.PositiveInfinity]);
        colors.Should().Equal([null, low, low, new CellColor(33, 115, 70), high, high, null]);
    }

    [Fact]
    public void Resolve_HandlesSinglePointAndDisabledMarkers()
    {
        var first = new CellColor(7, 8, 9);
        var last = new CellColor(10, 11, 12);
        var model = new SparklineModel
        {
            ShowFirstPoint = true,
            ShowLastPoint = true,
            FirstPointColor = first,
            LastPointColor = last,
        };
        SparklineLineMarkerColorPlanner.Resolve(model, [double.NaN, 1, double.NaN])
            .Should().Equal([null, last, null]);
        model.ShowFirstPoint = false;
        model.ShowLastPoint = false;
        SparklineLineMarkerColorPlanner.Resolve(model, [1, 2]).Should().Equal([null, null]);
    }
}
