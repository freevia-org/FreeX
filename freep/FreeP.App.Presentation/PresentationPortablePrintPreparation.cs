using Free.Shared.AppServices.Printing;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>FreeP prepares selected pages in the PDF, regardless of the queue backend.</summary>
public sealed class PresentationPreparedPrintService(IPlatformPrintService backend) : IPlatformPrintService
{
    public bool IsSupported => backend.IsSupported;
    public PrintRangeAndOrientationHandling RangeAndOrientationHandling => PrintRangeAndOrientationHandling.PreparedPdf;
    public Task<PrinterDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default) =>
        backend.DiscoverAsync(cancellationToken);
    public Task<PrintSubmissionResult> SubmitAsync(string pdfPath, PrintSelection selection,
        CancellationToken cancellationToken = default) => backend.SubmitAsync(pdfPath, selection, cancellationToken);
}

/// <summary>Maps printer selections to presentation PDF settings before any rendering or submission.</summary>
public static class PresentationPortablePrintPreparation
{
    public static PresentationPrintRequest Prepare(
        Presentation presentation,
        PresentationPrintRequest request,
        PrintSelection selection)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(selection);
        selection.Validate();
        if (selection.SelectionOnly || selection.DestinationKind != PrintDestinationKind.Printer ||
            selection.Orientation != PrintOrientation.Document || selection.Sides != PrintSides.PrinterDefault ||
            selection.PrinterOptions is not null)
            throw new NotSupportedException("The PDF print handoff supports document orientation and size only, without additional printer overrides.");
        if (request.ColorMode != PresentationPrintColorMode.Color ||
            (request.FrameSlides && request.Layout != PresentationPrintLayoutKind.Handouts))
            throw new NotSupportedException("The selected color or frame setting is not supported by this PDF print layout.");

        var plan = PresentationPrintOutputPackageExecutor.BuildPackagePlan(request, presentation);
        if (!plan.CanBuildPackage || plan.PageCount < 1)
            throw new InvalidOperationException(plan.DisabledReason ?? "No printable pages are available.");

        var prepared = request with { Copies = selection.Copies, Collate = selection.Collate };
        if (selection.EffectivePageRange.Kind == PrintPageRangeKind.All)
            return prepared;

        // Rebuilding a slide range cannot preserve handout slots or individual notes continuation pages.
        if (request.Layout != PresentationPrintLayoutKind.FullPageSlides)
            throw new NotSupportedException("Individual output pages are supported only for full-page slides.");

        var range = selection.EffectivePageRange;
        if (range.Kind is not (PrintPageRangeKind.Single or PrintPageRangeKind.Range or PrintPageRangeKind.List))
            throw new NotSupportedException("The selected page range is not supported.");
        // ResolvePages clamps out-of-range values; reject them instead of printing a different page.
        if (range.Kind == PrintPageRangeKind.List)
        {
            foreach (var part in range.PageList!.Split(','))
            {
                var ends = part.Split('-');
                if (int.Parse(ends[^1], System.Globalization.CultureInfo.InvariantCulture) > plan.PageCount)
                    throw new ArgumentOutOfRangeException(nameof(selection), "A requested page is outside the printable document.");
            }
        }
        else if (range.LastPage > plan.PageCount)
            throw new ArgumentOutOfRangeException(nameof(selection), "A requested page is outside the printable document.");

        var slides = range.ResolvePages(plan.PageCount)
            .Select(page => plan.PreviewPlan.Pages[page - 1].SlideNumbers.Single())
            .ToArray();
        return prepared with
        {
            SlideRange = new PresentationSlideRangeRequest(PresentationSlideRangeKind.SelectedSlides, SelectedSlideNumbers: slides),
            PrintHiddenSlides = true
        };
    }
}
