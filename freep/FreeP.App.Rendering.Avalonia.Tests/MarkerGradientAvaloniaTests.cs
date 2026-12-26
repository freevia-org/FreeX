using Avalonia;
using Avalonia.Media;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Avalonia;
using FreeP.Core.Model;

namespace FreeP.App.Rendering.Avalonia.Tests;

public sealed class MarkerGradientAvaloniaTests
{
    [Fact]
    public void PartialPathStrokeAndMarkersShareShapeGradientCoordinates()
    {
        var bounds = new LayoutRect(20, 40, 200, 80);
        var stops = new ResolvedFill.ResolvedGradientStop[]
        {
            new(0, new SrgbColor(255, 0, 0)), new(1, new SrgbColor(0, 0, 255))
        };
        // The custom path spans only x=60..140 within the shape's x=20..220.
        // Both its stroke and its markers use this same pen.
        var pen = SlideCanvas.MakeShapePen(new ResolvedOutline.Gradient(
            new ResolvedFill.Gradient(stops, GradientKind.Linear, 0), 2, OutlineDash.Dash), bounds)!;
        var linear = (LinearGradientBrush)pen.Brush!;
        linear.StartPoint.Unit.Should().Be(RelativeUnit.Absolute);
        linear.StartPoint.Point.Should().Be(new Point(20, 80));
        linear.EndPoint.Point.Should().Be(new Point(220, 80));
        pen.DashStyle.Should().NotBeNull();
        var radial = (RadialGradientBrush)SlideCanvas.MakeShapePen(new ResolvedOutline.Gradient(
            new ResolvedFill.Gradient(stops, GradientKind.Radial, 0), 2, OutlineDash.Solid), bounds)!.Brush!;
        radial.Center.Point.Should().Be(new Point(120, 80));
        radial.RadiusX.Unit.Should().Be(RelativeUnit.Absolute);
        radial.RadiusX.Scalar.Should().Be(100);
        radial.RadiusY.Scalar.Should().Be(40);
    }
}
