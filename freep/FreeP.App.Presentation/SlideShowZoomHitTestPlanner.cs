using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowZoomHit(int SlideIndex, bool ReturnToParent, int? TransitionDurationMs, bool ShowBackground);

/// <summary>Resolves visible Zoom frames in slide paint order, using frame-local coordinates for Summary Zoom tiles.</summary>
public static class SlideShowZoomHitTestPlanner
{
    public static SlideShowZoomHit? HitTest(Presentation presentation, Slide slide, SlideShowPoint point,
        Func<uint, SlideShowPointerVisibility>? visibility = null)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(point);
        var hit = SlideShowPointerShapeHitTest.HitTest(slide, point, visibility);
        if (hit is null || hit.HasUncertainVisibility || hit.Shape.Kind != SlideShapeKind.Zoom ||
            !SlideShowPointerShapeHitTest.TryLocalPoint(hit.Shape, point, out var local)) return null;
        var bounds = SlideShowPointerShapeHitTest.Bounds(hit.Shape);
        return ZoomNavigationService.TryGetTargetSlideIndex(presentation, hit.Shape.PreservedObject,
            (local.X - bounds.X) / bounds.Width, (local.Y - bounds.Y) / bounds.Height,
            out var index, out var back, out var duration, out var background)
            ? new(index, back, duration, background) : null;
    }
}
