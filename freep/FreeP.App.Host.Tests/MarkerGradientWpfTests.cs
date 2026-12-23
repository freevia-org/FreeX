using System.Windows;
using System.Windows.Media;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Wpf;
using FreeP.Core.Model;

namespace FreeP.App.Host.Tests;

public sealed class MarkerGradientWpfTests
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
        var linear = (LinearGradientBrush)pen.Brush;
        linear.MappingMode.Should().Be(BrushMappingMode.Absolute);
        linear.StartPoint.Should().Be(new Point(20, 80));
        linear.EndPoint.Should().Be(new Point(220, 80));
        pen.DashStyle.Should().NotBeNull();
        var radial = (RadialGradientBrush)SlideCanvas.MakeShapePen(new ResolvedOutline.Gradient(
            new ResolvedFill.Gradient(stops, GradientKind.Radial, 0), 2, OutlineDash.Solid), bounds)!.Brush;
        radial.Center.Should().Be(new Point(120, 80));
        radial.RadiusX.Should().Be(100);
        radial.RadiusY.Should().Be(40);
    }
}
