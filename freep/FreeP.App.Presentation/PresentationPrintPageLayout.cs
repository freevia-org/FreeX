using Free.Shared.AppServices.Printing;
using Free.Shared.Pdf;

namespace FreeP.App.Compositor;

public enum PresentationPrintScaling { Fit, ActualSize }

public sealed record PresentationPrintPaper(double WidthPoints, double HeightPoints);

public sealed record PresentationPrintPlacement(
    double PageWidth, double PageHeight, double X, double Y, double Width, double Height);

/// <summary>Places a document page on paper in top-left point coordinates.</summary>
public static class PresentationPrintPageLayout
{
    public static PresentationPrintPlacement Plan(double sourceWidth, double sourceHeight,
        PresentationPrintPaper? paper, PrintOrientation orientation, PresentationPrintScaling scaling)
    {
        static void Check(double value)
        {
            if (!double.IsFinite(value) || value <= 0)
                throw new ArgumentOutOfRangeException(nameof(value));
        }
        Check(sourceWidth);
        Check(sourceHeight);
        var width = paper?.WidthPoints ?? sourceWidth;
        var height = paper?.HeightPoints ?? sourceHeight;
        Check(width);
        Check(height);
        if (!Enum.IsDefined(orientation) || !Enum.IsDefined(scaling))
            throw new ArgumentOutOfRangeException(nameof(orientation));
        if ((orientation == PrintOrientation.Portrait && width > height) ||
            (orientation == PrintOrientation.Landscape && height > width))
            (width, height) = (height, width);
        var scale = scaling == PresentationPrintScaling.Fit
            ? Math.Min(width / sourceWidth, height / sourceHeight) : 1;
        var w = sourceWidth * scale;
        var h = sourceHeight * scale;
        return new(width, height, (width - w) / 2, (height - h) / 2, w, h);
    }

    public static PdfContentDocument Apply(PdfContentDocument document, PresentationPrintRequest request)
    {
        return document with { Pages = document.Pages.Select(page =>
        {
            var p = Plan(page.WidthPoints, page.HeightPoints, request.Paper, request.Orientation, request.Scaling);
            if (p.PageWidth == page.WidthPoints && p.PageHeight == page.HeightPoints)
                return page;
            var ops = PdfContentPagePlacement.MapOps(page, p.X, p.Y, p.Width, p.Height, p.PageHeight);
            var scale = p.Width / page.WidthPoints;
            return new PdfContentPage(p.PageWidth, p.PageHeight,
                [new PdfClipGroup(0, 0, p.PageWidth, p.PageHeight, ops)],
                page.LinkOverlays?.Select(link => link with
                {
                    X = p.X + link.X * scale, Y = p.Y + link.Y * scale,
                    Width = link.Width * scale, Height = link.Height * scale
                }).ToArray(),
                page.NamedDestinations?.Select(destination => destination with
                {
                    X = p.X + destination.X * scale, Y = p.Y + destination.Y * scale
                }).ToArray());
        }).ToArray() };
    }
}
