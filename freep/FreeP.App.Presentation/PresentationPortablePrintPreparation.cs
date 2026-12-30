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
        PrintSelection selection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(selection);
        cancellationToken.ThrowIfCancellationRequested();
        selection.Validate();
        if (selection.SelectionOnly || selection.DestinationKind != PrintDestinationKind.Printer ||
            selection.Sides != PrintSides.PrinterDefault ||
            selection.PrinterOptions is not null)
            throw new NotSupportedException("The PDF print handoff does not support additional printer overrides.");
        if (request.ColorMode != PresentationPrintColorMode.Color ||
            (request.FrameSlides && request.Layout != PresentationPrintLayoutKind.Handouts))
            throw new NotSupportedException("The selected color or frame setting is not supported by this PDF print layout.");

        var plan = PresentationPrintOutputPackageExecutor.BuildPackagePlan(request, presentation);
        cancellationToken.ThrowIfCancellationRequested();
        if (!plan.CanBuildPackage || plan.PageCount < 1)
            throw new InvalidOperationException(plan.DisabledReason ?? "No printable pages are available.");

        var prepared = request with { Copies = selection.Copies, Collate = selection.Collate,
            Orientation = selection.Orientation == PrintOrientation.Document ? request.Orientation : selection.Orientation,
            Paper = selection.Paper is { } paper ? new(paper.WidthPoints, paper.HeightPoints) : request.Paper,
            Scaling = selection.Scaling == PrintPageScaling.ActualSize ? PresentationPrintScaling.ActualSize : request.Scaling };
        if (selection.EffectivePageRange.Kind == PrintPageRangeKind.All)
            return prepared;

        var range = selection.EffectivePageRange;
        if (range.Kind is not (PrintPageRangeKind.Single or PrintPageRangeKind.Range or PrintPageRangeKind.List))
            throw new NotSupportedException("The selected page range is not supported.");
        var pages = PresentationPrintOutputPages.Resolve(range, plan.PageCount);

        // Select after layout: notes can overflow and handout slots must not be regrouped.
        if (request.Layout != PresentationPrintLayoutKind.FullPageSlides)
            return prepared with { OutputPageRange = range };

        var slides = pages
            .Select(page => plan.PreviewPlan.Pages[page - 1].SlideNumbers.Single())
            .ToArray();
        return prepared with
        {
            SlideRange = new PresentationSlideRangeRequest(PresentationSlideRangeKind.SelectedSlides, SelectedSlideNumbers: slides),
            PrintHiddenSlides = true
        };
    }
}
