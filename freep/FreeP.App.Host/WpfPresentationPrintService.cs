using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Free.Shared.Pdf.Skia;
using Free.Shared.AppServices.Printing;
using Free.Shared.Shell.Wpf;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Host;

internal static class WpfPresentationPrintService
{
    public static PresentationNativePrintHandoffHostCapabilities DetectCapabilities()
    {
        var hostName = PresentationShellTextCatalog.Resolve(
            PresentationShellTextCatalog.WpfPrintHostName);
        if (!OperatingSystem.IsWindows())
        {
            return PresentationNativePrintHandoffHostCapabilities.Deferred(
                hostName,
                PresentationShellTextCatalog.Resolve(
                    PresentationShellTextCatalog.WpfPrintWindowsOnlyStatus));
        }

        var discovery = WpfPrintQueueCatalog.Discover();
        return discovery.HasQueues
            ? PresentationNativePrintHandoffHostCapabilities.Available(hostName)
            : PresentationNativePrintHandoffHostCapabilities.Deferred(
                hostName,
                discovery.FailureReason ?? PresentationShellTextCatalog.Resolve(
                    PresentationShellTextCatalog.NoWindowsPrinterQueuesStatus));
    }

    public static WpfPaginatorPrintResult ShowPrintDialogAndPrint(
        Presentation presentation,
        PresentationPrintRequest request,
        string suggestedPrintJobName,
        Window owner)
    {
        ArgumentNullException.ThrowIfNull(presentation);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(owner);

        var plan = PresentationPrintOutputPackageExecutor.BuildPackagePlan(request, presentation);
        if (!plan.CanBuildPackage || plan.PageCount == 0)
            return new WpfPaginatorPrintResult(WpfPaginatorPrintOutcome.Cancelled);

        return WpfPaginatorPrintWorkflow.Execute(new WpfPaginatorPrintRequest(
            PresentationFileTextResources.NormalizePrintJobName(suggestedPrintJobName),
            context =>
            {
                var source = BuildPageSource(presentation, request);
                var placement = PresentationPrintPageLayout.Plan(
                    source.PageWidthPoints, source.PageHeightPoints,
                    new PresentationPrintPaper(context.PrintableAreaWidth * 0.75, context.PrintableAreaHeight * 0.75),
                    PrintOrientation.Document, request.Scaling);
                return new WpfRasterPagePaginator(source.Pages,
                    new Size(context.PrintableAreaWidth, context.PrintableAreaHeight),
                    new Rect(placement.X / 0.75, placement.Y / 0.75, placement.Width / 0.75, placement.Height / 0.75));
            },
            new WpfPaginatorPrintTicketOptions(
                Copies: request.Copies,
                Collate: request.Collate,
                Orientation: request.Orientation switch
                {
                    PrintOrientation.Portrait => PageOrientation.Portrait,
                    PrintOrientation.Landscape => PageOrientation.Landscape,
                    _ => null
                },
                PageWidthDip: request.Paper?.WidthPoints / 0.75,
                PageHeightDip: request.Paper?.HeightPoints / 0.75,
                Color: request.ColorMode switch
                {
                    PresentationPrintColorMode.Color => OutputColor.Color,
                    PresentationPrintColorMode.Grayscale => OutputColor.Grayscale,
                    PresentationPrintColorMode.PureBlackAndWhite => OutputColor.Monochrome,
                    _ => OutputColor.Color,
                }),
            PageRange: new WpfPaginatorPageRangeOptions(
                plan.PageCount,
                (first, last) => new WpfPaginatorPageRange(first, last)),
            Owner: owner));
    }

