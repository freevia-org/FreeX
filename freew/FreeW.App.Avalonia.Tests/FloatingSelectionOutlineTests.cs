using Avalonia;
using Avalonia.Media;
using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia.Tests;

public sealed class FloatingSelectionOutlineTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(45, false)]
    [InlineData(90, true)]
    public async Task Outline_follows_object_transform_with_upright_handles(double angle, bool flip)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var rect = new Rect(100, 120, 160, 60);
            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
                DocumentView.DrawFloatingSelection(context, rect, angle, flip, false);

            var groups = drawing.Children.OfType<DrawingGroup>().ToArray();
            if (angle != 0 || flip)
            {
                var outline = groups.Single(group => group.Transform is MatrixTransform);
                var matrix = ((MatrixTransform)outline.Transform!).Matrix;
                var topLeft = matrix.Transform(rect.TopLeft);
                var topRight = matrix.Transform(rect.TopRight);
                Math.Abs(topRight.Y - topLeft.Y).Should().BeGreaterThan(50);
                outline.Children.OfType<GeometryDrawing>().Should().ContainSingle();
            }
            else
            {
                groups.Should().NotContain(group => group.Transform is MatrixTransform);
            }

            // Handle squares are drawn outside the outline transform.
            drawing.Children.OfType<GeometryDrawing>().Count().Should().BeGreaterThanOrEqualTo(8);
        });
        ran.Should().BeTrue();
    }
}
