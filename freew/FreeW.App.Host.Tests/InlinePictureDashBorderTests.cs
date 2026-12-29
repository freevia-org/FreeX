using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Host.Tests;

public sealed class InlinePictureDashBorderTests
{
    private static InlineImage Picture(string? dash) => new(
        System.Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFgAI/ScLttAAAAABJRU5ErkJggg=="), 72, 48)
    {
        BorderColorHex = "FF0000", BorderWidthPt = 2, BorderDash = dash,
        RotationAngle = 15, FlipH = true, CropLeft = 0.1, AltText = "Picture"
    };

    private static IEnumerable<GeometryDrawing> GeometryDrawings(Drawing? drawing) => drawing switch
    {
        GeometryDrawing geometry => [geometry],
        System.Windows.Media.DrawingGroup group => group.Children.SelectMany(GeometryDrawings),
        _ => []
    };

    [StaTheory]
    [InlineData("dash")]
    [InlineData("dot")]
    [InlineData("lgDashDot")]
    public void RecognizedDashesPaintThePlannedStrokeWithoutChangingLayout(string dash)
    {
        var image = Picture(dash);
        var border = Assert.IsType<DocumentView.PictureDashBorder>(DocumentView.BuildImageRun(image).Child);
        Assert.Equal(96 + 2 * 2 * 96.0 / 72, border.Width, 5);
        Assert.Equal(64 + 2 * 2 * 96.0 / 72, border.Height, 5);
        var child = Assert.IsType<Image>(border.Child);
        Assert.Same(image, child.Tag);
        Assert.NotNull(child.Clip);
        Assert.NotNull(child.RenderTransform);
        border.Measure(new Size(border.Width, border.Height));
        border.Arrange(new Rect(0, 0, border.Width, border.Height));
        var bitmap = new RenderTargetBitmap(140, 90, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(border);
        var pen = Assert.Single(GeometryDrawings(VisualTreeHelper.GetDrawing(border)),
            drawing => drawing.Pen is not null).Pen;
        Assert.NotNull(pen);
        Assert.Equal(2 * 96.0 / 72, pen.Thickness, 5);
        Assert.Equal(DrawingLineDashPlanner.GetSegments(dash), pen.DashStyle.Dashes.ToArray());
        Assert.Equal(dash, image.BorderDash);
    }

    [StaTheory]
    [InlineData(null)]
    [InlineData("solid")]
    [InlineData("unknown")]
    public void SolidAndUnknownPresetsKeepTheOrdinaryBorder(string? dash)
    {
        var border = Assert.IsType<Border>(DocumentView.BuildImageRun(Picture(dash)).Child);
        Assert.Equal(2 * 96.0 / 72, border.BorderThickness.Left, 5);
    }
}