    internal static WpfPrintPageSource BuildPageSource(
        Presentation presentation,
        PresentationPrintRequest request)
    {
        return request.Layout switch
        {
            PresentationPrintLayoutKind.FullPageSlides => BuildFullPageSource(presentation, request),
            PresentationPrintLayoutKind.NotesPages => BuildNotesPageSource(presentation, request),
            PresentationPrintLayoutKind.Handouts => BuildHandoutSource(presentation, request),
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Layout, "Unsupported print layout."),
        };
    }

    private static WpfPrintPageSource BuildFullPageSource(
        Presentation presentation,
        PresentationPrintRequest request)
    {
        var renderPlan = PresentationRasterPdfExporter.BuildRenderPlan(
            presentation,
            // R137: carry the print request's own "Print hidden slides" choice through -- this native
            // WPF print path bypasses PresentationPrintOutputPackageExecutor entirely, so it needs the
            // same threading independently rather than defaulting to always-excluded.
            new PresentationRasterPdfExportRequest(request.SlideRange, PrintHiddenSlides: request.PrintHiddenSlides),
            WpfPresentationSlideImageRenderer.RenderSlideToPng,
            request.IncludeCommentsAndInkMarkup
                ? WpfPresentationSlideImageRenderer.RenderSlideToPngWithPrintMarkup
                : null);
        var document = PresentationPrintOutputPages.Select(
            new Free.Shared.Pdf.PdfRasterDocument(renderPlan.Pages), request.OutputPageRange);
        if (request.FrameSlides)
            return RenderDrawOpDocument(PresentationPrintSlideFrames.Compose(document));
        return new WpfPrintPageSource(
            document.Pages.Select(page => page.ImageBytes).ToArray(),
            renderPlan.PageWidthPoints,
            renderPlan.PageHeightPoints);
    }

    private static WpfPrintPageSource BuildNotesPageSource(
        Presentation presentation,
        PresentationPrintRequest request)
    {
        var document = PresentationNotesPagePdfExporter.BuildDocument(
            presentation,
            new PresentationNotesPagePdfExportRequest(request));
        return RenderDrawOpDocument(PresentationPrintOutputPages.Select(document, request.OutputPageRange));
    }

    private static WpfPrintPageSource BuildHandoutSource(
        Presentation presentation,
        PresentationPrintRequest request)
    {
        var document = PresentationHandoutPdfExporter.BuildDocument(
            presentation,
            new PresentationHandoutPdfExportRequest(request));
        return RenderDrawOpDocument(PresentationPrintOutputPages.Select(document, request.OutputPageRange));
    }

    private static WpfPrintPageSource RenderDrawOpDocument(Free.Shared.Pdf.PdfContentDocument document)
    {
        if (document.Pages.Count == 0)
            return new WpfPrintPageSource([], PresentationExportPlanner.DefaultPrintPageWidth, PresentationExportPlanner.DefaultPrintPageHeight);

        var firstPage = document.Pages[0];
        return new WpfPrintPageSource(
            SkiaPdfWriter.RenderPagesToPng(document, dpi: 96),
            firstPage.WidthPoints,
            firstPage.HeightPoints);
    }

}

internal sealed record WpfPrintPageSource(
    IReadOnlyList<byte[]> Pages,
    double PageWidthPoints,
    double PageHeightPoints);

internal sealed class WpfRasterPagePaginator : DocumentPaginator
{
    private readonly IReadOnlyList<byte[]> _pages;
    private Size _pageSize;
    private readonly Rect? _placement;

    public WpfRasterPagePaginator(IReadOnlyList<byte[]> pages, Size pageSize, Rect? placement = null)
    {
        _pages = pages ?? throw new ArgumentNullException(nameof(pages));
        if (pages.Count == 0)
            throw new ArgumentException("At least one print page is required.", nameof(pages));
        _pageSize = pageSize;
        _placement = placement;
    }

    public override IDocumentPaginatorSource Source => null!;

    public override bool IsPageCountValid => true;

    public override int PageCount => _pages.Count;

    public override Size PageSize
    {
        get => _pageSize;
        set => _pageSize = new Size(Math.Max(1, value.Width), Math.Max(1, value.Height));
    }

    public override DocumentPage GetPage(int pageNumber)
    {
        if (pageNumber < 0 || pageNumber >= _pages.Count)
            return DocumentPage.Missing;

        var bounds = _placement ?? new Rect(_pageSize);
        var image = new Image
        {
            Source = Decode(_pages[pageNumber]),
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Width = bounds.Width,
            Height = bounds.Height,
        };
        var canvas = new Canvas { ClipToBounds = true };
        Canvas.SetLeft(image, bounds.X);
        Canvas.SetTop(image, bounds.Y);
        canvas.Children.Add(image);
        var root = new Border
        {
            Background = Brushes.White,
            Width = _pageSize.Width,
            Height = _pageSize.Height,
            Child = canvas,
        };
        root.Measure(_pageSize);
        root.Arrange(new Rect(new Point(0, 0), _pageSize));
        root.UpdateLayout();
        return new DocumentPage(root, _pageSize, new Rect(_pageSize), new Rect(_pageSize));
    }

    private static BitmapSource Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
