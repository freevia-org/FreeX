using System.Globalization;
using Free.Shared.AppServices.Printing;
using Free.Shared.Pdf;

namespace FreeP.App.Compositor;

/// <summary>Selects already laid-out output pages without changing slide grouping or notes flow.</summary>
public static class PresentationPrintOutputPages
{
    public static PdfRasterDocument Select(PdfRasterDocument document, PrintPageRange? range)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (range is null)
            return document;

        var pages = Resolve(range, document.Pages.Count);
        return document with { Pages = pages.Select(page => document.Pages[page - 1]).ToArray() };
    }

    public static PdfContentDocument Select(PdfContentDocument document, PrintPageRange? range)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (range is null)
            return document;

        var pages = Resolve(range, document.Pages.Count);
        return document with { Pages = pages.Select(page => document.Pages[page - 1]).ToArray() };
    }

    public static IReadOnlyList<int> Resolve(PrintPageRange range, int pageCount)
    {
        ArgumentNullException.ThrowIfNull(range);
        range.Validate();
        if (pageCount < 1)
            throw new InvalidOperationException("No printable pages are available.");

        // Lists are canonical and ascending after validation. Reject rather than clamp.
        var last = range.Kind == PrintPageRangeKind.List
            ? int.Parse(range.PageList!.Split(',', '-')[^1], CultureInfo.InvariantCulture)
            : range.LastPage;
        if (last > pageCount)
            throw new ArgumentOutOfRangeException(nameof(range), "A requested page is outside the printable document.");
        return range.ResolvePages(pageCount);
    }
}
