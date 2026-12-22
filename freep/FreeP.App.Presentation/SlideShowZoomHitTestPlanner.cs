using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowZoomHit(int SlideIndex, bool ReturnToParent, int? TransitionDurationMs, bool ShowBackground);

/// <summary>Resolves visible Zoom frames in slide paint order, using frame-local coordinates for Summary Zoom tiles.</summary>
public static class SlideShowZoomHitTestPlanner
{
    public static SlideShowZoomHit? HitTest(Presentation presentation, Slide slide, SlideShowPoint point)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(point);
        return Visit(slide.Shapes, null, 0).Zoom;

        (bool Hit, SlideShowZoomHit? Zoom) Visit(IReadOnlyList<SlideShape> shapes, SlideShape? parent, int depth)
        {
            if (depth > 64) return (false, null);
            for (int i = shapes.Count - 1; i >= 0; i--)
            {
                var original = shapes[i];
                if (original.IsHidden) continue;
                var shape = parent is null ? original : SlideCompositor.TransformGroupChild(parent, original);
                if (shape.Kind == SlideShapeKind.Group)
                {
                    var child = Visit(shape.Children, shape, depth + 1);
                    if (child.Hit) return child;
                    continue;
                }

                var bounds = new LayoutRect(shape.OffsetXEmu / 9525.0, shape.OffsetYEmu / 9525.0,
                    shape.ExtentCxEmu / 9525.0, shape.ExtentCyEmu / 9525.0);
                if (bounds.Width <= 0 || bounds.Height <= 0) continue;
                var transform = ShapeTransformPlanner.PlanShapeTransform(bounds, shape.RotationDeg, shape.FlipH, shape.FlipV);
                if (!SlideShowNativeHyperlinkLayoutPlanner.TryInversePoint(transform, point, out var local) ||
                    local.X < bounds.X || local.X > bounds.X + bounds.Width ||
                    local.Y < bounds.Y || local.Y > bounds.Y + bounds.Height) continue;

                if (shape.Kind == SlideShapeKind.Zoom && ZoomNavigationService.TryGetTargetSlideIndex(
                        presentation, shape.PreservedObject, (local.X - bounds.X) / bounds.Width,
                        (local.Y - bounds.Y) / bounds.Height, out var index, out var back, out var duration, out var background))
                    return (true, new(index, back, duration, background));

                // Foreground shapes prevent navigation through to a Zoom behind them.
                return (true, null);
            }
            return (false, null);
        }
    }
}
