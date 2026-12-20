using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Rendering.Avalonia;

public sealed partial class SlideCanvas
{
    private sealed record HyperlinkTextArtifact(
        FormattedText Formatted, ResolvedParagraph Paragraph, TextAutoFitKind AutoFit,
        bool Wrap, double? FontScale);

    public static SlideShowShapeTextHitPlan PlanHyperlinkBounds(TextBody source, DrawOp.Shape shape)
    {
        var transform = ResolveShapeAutoFitPlan(shape);
        var text = shape.Text!;
        if (TextLayoutPlanner.GetVerticalRenderMode(text.VerticalType) == TextVerticalRenderMode.StackedUpright)
            return new(transform.TextRenderTransform, SlideShowNativeHyperlinkLayoutPlanner.PlanStacked(
                source, text, transform.Bounds, MeasureStackedGlyphAvalonia, MeasureHyperlinkSpecial));
        var orientation = TextLayoutPlanner.PlanTextOrientation(text, transform.Bounds);
        var bounds = orientation.TextBounds;
        bool circle = UsesImportedIncreasingCircleAptosCalibration(
            shape.UseImportedIncreasingCircleTextRaster, text, bounds);
        double? fontScale = circle ? ImportedIncreasingCircleAptosFontScale
            : ResolveFixedSizeAptosBodyTextHintingMode(text) is not null ? FixedSizeAptosBodyFontScale : null;
        double originY = ResolveImportedIncreasingCircleAptosOriginOffsetY(
            shape.UseImportedIncreasingCircleTextRaster, text, bounds);

        TextNativeMeasurement<HyperlinkTextArtifact> Measure(
            ResolvedParagraph paragraph, double width, bool wrap, TextAutoFitKind autoFit, double? scale)
        {
            var formatted = BuildFormattedText(paragraph, width, wrap, autoFit, scale);
            return new(new(formatted, paragraph, autoFit, wrap, scale), formatted.Height, formatted.Width);
        }

        var links = SlideShowNativeHyperlinkLayoutPlanner.Plan<HyperlinkTextArtifact>(
            source, text, bounds,
            request => Measure(request.Paragraph, request.MaxWidthDip, request.Text.Wrap,
                request.Text.AutoFitKind, fontScale),
            request => Measure(request.Paragraph, request.MaxWidthDip, request.Wrap, TextAutoFitKind.None, null),
            _ => 1,
            (artifact, paragraph, start, length, width, columns) =>
                HyperlinkRange(artifact, start, length, width),
            (paragraph, artifact, x, y, rect, columns) => columns ? rect
                : new LayoutRect(rect.X, rect.Y + originY, rect.Width, rect.Height),
            MeasureHyperlinkSpecial);
        var rotation = ShapeTransformPlanner.PlanShapeTransform(
            bounds, orientation.RotationAngleDegrees, false, false);
        return new SlideShowShapeTextHitPlan(rotation.Append(transform.TextRenderTransform), links);
    }

    private static IReadOnlyList<LayoutRect> HyperlinkRange(
        HyperlinkTextArtifact artifact, int start, int length, double width)
    {
        var paragraph = artifact.Paragraph;
        var first = paragraph.Runs[0];
        Typeface Face(ResolvedRun run) => new(ResolvePowerPointFontFamily(run.FontFamily),
            run.Italic ? FontStyle.Italic : FontStyle.Normal,
            run.Bold ? FontWeight.Bold : FontWeight.Normal, FontStretch.Normal);
        double Size(ResolvedRun run) => run.FontSizePt * 96 / 72 *
            (artifact.FontScale ?? ResolvePowerPointFontScale(run.FontFamily));
        var styles = new List<ValueSpan<TextRunProperties>>();
        int offset = 0;
        foreach (var run in paragraph.Runs)
        {
            if (run.Text.Length > 0)
                styles.Add(new ValueSpan<TextRunProperties>(offset, run.Text.Length,
                    new GenericTextRunProperties(Face(run), Size(run), null, Brushes.Black)));
            offset += run.Text.Length;
        }
        using var layout = new TextLayout(string.Concat(paragraph.Runs.Select(r => r.Text)),
            Face(first), Size(first), Brushes.Black,
            paragraph.Align switch
            {
                TextAlign.Center => TextAlignment.Center,
                TextAlign.Right => TextAlignment.Right,
                TextAlign.Justify or TextAlign.Distributed => TextAlignment.Justify,
                _ => TextAlignment.Left
            },
            artifact.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming.None, null,
            paragraph.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            artifact.Wrap && width > 0 ? width : double.PositiveInfinity, double.PositiveInfinity,
            ResolvePowerPointLineHeight(first.FontSizePt * 96 / 72, artifact.AutoFit),
            0, 0, null, styles);
        return layout.HitTestTextRange(start, length)
            .Select(r => new LayoutRect(r.X, r.Y, r.Width, r.Height)).ToArray();
    }

    private static TextBaselineFragmentMeasure MeasureHyperlinkSpecial(
        ResolvedRun run, string value, double scale, bool rtl, TextParagraphRenderRoute route, double width)
    {
        var direction = ToFlowDirection(rtl);
        var formatted = route == TextParagraphRenderRoute.Effects
            ? BuildSingleRunFormattedText(run.WithText(value), direction)
            : BuildSingleRunFormattedTextAt(run, value, scale, direction);
        double advance = route == TextParagraphRenderRoute.Baseline
            ? MeasureBaselineTextWidth(run, value, scale, formatted, direction) : formatted.Width;
        return new(advance, formatted.Baseline, formatted.Height);
    }
}
