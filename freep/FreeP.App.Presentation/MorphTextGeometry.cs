using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>Owns native paragraph artifacts for one Morph preparation pass.</summary>
public sealed class MorphTextMeasure(Func<SlideShape, int, int, LayoutRect?> measure, Action? release = null) : IDisposable
{
    private Action? _release = release;
    public LayoutRect? Measure(SlideShape shape, int start, int length) => measure(shape, start, length);
    public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
}

/// <summary>Maps plain-text offsets to native paragraph ranges in slide coordinates.</summary>
public static class MorphTextGeometry
{
    /// <summary>Retain inheritance context while isolating the shape painted into a Morph raster.</summary>
    public static Slide CreateRasterSlide(Slide source, SlideShape shape)
    {
        var slide = new Slide
        {
            Id = source.Id,
            LayoutId = source.LayoutId,
            ColorMapOverride = source.ColorMapOverride is null ? null : new(source.ColorMapOverride, StringComparer.OrdinalIgnoreCase),
            HfVisibility = source.HfVisibility
        };
        slide.Shapes.Add(shape);
        return slide;
    }

    public static MorphTextMeasure Create<T>(
        Presentation presentation, Slide slide,
        Func<TextParagraphMeasurementRequest, bool, LayoutRect, TextNativeMeasurement<T>> measure,
        Func<T, int, int, LayoutRect?> range,
        Action<T>? release = null)
    {
        var artifacts = new Dictionary<(TextParagraphMeasurementRequest Request, bool IncreasingCircle, LayoutRect Bounds), TextNativeMeasurement<T>>();
        TextNativeMeasurement<T> Measure(TextParagraphMeasurementRequest request, bool increasingCircle, LayoutRect bounds)
        {
            var key = (request, increasingCircle, bounds);
            if (!artifacts.TryGetValue(key, out var result))
            {
                result = measure(request, increasingCircle, bounds);
                artifacts.Add(key, result);
            }
            return result;
        }

        try
        {
            var ops = SlideCompositor.Compose(presentation, slide, includeBackground: false)
                .OfType<DrawOp.Shape>().Where(op => op.ShapeId != 0)
                .GroupBy(op => op.ShapeId).Where(group => group.Count() == 1)
                .ToDictionary(group => group.Key, group => group.Single());
            var plans = new Dictionary<SlideShape, TextMeasuredBlockLayoutPlan<T>?>();
            return new MorphTextMeasure((shape, start, length) =>
            {
                try
                {
                    if (plans.TryGetValue(shape, out var cached))
                        return cached is null ? null : Resolve(cached, start, length, range);
                    plans.Add(shape, null);
                    if (shape.RotationDeg != 0 || !ops.TryGetValue(shape.Id, out var op) || op.Text is not { } text
                        || text.ColumnCount != 1 || text.VerticalType != TextVerticalType.Horizontal
                        || text.WarpPreset is not null || op.RotationDeg != 0 || op.FlipH || op.FlipV
                        || text.Paragraphs.Any(p => p.Runs.Count == 0 || p.RightToLeft
                            || p.BulletKind != BulletKind.None || p.TabStops.Count != 0
                            || p.Runs.Any(r => r.IsMathRun || r.BaselineOffset is not null || r.Text.Contains('\t'))))
                        return null;
                    if (string.Join("\n", text.Paragraphs.Select(p => string.Concat(p.Runs.Select(r => r.Text)))) != shape.PlainText)
                        return null;
                    var plan = TextLayoutPlanner.PlanMeasuredBodyText(text, op.BoundsDip,
                        request => Measure(request, op.UseImportedIncreasingCircleTextRaster, op.BoundsDip));
                    plans[shape] = plan;
                    return Resolve(plan, start, length, range);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
                {
                    return null;
                }
            }, () =>
            {
                if (release is not null)
                    foreach (var artifact in artifacts.Values)
                        release(artifact.Artifact);
                artifacts.Clear();
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            return new MorphTextMeasure((_, _, _) => null);
        }
    }

    public static LayoutRect? Resolve<T>(TextMeasuredBlockLayoutPlan<T> plan, int start, int length,
        Func<T, int, int, LayoutRect?> range)
    {
        if (start < 0 || length <= 0)
            return null;
        int offset = 0;
        for (int i = 0; i < plan.RenderText.Paragraphs.Count; i++)
        {
            int count = plan.RenderText.Paragraphs[i].Runs.Sum(run => run.Text.Length);
            if (start >= offset && start < offset + count && length <= offset + count - start)
            {
                var placement = plan.Layout.Paragraphs.FirstOrDefault(p => p.ParagraphIndex == i);
                if (!plan.Artifacts.TryGetValue(i, out var artifact))
                    return null;
                var rect = range(artifact, start - offset, length);
                if (rect is not { } r || !double.IsFinite(r.X + r.Y + r.Width + r.Height)
                    || r.Width <= 0 || r.Height <= 0)
                    return null;
                return new LayoutRect(placement.X + r.X, placement.Y + r.Y, r.Width, r.Height);
            }
            offset += count + 1;
        }
        return null;
    }
}
