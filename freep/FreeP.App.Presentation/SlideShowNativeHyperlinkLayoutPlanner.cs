using Free.Shared.Drawing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record SlideShowShapeTextHitPlan(
    ShapeAffineTransform Transform,
    IReadOnlyList<SlideShowMeasuredHyperlinkPlanner.LinkBounds> Bounds);

/// <summary>Uses the same measured block and column placements as the renderers.</summary>
public static partial class SlideShowNativeHyperlinkLayoutPlanner
{
    public static IReadOnlyList<SlideShowMeasuredHyperlinkPlanner.LinkBounds> PlanStacked(
        TextBody source, ResolvedTextLayout text, LayoutRect bounds,
        Func<ResolvedRun, string, TextGlyphMeasure> measureGlyph,
        Func<ResolvedRun, string, double, bool, TextParagraphRenderRoute, double, TextBaselineFragmentMeasure>?
            measureSpecial = null)
    {
        var initial = TextLayoutPlanner.PlanStackedVerticalText(text, bounds, measureGlyph);
        var autoFit = TextLayoutPlanner.PlanNormalAutoFitOverflow(text, initial.Area.Height, initial.Paragraphs);
        var renderText = TextLayoutPlanner.ApplyAutoFitPlan(text, autoFit);
        var plan = TextLayoutPlanner.PlanStackedVerticalText(renderText, bounds, measureGlyph, autoFit);
        var result = new List<SlideShowMeasuredHyperlinkPlanner.LinkBounds>();
        foreach (var glyph in plan.Glyphs)
        {
            if ((uint)glyph.ParagraphIndex >= (uint)source.Paragraphs.Count ||
                (uint)glyph.RunIndex >= (uint)source.Paragraphs[glyph.ParagraphIndex].Runs.Count)
                continue;
            var link = source.Paragraphs[glyph.ParagraphIndex].Runs[glyph.RunIndex].Hyperlink;
            var paragraph = renderText.Paragraphs[glyph.ParagraphIndex];
            var route = TextLayoutPlanner.PlanParagraphRenderRoute(paragraph, renderText);
            if (route == TextParagraphRenderRoute.Effects && measureSpecial is not null && link is not null)
            {
                var run = paragraph.Runs[glyph.RunIndex].WithText(glyph.Text);
                var metrics = measureSpecial(run, glyph.Text, 1, false, route, 0);
                result.Add(EffectBounds(link, run, glyph.X, glyph.Y, metrics, renderText, bounds));
                continue;
            }
            if (route is TextParagraphRenderRoute.Math or TextParagraphRenderRoute.Effects)
                continue;
            if (link is not null && glyph.WidthDip > 0 && glyph.HeightDip > 0 &&
                !string.IsNullOrWhiteSpace(glyph.Text))
                result.Add(new(link, glyph.X, glyph.Y, glyph.WidthDip, glyph.HeightDip));
        }
        return result;
    }

    public static IReadOnlyList<SlideShowMeasuredHyperlinkPlanner.LinkBounds> Plan<T>(
        TextBody source, ResolvedTextLayout text, LayoutRect bounds,
        Func<TextParagraphMeasurementRequest, TextNativeMeasurement<T>> measureParagraph,
        Func<TextColumnMeasurementRequest, TextNativeMeasurement<T>> measureColumn,
        Func<ResolvedParagraph, double> columnScale,
        Func<T, ResolvedParagraph, int, int, double, bool, IReadOnlyList<LayoutRect>> rangeBounds,
        Func<ResolvedParagraph, T, double, double, LayoutRect, bool, LayoutRect> placeRange,
        Func<ResolvedRun, string, double, bool, TextParagraphRenderRoute, double, TextBaselineFragmentMeasure>?
            measureSpecial = null,
        Func<ResolvedRun, bool, double, IReadOnlyList<LayoutRect>>? effectRanges = null)
    {
        var result = new List<SlideShowMeasuredHyperlinkPlanner.LinkBounds>();

        void Add(int paragraphIndex, ResolvedParagraph paragraph, T artifact,
            double x, double y, double horizontalScale, double maxWidth, bool columns)
        {
            if ((uint)paragraphIndex >= (uint)source.Paragraphs.Count)
                return;
            var runs = source.Paragraphs[paragraphIndex].Runs;
            int offset = 0;
            for (int i = 0; i < paragraph.Runs.Count; i++)
            {
                var run = paragraph.Runs[i];
                int length = run.Text.Length;
                var link = i < runs.Count ? runs[i].Hyperlink : null;
                if (link is not null && length > 0)
                {
                    foreach (var rect in rangeBounds(artifact, paragraph, offset, length, maxWidth, columns))
                    {
                        var scaled = new LayoutRect(x + rect.X * horizontalScale, y + rect.Y,
                            rect.Width * horizontalScale, rect.Height);
                        var placed = placeRange(paragraph, artifact, x, y, scaled, columns);
                        if (placed.Width > 0 && placed.Height > 0)
                            result.Add(new(link, placed.X, placed.Y, placed.Width, placed.Height));
                    }
                }
                offset += length;
            }
        }

        if (text.ColumnCount > 1)
        {
            var flow = TextLayoutPlanner.PlanMeasuredContinuousColumnFlow(
                text, bounds, measureColumn, columnScale);
            if (flow.IsApplicable)
            {
                foreach (var line in flow.Lines)
                    Add(line.Placement.ParagraphIndex, line.Paragraph, line.Artifact,
                        line.Placement.X, line.Placement.Y, line.HorizontalScale,
                        line.HorizontalScale < 1 ? 0 : line.Placement.MaxWidthDip, true);
                return result;
            }
        }

        var plan = text.ColumnCount > 1
            ? TextLayoutPlanner.PlanMeasuredColumns(text, bounds, measureParagraph)
            : TextLayoutPlanner.PlanMeasuredBodyText(text, bounds, measureParagraph);
        foreach (var placement in plan.Layout.Paragraphs)
        {
            int index = placement.ParagraphIndex;
            if (placement.RenderRoute != TextParagraphRenderRoute.Plain)
            {
                if (measureSpecial is not null && placement.RenderRoute is
                    TextParagraphRenderRoute.Tabs or TextParagraphRenderRoute.Baseline or TextParagraphRenderRoute.Effects)
                    result.AddRange(PlanSpecial(source, index, plan.RenderText.Paragraphs[index],
                        placement.RenderRoute, placement.X, placement.Y, placement.MaxWidthDip,
                        plan.RenderText, bounds, measureSpecial, effectRanges));
                continue;
            }
            if (plan.Artifacts.TryGetValue(index, out var artifact))
                Add(index, plan.RenderText.Paragraphs[index], artifact,
                    placement.X, placement.Y, 1, placement.MaxWidthDip, text.ColumnCount > 1);
        }
        return result;
    }

    public static bool TryInversePoint(ShapeAffineTransform transform, SlideShowPoint point,
        out SlideShowPoint local)
    {
        double determinant = transform.M11 * transform.M22 - transform.M12 * transform.M21;
        if (!double.IsFinite(determinant) || Math.Abs(determinant) < 1e-12)
        {
            local = point;
            return false;
        }
        double x = point.X - transform.OffsetX;
        double y = point.Y - transform.OffsetY;
        local = new SlideShowPoint((x * transform.M22 - y * transform.M21) / determinant,
            (y * transform.M11 - x * transform.M12) / determinant);
        return double.IsFinite(local.X) && double.IsFinite(local.Y);
    }
}
