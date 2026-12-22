using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowPointerShapeHit(IReadOnlyList<SlideShape> Path, bool HasUncertainVisibility)
{
    public SlideShape Shape => Path[^1];
}

/// <summary>Finds the foremost visible authored shape in compositor space. The path retains group actions.</summary>
public static class SlideShowPointerShapeHitTest
{
    public static SlideShowPointerShapeHit? HitTest(Slide slide, SlideShowPoint point,
        Func<uint, SlideShowPointerVisibility>? visibility = null)
    {
        ArgumentNullException.ThrowIfNull(slide);
        ArgumentNullException.ThrowIfNull(point);
        var path = new List<SlideShape>();
        var initial = new SlideShowPointerVisibilityTimeline();
        Func<uint, SlideShowPointerVisibility> resolve = visibility ?? (id => initial.Resolve(slide, id, DateTimeOffset.MinValue));
        var triggerIds = slide.Animations.Where(a => !a.HasUnsupportedTextTarget && a.TriggerShapeId.HasValue)
            .Select(a => a.TriggerShapeId!.Value).ToHashSet();
        return Visit(slide.Shapes, null, 0) ? new(path.ToArray(),
            path.Any(s => resolve(s.Id) == SlideShowPointerVisibility.Unknown)) : null;

        bool Visit(IReadOnlyList<SlideShape> shapes, SlideShape? parent, int depth)
        {
            if (depth > 64) return false;
            for (int i = shapes.Count - 1; i >= 0; i--)
            {
                var original = shapes[i];
                if (original.IsHidden || resolve(original.Id) == SlideShowPointerVisibility.Hidden) continue;
                var shape = parent is null ? original : SlideCompositor.TransformGroupChild(parent, original);
                path.Add(shape);
                if (shape.Kind == SlideShapeKind.Group)
                {
                    if (Visit(shape.Children, shape, depth + 1)) return true;
                    if ((shape.Hyperlink is not null || triggerIds.Contains(shape.Id)) && Contains(shape)) return true;
                }
                else if (Contains(shape)) return true;
                path.RemoveAt(path.Count - 1);
            }
            return false;
        }

        bool Contains(SlideShape shape)
        {
            var bounds = Bounds(shape);
            if (bounds.Width <= 0 || bounds.Height <= 0) return false;
            var transform = ShapeTransformPlanner.PlanShapeTransform(bounds, shape.RotationDeg, shape.FlipH, shape.FlipV);
            return SlideShowNativeHyperlinkLayoutPlanner.TryInversePoint(transform, point, out var local) &&
                local.X >= bounds.X && local.X <= bounds.X + bounds.Width &&
                local.Y >= bounds.Y && local.Y <= bounds.Y + bounds.Height;
        }
    }

    public static LayoutRect Bounds(SlideShape shape) => new(shape.OffsetXEmu / 9525.0, shape.OffsetYEmu / 9525.0,
        shape.ExtentCxEmu / 9525.0, shape.ExtentCyEmu / 9525.0);

    public static bool TryLocalPoint(SlideShape shape, SlideShowPoint point, out SlideShowPoint local)
    {
        var bounds = Bounds(shape);
        return SlideShowNativeHyperlinkLayoutPlanner.TryInversePoint(
            ShapeTransformPlanner.PlanShapeTransform(bounds, shape.RotationDeg, shape.FlipH, shape.FlipV), point, out local);
    }
}
