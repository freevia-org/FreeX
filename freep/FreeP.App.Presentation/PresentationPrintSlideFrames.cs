using Free.Shared.Pdf;

namespace FreeP.App.Compositor;

/// <summary>Composes a frame inside the slide edge without changing page or slide dimensions.</summary>
public static class PresentationPrintSlideFrames
{
    public static PdfContentDocument Compose(PdfRasterDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new PdfContentDocument(document.Pages.Select(page =>
        {
            const double stroke = 0.5;
            var inset = stroke / 2;
            return new PdfContentPage(page.WidthPoints, page.HeightPoints,
                [
                    new PdfImage(0, 0, page.WidthPoints, page.HeightPoints, page.ImageBytes, "image/png"),
                    new PdfStrokeRect(inset, inset, page.WidthPoints - stroke, page.HeightPoints - stroke,
                        new PdfColor(0x80, 0x80, 0x80), stroke)
                ], page.LinkOverlays);
        }).ToArray(), document.Properties);
    }
}
