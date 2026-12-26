using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Host;

public sealed partial class SlideShowWindow
{
    private MorphTextMeasure CreateMorphMeasure(Slide? source, Slide target)
    {
        var from = source is null ? null : Rendering.Wpf.SlideCanvas.CreateMorphTextMeasure(_presentation, source);
        var to = Rendering.Wpf.SlideCanvas.CreateMorphTextMeasure(_presentation, target);
        return new MorphTextMeasure((shape, start, length) => source is not null && source.Shapes.Contains(shape)
            ? from!.Measure(shape, start, length) : to.Measure(shape, start, length), () =>
            {
                from?.Dispose();
                to.Dispose();
            });
    }

    private static void ClipMorphToken(Image image, SlideShowMorphOverlayRendererPlan overlay)
    {
        if (overlay.Kind == SlideShowMorphOverlayKind.TextToken)
            image.Clip = new RectangleGeometry(new Rect(overlay.TargetBounds.X, overlay.TargetBounds.Y,
                overlay.TargetBounds.Width, overlay.TargetBounds.Height));
    }
}
