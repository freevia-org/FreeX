using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public static partial class SlideShowNativeHyperlinkLayoutPlanner
{
    private sealed record Fragment(int RunIndex, string Text, TextBaselineFragmentMeasure Measure);

    private static SlideShowMeasuredHyperlinkPlanner.LinkBounds EffectBounds(
        Hyperlink link, ResolvedRun run, double x, double y, TextBaselineFragmentMeasure metrics,
        ResolvedTextLayout text, LayoutRect shapeBounds)
    {
        var rect = new LayoutRect(x, y, metrics.WidthDip, metrics.HeightDip);
        double progress = shapeBounds.Width > 0 ? (rect.X - shapeBounds.X) / shapeBounds.Width : 0;
        var effect = TextRunEffectRenderPlanner.Plan(run, rect, progress, shapeBounds, text);
        var glyph = effect.GlyphBoundsDip;
        ShapeAffineTransform? transform = null;
        if (effect.WarpTransform is { HasAffineTransform: true } warp)
        {
            double cy = glyph.Y + glyph.Height / 2;
            var scale = new ShapeAffineTransform(1, 0, 0, warp.ScaleY, 0, cy * (1 - warp.ScaleY));
            transform = scale.Append(ShapeTransformPlanner.PlanShapeTransform(glyph, warp.RotationDeg, false, false));
        }
        return new(link, glyph.X, glyph.Y, glyph.Width, glyph.Height, transform);
    }

    private static IReadOnlyList<SlideShowMeasuredHyperlinkPlanner.LinkBounds> PlanSpecial(
        TextBody source, int paragraphIndex, ResolvedParagraph paragraph, TextParagraphRenderRoute route,
        double x, double y, double width, ResolvedTextLayout text, LayoutRect shapeBounds,
        Func<ResolvedRun, string, double, bool, TextParagraphRenderRoute, double, TextBaselineFragmentMeasure> measure,
        Func<ResolvedRun, bool, double, IReadOnlyList<LayoutRect>>? effectRanges)
    {
        var result = new List<SlideShowMeasuredHyperlinkPlanner.LinkBounds>();
        if ((uint)paragraphIndex >= (uint)source.Paragraphs.Count)
            return result;
        var runs = source.Paragraphs[paragraphIndex].Runs;

        void Add(int index, string fragment, double left, double top, TextBaselineFragmentMeasure metrics,
            ShapeAffineTransform? transform = null)
        {
            if ((uint)index >= (uint)runs.Count || string.IsNullOrWhiteSpace(fragment) ||
                metrics.WidthDip <= 0 || metrics.HeightDip <= 0 || runs[index].Hyperlink is not { } link)
                return;
            result.Add(new(link, left, top, metrics.WidthDip, metrics.HeightDip, transform));
        }

        if (route == TextParagraphRenderRoute.Tabs)
        {
            bool rtl = paragraph.RightToLeft;
            var tabs = TextLayoutPlanner.PlanTabStops(paragraph, x,
                (run, value) => measure(run, value, 1, rtl, route, 0).WidthDip);
            foreach (var segment in tabs.Segments)
            {
                var metrics = measure(paragraph.Runs[segment.RunIndex], segment.Text, 1, rtl, route, 0);
                Add(segment.RunIndex, segment.Text, segment.X, y, metrics);
            }
        }
        else if (route == TextParagraphRenderRoute.Baseline)
        {
            TextNativeRenderSequence.RenderBaseline<Fragment>(paragraph, x, y, width,
                (run, value, scale, rtl) =>
                {
                    int index = 0;
                    while (index < paragraph.Runs.Count && !ReferenceEquals(paragraph.Runs[index], run))
                        index++;
                    var metrics = measure(run, value, scale, rtl, route, 0);
                    return new(new Fragment(index, value, metrics), metrics.WidthDip, metrics.AscentDip, metrics.HeightDip);
                },
                (fragment, left, top) =>
                {
                    // The native sequence supplies the exact offset and wrapped position.
                    if ((uint)fragment.RunIndex < (uint)paragraph.Runs.Count)
                        Add(fragment.RunIndex, fragment.Text, left, top, fragment.Measure);
                });
        }
        else if (route == TextParagraphRenderRoute.Effects)
        {
            var placements = TextLayoutPlanner.PlanRunPlacements(paragraph, x, 0,
                (run, rtl) => measure(run, run.Text, 1, rtl, route, 0).WidthDip);
            foreach (var placement in placements)
            {
                var run = paragraph.Runs[placement.RunIndex];
                var metrics = measure(run, run.Text, 1, placement.RightToLeft, route, text.Wrap ? width : 0);
                if ((uint)placement.RunIndex < (uint)runs.Count && runs[placement.RunIndex].Hyperlink is { } link
                    && !string.IsNullOrWhiteSpace(run.Text) && metrics.WidthDip > 0 && metrics.HeightDip > 0)
                {
                    var effect = EffectBounds(link, run, placement.X, y, metrics, text, shapeBounds);
                    if (effectRanges is not null)
                    {
                        foreach (var rect in effectRanges(run, placement.RightToLeft, text.Wrap ? width : 0))
                            if (rect.Width > 0 && rect.Height > 0)
                                result.Add(new(link, effect.X + rect.X, effect.Y + rect.Y,
                                    rect.Width, rect.Height, effect.Transform));
                    }
                    else
                    {
                        // Without native line ranges, never use a multiline enclosing box.
                        var unwrapped = measure(run, run.Text, 1, placement.RightToLeft, route, 0);
                        if (!run.Text.Contains('\r') && !run.Text.Contains('\n') &&
                            metrics.HeightDip <= unwrapped.HeightDip + 0.5)
                            result.Add(effect);
                    }
                }
            }
        }
        return result;
    }
}
