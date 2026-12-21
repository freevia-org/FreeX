using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>Owns native layout artifacts used to measure authored character targets.</summary>
public sealed class SlideShowCharacterRangeMeasure(
    Func<SlideShape, uint, uint, IReadOnlyList<LayoutRect>?> measure, Action? release = null) : IDisposable
{
    private Action? _release = release;
    public IReadOnlyList<LayoutRect>? Measure(SlideShape shape, uint start, uint end) => measure(shape, start, end);
    public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
}

public static class SlideShowCharacterRangeGeometry
{
    // Partition the slide into horizontal bands so overlapping native bidi rectangles
    // are subtracted as a union, not as alternating holes.
    public static IReadOnlyList<LayoutRect> Complement(IReadOnlyList<LayoutRect> rects, double width, double height)
    {
        var result = new List<LayoutRect>();
        var ys = rects.SelectMany(r => new[] { Math.Clamp(r.Y, 0, height), Math.Clamp(r.Y + r.Height, 0, height) })
            .Append(0).Append(height).Distinct().Order().ToArray();
        for (int i = 1; i < ys.Length; i++)
        {
            double top = ys[i - 1], bottom = ys[i], x = 0;
            foreach (var r in rects.Where(r => r.Y < bottom && r.Y + r.Height > top).OrderBy(r => r.X))
            {
                double left = Math.Clamp(r.X, 0, width), right = Math.Clamp(r.X + r.Width, 0, width);
                if (left > x) result.Add(new(x, top, left - x, bottom - top));
                x = Math.Max(x, right);
            }
            if (x < width) result.Add(new(x, top, width - x, bottom - top));
        }
        return result;
    }

    // Offsets are inclusive UTF-16 offsets in the same newline-separated text as PlainText.
    public static bool IsValid(SlideShape shape, uint start, uint end)
    {
        var text = shape.PlainText;
        if (start > end || end >= text.Length) return false;
        int first = (int)start, last = (int)end;
        return !(char.IsLowSurrogate(text[first]) && first > 0 && char.IsHighSurrogate(text[first - 1]))
            && !(char.IsHighSurrogate(text[last]) && last + 1 < text.Length && char.IsLowSurrogate(text[last + 1]));
    }

    public static bool CanMeasure(DrawOp.Shape op, SlideShape shape) =>
        op.Text is { } text && text.ColumnCount == 1 && text.VerticalType == TextVerticalType.Horizontal
        && text.WarpPreset is null && op.RotationDeg == 0 && !op.FlipH && !op.FlipV
        && ShapeTransformPlanner.PlanShapeTextRenderTransform(op).IsIdentity
        && !text.Paragraphs.Any(p => p.Runs.Count == 0 || p.BulletKind != BulletKind.None
            || p.TabStops.Count != 0 || p.Runs.Any(r => r.IsMathRun || r.BaselineOffset is not null || r.Text.Contains('\t')))
        && string.Join("\n", text.Paragraphs.Select(p => string.Concat(p.Runs.Select(r => r.Text)))) == shape.PlainText;

    public static SlideShowCharacterRangeMeasure Create<T>(
        Presentation presentation, Slide slide,
        Func<TextParagraphMeasurementRequest, bool, LayoutRect, TextNativeMeasurement<T>> measure,
        Func<T, int, int, IReadOnlyList<LayoutRect>> range, Action<T>? release = null)
    {
        var artifacts = new Dictionary<(TextParagraphMeasurementRequest, bool, LayoutRect), TextNativeMeasurement<T>>();
        TextNativeMeasurement<T> Measure(TextParagraphMeasurementRequest request, bool circle, LayoutRect bounds)
        {
            var key = (request, circle, bounds);
            if (!artifacts.TryGetValue(key, out var result))
                artifacts.Add(key, result = measure(request, circle, bounds));
            return result;
        }
        try
        {
            var ops = SlideCompositor.Compose(presentation, slide, includeBackground: false, includeTemplateShapes: false)
                .OfType<DrawOp.Shape>().Where(op => op.ShapeId != 0)
                .GroupBy(op => op.ShapeId).Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.Single());
            var plans = new Dictionary<SlideShape, TextMeasuredBlockLayoutPlan<T>?>();
            return new((shape, start, end) =>
            {
                try
                {
                    if (!slide.Shapes.Contains(shape) || !IsValid(shape, start, end)) return null;
                    if (!plans.TryGetValue(shape, out var plan))
                    {
                        plans.Add(shape, null);
                        if (!ops.TryGetValue(shape.Id, out var op) || !CanMeasure(op, shape))
                            return null;
                        plan = TextLayoutPlanner.PlanMeasuredBodyText(op.Text!, op.BoundsDip,
                            request => Measure(request, op.UseImportedIncreasingCircleTextRaster, op.BoundsDip));
                        plans[shape] = plan;
                    }
                    return plan is null ? null : Resolve(plan, start, end, range);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
                {
                    return null;
                }
            }, () =>
            {
                if (release is not null)
                    foreach (var artifact in artifacts.Values) release(artifact.Artifact);
                artifacts.Clear();
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            return new((_, _, _) => null);
        }
    }

    public static IReadOnlyList<LayoutRect>? Resolve<T>(TextMeasuredBlockLayoutPlan<T> plan, uint start, uint end,
        Func<T, int, int, IReadOnlyList<LayoutRect>> range)
    {
        if (end < start) return null;
        var result = new List<LayoutRect>();
        long offset = 0;
        for (int i = 0; i < plan.RenderText.Paragraphs.Count; i++)
        {
            int count = plan.RenderText.Paragraphs[i].Runs.Sum(r => r.Text.Length);
            long first = Math.Max(offset, start), last = Math.Min(offset + count - 1, end);
            if (first <= last)
            {
                var placement = plan.Layout.Paragraphs.FirstOrDefault(p => p.ParagraphIndex == i);
                if (!plan.Artifacts.TryGetValue(i, out var artifact)) return null;
                foreach (var r in range(artifact, (int)(first - offset), (int)(last - first + 1)))
                {
                    if (!double.IsFinite(r.X + r.Y + r.Width + r.Height) || r.Width <= 0 || r.Height <= 0) continue;
                    result.Add(new LayoutRect(placement.X + r.X, placement.Y + r.Y, r.Width, r.Height));
                }
            }
            offset += count + 1;
        }
        return end < offset && result.Count > 0 ? result : null;
    }
}
