using System.Windows.Media;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Rendering.Wpf;

public sealed partial class SlideCanvas
{
    public static SlideShowShapeTextHitPlan PlanHyperlinkBounds(TextBody source, DrawOp.Shape shape)
    {
        var transform = ResolveShapeAutoFitPlan(shape);
        var text = shape.Text!;
        if (TextLayoutPlanner.GetVerticalRenderMode(text.VerticalType) == TextVerticalRenderMode.StackedUpright)
            return new(transform.TextRenderTransform, SlideShowNativeHyperlinkLayoutPlanner.PlanStacked(
                source, text, transform.Bounds, MeasureStackedGlyphWpf, MeasureHyperlinkSpecial));
        var orientation = TextLayoutPlanner.PlanTextOrientation(text, transform.Bounds);
        var bounds = orientation.TextBounds;
        var links = SlideShowNativeHyperlinkLayoutPlanner.Plan<FormattedText>(
            source, text, bounds,
            request => MeasureHyperlinkParagraph(BuildFormattedText(request.Paragraph,
                request.MaxWidthDip, request.Text.Wrap, request.UseIdealMetrics)),
            request => MeasureHyperlinkParagraph(BuildFormattedText(request.Paragraph,
                request.MaxWidthDip, request.Wrap, useIdealMetrics: false)),
            paragraph => string.Equals(paragraph.Runs[0].FontFamily, "Aptos", StringComparison.OrdinalIgnoreCase)
                ? 0.93 : 1.0,
            (formatted, paragraph, start, length, width, columns) =>
            {
                if (paragraph.IndentDip > 0 && formatted.MaxTextWidth > 0 && width > 0)
                    formatted.MaxTextWidth = width;
                if (!columns && UsesImportedAptosBodyFont(text))
                    formatted.SetFontWeight(System.Windows.FontWeights.Light, 0, formatted.Text.Length);
                var geometry = formatted.BuildHighlightGeometry(new System.Windows.Point(0, 0), start, length);
                if (geometry is null)
                    return Array.Empty<LayoutRect>();
                return geometry.GetFlattenedPathGeometry().Figures.Select(figure =>
                {
                    var rect = new PathGeometry(new[] { figure }).Bounds;
                    return new LayoutRect(rect.X, rect.Y, rect.Width, rect.Height);
                }).ToArray();
            },
            (paragraph, formatted, x, y, rect, columns) =>
            {
                if (columns || !UsesImportedAptosFont(text))
                    return rect;
                bool body = UsesImportedAptosBodyFont(text);
                bool circle = shape.UseImportedIncreasingCircleTextRaster;
                double sx = circle ? ImportedIncreasingCircleWpfRasterScaleX
                    : body ? ImportedAptosBodyWpfLightRasterScale : ImportedAptosWpfRasterScale;
                bool display = UsesImportedAptosDisplayFont(paragraph);
                double sy = circle ? ImportedIncreasingCircleWpfRasterScaleY
                    : display ? ImportedAptosDisplayWpfRasterScaleY : 1;
                double cx = paragraph.Align == TextAlign.Center ? bounds.X + bounds.Width / 2 : x;
                double cy = circle || !display ? y : y + formatted.Height;
                return new LayoutRect(cx + (rect.X - cx) * sx, cy + (rect.Y - cy) * sy,
                    rect.Width * sx, rect.Height * sy);
            }, MeasureHyperlinkSpecial, HyperlinkEffectRanges);
        var rotation = ShapeTransformPlanner.PlanShapeTransform(
            bounds, orientation.RotationAngleDegrees, false, false);
        return new SlideShowShapeTextHitPlan(rotation.Append(transform.TextRenderTransform), links);
    }

    private static TextNativeMeasurement<FormattedText> MeasureHyperlinkParagraph(FormattedText formatted) =>
        new(formatted, formatted.Height, formatted.WidthIncludingTrailingWhitespace);

    private static TextBaselineFragmentMeasure MeasureHyperlinkSpecial(
        ResolvedRun run, string value, double scale, bool rtl, TextParagraphRenderRoute route, double width)
    {
        var direction = ToFlowDirection(rtl);
        var formatted = route == TextParagraphRenderRoute.Effects
            ? BuildSingleRunFormattedText(run.WithText(value), width, direction)
            : BuildSingleRunFormattedTextAt(run, value, scale, direction);
        double advance = route == TextParagraphRenderRoute.Effects
            ? formatted.Width : formatted.WidthIncludingTrailingWhitespace;
        return new(advance, formatted.Baseline, formatted.Height);
    }

    private static IReadOnlyList<LayoutRect> HyperlinkEffectRanges(ResolvedRun run, bool rtl, double width)
    {
        if (run.Text.Length == 0)
            return Array.Empty<LayoutRect>();
        var formatted = BuildSingleRunFormattedText(run, width, ToFlowDirection(rtl));
        var geometry = formatted.BuildHighlightGeometry(new System.Windows.Point(0, 0), 0, run.Text.Length);
        if (geometry is null)
            return Array.Empty<LayoutRect>();
        return geometry.GetFlattenedPathGeometry().Figures.Select(figure =>
        {
            var rect = new PathGeometry(new[] { figure }).Bounds;
            return new LayoutRect(rect.X, rect.Y, rect.Width, rect.Height);
        }).ToArray();
    }
}
