using Avalonia;
using FluentAssertions;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Avalonia;
using Free.Shared.Drawing;

namespace FreeP.App.Rendering.Avalonia.Tests;

public sealed class Scene3dProjectionAvaloniaTests
{
    [Fact]
    public void RightUpProjection_MapsCenterAndXAxisThroughAvaloniaMatrix()
    {
        var projection = Scene3dProjectionPlanner.Plan(new LayoutRect(10, 20, 100, 60), "isometricRightUp");
        var matrix = SlideCanvas.ToAvaloniaMatrix(projection);
        var center = matrix.Transform(new Point(60, 50));
        var x = matrix.Transform(new Point(70, 50));
        center.X.Should().BeApproximately(60, 1e-10);
        center.Y.Should().BeApproximately(50, 1e-10);
        x.X.Should().BeApproximately(60 + 10 * Math.Sqrt(0.5), 1e-10);
        x.Y.Should().BeApproximately(50 - 10 / Math.Sqrt(6), 1e-10);
    }
}
