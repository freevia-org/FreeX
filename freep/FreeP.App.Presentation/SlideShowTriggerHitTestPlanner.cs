using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>Resolves the foremost visible trigger, including actions on ancestor groups.</summary>
public static class SlideShowTriggerHitTestPlanner
{
    public static uint? HitTest(Slide slide, SlideShowPoint point, Func<uint, SlideShowPointerVisibility>? visibility = null)
    {
        var hit = SlideShowPointerShapeHitTest.HitTest(slide, point, visibility);
        if (hit is null || hit.HasUncertainVisibility) return null;
        var triggers = slide.Animations.Where(a => !a.HasUnsupportedTextTarget && a.TriggerShapeId.HasValue)
            .Select(a => a.TriggerShapeId!.Value).ToHashSet();
        return hit.Path.Reverse().FirstOrDefault(shape => triggers.Contains(shape.Id))?.Id;
    }
}
