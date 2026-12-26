using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Rendering.Avalonia;

public sealed partial class SlideCanvas
{
    internal readonly record struct TextRasterPolicy(double? FontScale, double OriginOffsetY, TextHintingMode? HintingMode);
    internal sealed record MorphParagraph(TextLayout Layout, double OriginOffsetY);

    internal static TextRasterPolicy ResolveTextRasterPolicy(bool increasingCircle, ResolvedTextLayout text, LayoutRect bounds)
    {
        bool circle = UsesImportedIncreasingCircleAptosCalibration(increasingCircle, text, bounds);
        var hinting = ResolveFixedSizeAptosBodyTextHintingMode(text);
        return new(circle ? ImportedIncreasingCircleAptosFontScale : hinting is not null ? FixedSizeAptosBodyFontScale : null,
            circle ? ImportedIncreasingCircleAptosOriginOffsetY : 0, hinting);
    }

    public static MorphTextMeasure CreateMorphTextMeasure(Presentation presentation, Slide slide) =>
        MorphTextGeometry.Create<MorphParagraph>(presentation, slide, CreateMorphParagraph,
            MeasureMorphRange, paragraph => paragraph.Layout.Dispose());

    public static SlideShowCharacterRangeMeasure CreateCharacterRangeMeasure(Presentation presentation, Slide slide) =>
        SlideShowCharacterRangeGeometry.Create<MorphParagraph>(presentation, slide, CreateMorphParagraph,
            (paragraph, start, length) => paragraph.Layout.HitTestTextRange(start, length)
                .Select(r => new LayoutRect(r.X, r.Y + paragraph.OriginOffsetY, r.Width, r.Height)).ToArray(),
            paragraph => paragraph.Layout.Dispose());

    internal static LayoutRect? MeasureMorphRange(MorphParagraph paragraph, int start, int length)
    {
        var rects = paragraph.Layout.HitTestTextRange(start, length).ToArray();
        if (rects.Length != 1)
            return null;
        var r = rects[0];
        return new LayoutRect(r.X, r.Y + paragraph.OriginOffsetY, r.Width, r.Height);
    }

    internal static TextNativeMeasurement<MorphParagraph> CreateMorphParagraph(
        TextParagraphMeasurementRequest request, bool increasingCircle, LayoutRect bounds)
    {
        var policy = ResolveTextRasterPolicy(increasingCircle, request.Text, bounds);
        var formatted = BuildFormattedText(request.Paragraph, request.MaxWidthDip,
            request.Text.Wrap, request.Text.AutoFitKind, policy.FontScale);
        return new(new(CreateMorphLayout(request, policy.FontScale), policy.OriginOffsetY),
            formatted.Height, formatted.Width);
    }

    private static TextLayout CreateMorphLayout(TextParagraphMeasurementRequest request, double? fontScale)
    {
        var paragraph = request.Paragraph;
        var first = paragraph.Runs.First();
        var overrides = new List<ValueSpan<TextRunProperties>>();
        int offset = 0;
        foreach (var run in paragraph.Runs)
        {
            var face = new Typeface(ResolvePowerPointFontFamily(run.FontFamily),
                run.Italic ? FontStyle.Italic : FontStyle.Normal,
                run.Bold ? FontWeight.Bold : FontWeight.Normal);
            if (run.Text.Length > 0)
                overrides.Add(new(offset, run.Text.Length, new GenericTextRunProperties(face,
                    run.FontSizePt * 96 / 72 * (fontScale ?? ResolvePowerPointFontScale(run.FontFamily)), null, Brushes.Black)));
            offset += run.Text.Length;
        }
        var typeface = new Typeface(ResolvePowerPointFontFamily(first.FontFamily),
            first.Italic ? FontStyle.Italic : FontStyle.Normal,
            first.Bold ? FontWeight.Bold : FontWeight.Normal);
        return new TextLayout(string.Concat(paragraph.Runs.Select(r => r.Text)), typeface,
            first.FontSizePt * 96 / 72 * (fontScale ?? ResolvePowerPointFontScale(first.FontFamily)), Brushes.Black,
            paragraph.Align switch { TextAlign.Center => TextAlignment.Center, TextAlign.Right => TextAlignment.Right,
                TextAlign.Justify or TextAlign.Distributed => TextAlignment.Justify, _ => TextAlignment.Left },
            request.Text.Wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming.None,
            textDecorations: null, paragraph.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            request.MaxWidthDip, double.PositiveInfinity,
            lineHeight: ResolvePowerPointLineHeight(first.FontSizePt * 96 / 72, request.Text.AutoFitKind),
            letterSpacing: 0, maxLines: 0, fontFeatures: null, textStyleOverrides: overrides);
    }
}
