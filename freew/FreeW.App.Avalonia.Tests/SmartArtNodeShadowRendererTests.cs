using Avalonia;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia.Tests;

public sealed class SmartArtNodeShadowRendererTests
{
    [Fact]
    public void BoxShadow_PreservesBlurOpacityAndProjectedDepth()
    {
        var shadows = SmartArtNodeShadowRenderer.BoxShadow(0.6, 12, 8);
        shadows.Count.Should().Be(1);
        var shadow = shadows[0];
        shadow.Blur.Should().Be(12);
        shadow.OffsetX.Should().BeApproximately(8 / Math.Sqrt(2), 0.0001);
        shadow.OffsetY.Should().BeApproximately(8 / Math.Sqrt(2), 0.0001);
        shadow.Color.A.Should().Be(153);
        SmartArtNodeShadowRenderer.BoxShadow(0, 12, 8).Count.Should().Be(0);
    }

    [Fact]
    public async Task PolygonShadow_BlurProducesFalloffAndZeroOpacityDrawsNothing()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(new Point(10, 10), true);
                path.LineTo(new Point(50, 10));
                path.LineTo(new Point(30, 40));
                path.EndFigure(true);
            }

            var empty = new DrawingGroup();
            using (var context = empty.Open())
                SmartArtNodeShadowRenderer.DrawPolygon(context, geometry, 0, 12, 8);
            empty.Children.Should().BeEmpty();

            var sharp = new DrawingGroup();
            using (var context = sharp.Open())
                SmartArtNodeShadowRenderer.DrawPolygon(context, geometry, 0.6, 0, 8);

            var blurred = new DrawingGroup();
            using (var context = blurred.Open())
                SmartArtNodeShadowRenderer.DrawPolygon(context, geometry, 0.6, 12, 8);

            var sharpDrawings = GeometryDrawings(sharp).ToList();
            var blurDrawings = GeometryDrawings(blurred).ToList();
            sharpDrawings.Should().ContainSingle();
            blurDrawings.Count.Should().BeGreaterThan(sharpDrawings.Count);
            blurDrawings.Where(d => d.Pen is not null).Should().NotBeEmpty();
            blurDrawings.Select(d => ((ISolidColorBrush)d.Brush!).Color.A).Distinct().Count()
                .Should().BeGreaterThan(1);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task OutlineShadow_DoesNotFillTransparentShapes()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var geometry = new RectangleGeometry(new Rect(10, 10, 40, 30), 4, 4);
            var empty = new DrawingGroup();
            using (var context = empty.Open())
                SmartArtNodeShadowRenderer.DrawOutline(context, geometry, 0.6, 12, 8, 0);
            empty.Children.Should().BeEmpty();

            var outline = new DrawingGroup();
            using (var context = outline.Open())
                SmartArtNodeShadowRenderer.DrawOutline(context, geometry, 0.6, 12, 8, 2);
            var drawings = GeometryDrawings(outline).ToList();
            drawings.Should().NotBeEmpty();
            drawings.Should().OnlyContain(d => d.Brush == null && d.Pen != null);
            drawings.Select(d => d.Pen!.Thickness).Distinct().Count().Should().BeGreaterThan(1);
        });
        ran.Should().BeTrue();
    }

    private static IEnumerable<GeometryDrawing> GeometryDrawings(DrawingGroup group)
    {
        foreach (var drawing in group.Children)
        {
            if (drawing is GeometryDrawing geometry)
                yield return geometry;
            if (drawing is DrawingGroup nested)
                foreach (var child in GeometryDrawings(nested))
                    yield return child;
        }
    }
}
