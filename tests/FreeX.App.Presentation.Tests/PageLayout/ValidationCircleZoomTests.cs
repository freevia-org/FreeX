using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.ConditionalFormatting;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class ValidationCircleZoomTests
{
    [Theory]
    [InlineData(0.1)]
    [InlineData(0.5)]
    [InlineData(2.0)]
    public void BoundsScaleWithTheCellIncludingMinimumRadius(double zoom)
    {
        var cell = new LayoutRect(10, 20, 3, 5);
        var original = ValidationCircleLayoutPlanner.CalculateEllipseBounds(cell);
        var scaled = ValidationCircleLayoutPlanner.CalculateEllipseBounds(
            new LayoutRect(cell.Left * zoom, cell.Top * zoom, cell.Width * zoom, cell.Height * zoom), zoom);

        scaled.Left.Should().BeApproximately(original.Left * zoom, 1e-9);
        scaled.Top.Should().BeApproximately(original.Top * zoom, 1e-9);
        scaled.Width.Should().BeApproximately(original.Width * zoom, 1e-9);
        scaled.Height.Should().BeApproximately(original.Height * zoom, 1e-9);
    }
}
