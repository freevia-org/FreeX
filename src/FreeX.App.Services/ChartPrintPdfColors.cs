using Free.Shared.Pdf;
using FreeX.App.Presentation.Charts;

namespace FreeX.App.Services;

/// <summary>Converts chart drawing operations to neutral tones for black-and-white printing.</summary>
internal static class ChartPrintPdfColors
{
    public static List<PdfDrawOp> Apply(IEnumerable<PdfDrawOp> ops) => ops.Select(Convert).ToList();

    private static PdfColor Gray(PdfColor color)
    {
        var value = ChartPrintColorPolicy.Luminance(color.R, color.G, color.B);
        return new PdfColor(value, value, value);
    }

    private static PdfColor? Gray(PdfColor? color) => color is { } value ? Gray(value) : null;

    private static PdfLinearGradient? Gray(PdfLinearGradient? gradient) => gradient is null ? null : gradient with
    {
        Stops = gradient.Stops.Select(stop => stop with { Color = Gray(stop.Color) }).ToArray()
    };

    private static PdfPatternFill Gray(PdfPatternFill pattern) => pattern with
    {
        Foreground = Gray(pattern.Foreground), Background = Gray(pattern.Background)
    };

    private static PdfDrawOp Convert(PdfDrawOp op) => op switch
    {
        PdfFillRect rect => rect with { Color = Gray(rect.Color) },
        PdfStrokeRect rect => rect with { Color = Gray(rect.Color) },
        PdfFillEllipse ellipse => ellipse with { Color = Gray(ellipse.Color) },
        PdfStrokeEllipse ellipse => ellipse with { Color = Gray(ellipse.Color) },
        PdfLine line => line with { Color = Gray(line.Color) },
        PdfFilledTriangle triangle => triangle with { Color = Gray(triangle.Color) },
        PdfPath path => path with { FillColor = Gray(path.FillColor), StrokeColor = Gray(path.StrokeColor) },
        PdfText text => text with { Color = Gray(text.Color), StrokeColor = Gray(text.StrokeColor), FillGradient = Gray(text.FillGradient) },
        PdfFillRectPattern rect => rect with { Pattern = Gray(rect.Pattern) },
        PdfFillEllipsePattern ellipse => ellipse with { Pattern = Gray(ellipse.Pattern) },
        PdfPathPattern path => path with { Pattern = Gray(path.Pattern), StrokeColor = Gray(path.StrokeColor) },
        PdfFillRectLinearGradient rect => rect with { Gradient = Gray(rect.Gradient)!, FallbackColor = Gray(rect.FallbackColor) },
        PdfStrokeRectLinearGradient rect => rect with { Gradient = Gray(rect.Gradient)!, FallbackColor = Gray(rect.FallbackColor) },
        PdfFillEllipseLinearGradient ellipse => ellipse with { Gradient = Gray(ellipse.Gradient)!, FallbackColor = Gray(ellipse.FallbackColor) },
        PdfStrokeEllipseLinearGradient ellipse => ellipse with { Gradient = Gray(ellipse.Gradient)!, FallbackColor = Gray(ellipse.FallbackColor) },
        PdfLineLinearGradient line => line with { Gradient = Gray(line.Gradient)!, FallbackColor = Gray(line.FallbackColor) },
        PdfFillRectRadialGradient rect => rect with
        {
            Gradient = rect.Gradient with { Stops = rect.Gradient.Stops.Select(stop => stop with { Color = Gray(stop.Color) }).ToArray() },
            FallbackColor = Gray(rect.FallbackColor)
        },
        PdfPathLinearGradient path => path with
        {
            FillGradient = Gray(path.FillGradient), FillFallbackColor = Gray(path.FillFallbackColor),
            StrokeGradient = Gray(path.StrokeGradient), StrokeFallbackColor = Gray(path.StrokeFallbackColor)
        },
        PdfRotationGroup group => group with { Ops = Apply(group.Ops) },
        PdfClipGroup group => group with { Ops = Apply(group.Ops) },
        PdfOpacityGroup group => group with { Ops = Apply(group.Ops) },
        PdfEffectGroup group => group with
        {
            Ops = Apply(group.Ops), Parameters = group.Parameters with
            {
                Color = Gray(group.Parameters.Color), SecondaryColor = Gray(group.Parameters.SecondaryColor)
            }
        },
        PdfImage image => image with { ColorEffects = image.ColorEffects with { Grayscale = true } },
        _ => op
    };
}
