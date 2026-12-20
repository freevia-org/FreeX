using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed partial class SlideShowSessionController
{
    private readonly Dictionary<Slide, IReadOnlyDictionary<uint, DrawOp.Shape>> _hyperlinkLayouts = new();
    private readonly Dictionary<(Slide Slide, uint ShapeId), SlideShowShapeTextHitPlan> _hyperlinkBounds = new();

    internal Func<SlideShape, SlideShowPoint, Hyperlink?>? CreateTextHitTest(Slide? slide,
        Func<TextBody, DrawOp.Shape, SlideShowShapeTextHitPlan>? nativePlan = null)
    {
        var planText = nativePlan ?? SlideShowHyperlinkMetrics.Plan;
        if (slide is null || planText is null)
            return null;

        Hyperlink? Hit(SlideShape shape, SlideShowPoint point, int depth)
        {
            if (depth > 64)
                return null;
            var raw = new LayoutRect(shape.OffsetXEmu / 9525.0, shape.OffsetYEmu / 9525.0,
                shape.ExtentCxEmu / 9525.0, shape.ExtentCyEmu / 9525.0);
            Hyperlink? shapeLink = null;
            if (shape.Hyperlink is { } candidate &&
                SlideShowNativeHyperlinkLayoutPlanner.TryInversePoint(
                    ShapeTransformPlanner.PlanShapeTransform(raw, shape.RotationDeg, shape.FlipH, shape.FlipV),
                    point, out var shapePoint) &&
                shapePoint.X >= raw.X && shapePoint.X < raw.X + raw.Width &&
                shapePoint.Y >= raw.Y && shapePoint.Y < raw.Y + raw.Height)
                shapeLink = candidate;

            foreach (var child in shape.Children.AsEnumerable().Reverse())
            {
                var hit = Hit(SlideCompositor.TransformGroupChild(shape, child), point, depth + 1);
                if (hit is not null)
                    return hit;
            }

            if (shape.TextBody is not { } body ||
                !body.Paragraphs.Any(p => p.Runs.Any(r => r.Hyperlink is not null)))
                return shapeLink;
            if (!_hyperlinkLayouts.TryGetValue(slide, out var layouts))
            {
                layouts = SlideCompositor.Compose(_presentation, slide, _presentation.Slides.IndexOf(slide))
                    .OfType<DrawOp.Shape>().Where(s => s.ShapeId != 0 && s.Text is not null)
                    .GroupBy(s => s.ShapeId).ToDictionary(g => g.Key, g => g.Last());
                _hyperlinkLayouts.Add(slide, layouts);
            }
            if (!layouts.TryGetValue(shape.Id, out var op))
                return shapeLink;
            if (!_hyperlinkBounds.TryGetValue((slide, shape.Id), out var plan))
            {
                plan = planText(body, op);
                _hyperlinkBounds.Add((slide, shape.Id), plan);
            }
            if (!SlideShowNativeHyperlinkLayoutPlanner.TryInversePoint(plan.Transform, point, out var local))
                return shapeLink;
            return plan.Bounds.FirstOrDefault(b => b.Contains(local)).Link ?? shapeLink;
        }

        return (shape, point) => Hit(shape, point, 0);
    }
}

/// <summary>Native slideshow hosts install their renderer's range planner on initialization.</summary>
public static class SlideShowHyperlinkMetrics
{
    public static Func<TextBody, DrawOp.Shape, SlideShowShapeTextHitPlan>? Plan { get; set; }
}
