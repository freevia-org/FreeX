using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FreeW.App.Host.Editing;

public sealed partial class DocumentView
{
    // Keep Border's measure/arrange behavior: the stroke occupies the same inset as
    // a solid picture border, while the image remains the tagged, hit-testable child.
    internal sealed class PictureDashBorder(DoubleCollection dashes) : Border
    {
        protected override void OnRender(DrawingContext drawingContext)
        {
            var width = BorderThickness.Left;
            if (BorderBrush is null || width <= 0 || RenderSize.Width <= width || RenderSize.Height <= width)
                return;

            var pen = new Pen(BorderBrush, width) { DashStyle = new DashStyle(dashes, 0) };
            var half = width / 2;
            drawingContext.DrawRectangle(null, pen,
                new Rect(half, half, RenderSize.Width - width, RenderSize.Height - width));
        }
    }
}
