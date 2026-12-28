using Free.Shared.AppServices.Printing;
using Free.Shared.Pdf;

namespace FreeW.App.Presentation.Shell;

/// <summary>Applies renderer-neutral print range and orientation policy to fixed-layout PDF content.</summary>
public static class FreeWFixedLayoutPdfPlanner
{
    public static PdfContentDocument Apply(PdfContentDocument document, PrintSelection selection)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(selection);
        selection.Validate();
        if (document.Pages.Count == 0)
            throw new InvalidOperationException("Print export requires at least one rendered page.");

        var selectedPages = selection.EffectivePageRange.ResolvePages(document.Pages.Count);
        if (selectedPages.Count == 0)
            throw new ArgumentException("The selected pages are outside the document.", nameof(selection));
        var pageIndices = selectedPages.Select((page, index) => (Original: page - 1, Index: index))
            .ToDictionary(p => p.Original, p => p.Index);
        var pages = selectedPages.Select(page => ApplyOrientation(document.Pages[page - 1], selection.Orientation))
            .ToArray();
        var properties = document.Properties;
        if (properties is { Outlines.Count: > 0 })
            properties = properties with
            {
                Outlines = properties.Outlines
                    .Where(outline => pageIndices.ContainsKey(outline.PageIndex))
                    .Select(outline =>
                    {
                        var page = document.Pages[outline.PageIndex];
                        var rotated = selection.Orientation switch
                        {
                            PrintOrientation.Portrait => page.WidthPoints > page.HeightPoints,
                            PrintOrientation.Landscape => page.HeightPoints > page.WidthPoints,
                            _ => false
                        };
                        return outline with
                        {
                            PageIndex = pageIndices[outline.PageIndex],
                            X = rotated && outline.Y is { } y ? page.HeightPoints - y : rotated ? null : outline.X,
                            Y = rotated ? outline.X : outline.Y
                        };
                    })
                    .ToArray()
            };
        return new PdfContentDocument(pages, properties);
    }

    private static PdfContentPage ApplyOrientation(PdfContentPage page, PrintOrientation orientation)
    {
        var shouldRotate = orientation switch
        {
            PrintOrientation.Portrait => page.WidthPoints > page.HeightPoints,
            PrintOrientation.Landscape => page.HeightPoints > page.WidthPoints,
            _ => false,
        };
        if (!shouldRotate)
            return page;

        return new PdfContentPage(
            page.HeightPoints,
            page.WidthPoints,
            [new PdfRotationGroup(
                page.WidthPoints / 2d,
                page.WidthPoints / 2d,
                90,
                page.Ops)],
            // Navigation geometry is top-left based, unlike the PDF user-space rotation above.
            LinkOverlays: page.LinkOverlays?.Select(link => link with
            {
                X = page.HeightPoints - link.Y - link.Height,
                Y = link.X,
                Width = link.Height,
                Height = link.Width
            }).ToArray(),
            NamedDestinations: page.NamedDestinations?.Select(destination => destination with
            {
                X = page.HeightPoints - destination.Y,
                Y = destination.X
            }).ToArray());
    }
}
