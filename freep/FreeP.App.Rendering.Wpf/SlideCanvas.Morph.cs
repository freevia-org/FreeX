using System.Windows;
using System.Windows.Media;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Rendering.Wpf;

public sealed partial class SlideCanvas
{
    private sealed record MorphParagraph(FormattedText Text, double ScaleX, double ScaleY, double PivotX, double PivotY);

    public static MorphTextMeasure CreateMorphTextMeasure(Presentation presentation, Slide slide) =>
        MorphTextGeometry.Create<MorphParagraph>(presentation, slide, CreateMorphParagraph, (paragraph, start, length) =>
        {
            var geometry = paragraph.Text.BuildHighlightGeometry(new Point(0, 0), start, length);
            if (geometry is null || geometry.GetOutlinedPathGeometry().Figures.Count != 1)
                return null;
            var bounds = new ScaleTransform(paragraph.ScaleX, paragraph.ScaleY,
                paragraph.PivotX, paragraph.PivotY).TransformBounds(geometry.Bounds);
            return new LayoutRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        });

    public static SlideShowCharacterRangeMeasure CreateCharacterRangeMeasure(Presentation presentation, Slide slide) =>
        SlideShowCharacterRangeGeometry.Create<MorphParagraph>(presentation, slide, CreateMorphParagraph, (paragraph, start, length) =>
        {
            var geometry = paragraph.Text.BuildHighlightGeometry(new Point(0, 0), start, length);
            if (geometry is null) return [];
            var transform = new ScaleTransform(paragraph.ScaleX, paragraph.ScaleY, paragraph.PivotX, paragraph.PivotY);
            return geometry.GetOutlinedPathGeometry().Figures.Select(figure =>
            {
                var bounds = transform.TransformBounds(new PathGeometry(new[] { figure }).Bounds);
                return new LayoutRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            }).ToArray();
        });

    private static TextNativeMeasurement<MorphParagraph> CreateMorphParagraph(
        TextParagraphMeasurementRequest request, bool increasingCircle, LayoutRect _)
    {
            var formatted = BuildFormattedText(request.Paragraph, request.MaxWidthDip,
                request.Text.Wrap, request.UseIdealMetrics);
            var policy = GetPlainRasterPolicy(request.Paragraph, UsesImportedAptosFont(request.Text),
                UsesImportedAptosBodyFont(request.Text), increasingCircle);
            double height = formatted.Height;
            if (policy.Light)
                formatted.SetFontWeight(FontWeights.Light, 0, formatted.Text.Length);
            return new(new MorphParagraph(formatted, policy.ScaleX, policy.ScaleY,
                request.Paragraph.Align == TextAlign.Center
                    ? (request.MaxWidthDip + request.Text.InsetRightDip - request.Text.InsetLeftDip) / 2 : 0,
                policy.BottomPivot ? height : 0), height, formatted.WidthIncludingTrailingWhitespace);
    }
}
