using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>Hit-tests trigger shapes in the same slide space and paint order as the compositor.</summary>
public static class SlideShowTriggerHitTestPlanner
{
    public static uint? HitTest(Slide slide, SlideShowPoint point)
    {
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(point);
        var triggers = slide.Animations.Where(a => !a.HasUnsupportedTextTarget && a.TriggerShapeId.HasValue)
            .Select(a => a.TriggerShapeId!.Value).ToHashSet();
        if (triggers.Count == 0) return null;
        return HitShapes(slide.Shapes, null, 0).Trigger;

        (bool Hit, uint? Trigger) HitShapes(IReadOnlyList<SlideShape> shapes, SlideShape? parent, int depth)
        {
            if (depth > 64) return (false, null);
            for (int i = shapes.Count - 1; i >= 0; i--)
            {
                var original = shapes[i];
                if (original.IsHidden) continue;
                var shape = parent is null ? original : SlideCompositor.TransformGroupChild(parent, original);
                bool trigger = triggers.Contains(shape.Id);
                if (shape.Kind == SlideShapeKind.Group)
                {
                    var child = HitShapes(shape.Children, shape, depth + 1);
                    if (child.Hit) return (true, child.Trigger ?? (trigger ? shape.Id : null));
                    if (trigger && Contains(shape)) return (true, shape.Id);
                }
                else if (Contains(shape))
                {
                    // A visible foreground shape occludes triggers behind it, even if it is not a trigger.
                    return (true, trigger ? shape.Id : null);
                }
            }
            return (false, null);
        }

        bool Contains(SlideShape shape)
        {
            var bounds = new LayoutRect(shape.OffsetXEmu / 9525.0, shape.OffsetYEmu / 9525.0,
                shape.ExtentCxEmu / 9525.0, shape.ExtentCyEmu / 9525.0);
            if (bounds.Width <= 0 || bounds.Height <= 0) return false;
            var transform = ShapeTransformPlanner.PlanShapeTransform(bounds, shape.RotationDeg, shape.FlipH, shape.FlipV);
            return SlideShowNativeHyperlinkLayoutPlanner.TryInversePoint(transform, point, out var local) &&
                local.X >= bounds.X && local.X <= bounds.X + bounds.Width &&
                local.Y >= bounds.Y && local.Y <= bounds.Y + bounds.Height;
        }
    }
}
