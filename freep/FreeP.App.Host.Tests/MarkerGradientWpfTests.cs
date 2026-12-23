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
    public void LinearAndRadialBrushesUseShapeBounds()
    {
        var bounds = new LayoutRect(20, 40, 200, 80);
        var stops = new ResolvedFill.ResolvedGradientStop[]
        {
            new(0, new SrgbColor(255, 0, 0)), new(1, new SrgbColor(0, 0, 255))
        };
        var linear = (LinearGradientBrush)SlideCanvas.MakeMarkerGradientBrush(
            new ResolvedFill.Gradient(stops, GradientKind.Linear, 0), bounds);
        linear.MappingMode.Should().Be(BrushMappingMode.Absolute);
        linear.StartPoint.Should().Be(new Point(20, 80));
        linear.EndPoint.Should().Be(new Point(220, 80));
        var radial = (RadialGradientBrush)SlideCanvas.MakeMarkerGradientBrush(
            new ResolvedFill.Gradient(stops, GradientKind.Radial, 0), bounds);
        radial.Center.Should().Be(new Point(120, 80));
        radial.RadiusX.Should().Be(100);
        radial.RadiusY.Should().Be(40);
    }
}
