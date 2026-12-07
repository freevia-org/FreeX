using Free.Shared.AppServices;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeX.App.Services;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private async Task CopySelectedRangeAsPrintedPictureAsync()
    {
        if (_isOpening || _isSaving)
            return;

        if (await TryCopySelectedDrawingObjectAsync())
            return;

        var range = _session.SelectedRange;

        if (_session.SelectedRanges.Count > 1)
        {
            ShowEditIssue("Copy as Picture supports one contiguous cell range.");
            return;
        }

        try
        {
            var workbook = _session.Workbook;
            var exportPrintPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
                workbook,
                new WorkbookExportPrintIntent(
                    WorkbookExportPrintScope.SelectedRange,
                    WorkbookExportPrintOutputKind.Pdf,
                    ActiveSheetIndex: Math.Max(0, workbook.IndexOfSheet(_session.ActiveSheet.Id)),
                    SelectedRange: range,
                    IgnorePrintAreas: true),
                WorkbookExportPrintSurface.PortablePdf);
            var exportPlan = PortablePdfExportPlanner.CreatePlan(exportPrintPlan, workbook);
            if (!exportPlan.IsReady)
            {
                ShowEditIssue(exportPlan.StatusText);
                return;
            }

            // A comment appendix is a print artifact, not part of the selected cell range's picture.
            var pageRequests = exportPlan.PageRequests
                .Where(static request => !request.IsCommentSummaryPage)
                .ToArray();
            if (pageRequests.Length == 0)
            {
                ShowEditIssue("The selected range has no printable cells.");
                return;
            }

            using var textMeasurer = new Pdf.SkiaPdfTextMeasurer();
            var pages = pageRequests
                .Select(request => WorkbookPdfContentBuilder.BuildPageWithPageSetup(
                    workbook,
                    exportPlan,
                    request,
                    ResolveWorkbookDirectoryForHeaderFooter(),
                    textMeasurer))
                .ToArray();
            const int dpi = 144;
            if (!TryGetClipboardBitmapSize(pages, dpi, out var width, out var totalHeight))
            {
                ShowEditIssue("The selected range is too large to copy as one bitmap.");
                return;
            }

            var pageImages = SkiaPdfWriter.EnumeratePagesToPng(new PdfContentDocument(pages), dpi);
            var image = ComposePagesAsClipboardBitmap(pageImages, pages.Length, width, totalHeight);
            if (image is null)
            {
                ShowEditIssue("The selected range is too large to copy as one bitmap.");
                return;
            }

            var write = await _platformClipboard.WriteAsync(new PlatformClipboardContent(Image: image));
            if (write.Status == PlatformClipboardWriteStatus.Unavailable)
            {
                ShowEditIssue(UiText.Get("Clipboard_UnavailableOnPlatform"));
                return;
            }
            if (!write.IsSuccess)
                throw new InvalidOperationException(write.ErrorMessage);

            RefreshShell(UiText.Format("MainLoc_CopiedX", FormatRangeReference(range)));
        }
        catch (Exception ex)
        {
            ShowEditIssue($"Copy as Picture failed: {ex.Message}");
        }
    }

    private static bool TryGetClipboardBitmapSize(
        IReadOnlyList<PdfContentPage> pages,
        int dpi,
        out int width,
        out int totalHeight)
    {
        const long maxPixels = 16_000_000;
        width = 0;
        totalHeight = 0;
        if (pages.Count == 0)
            return false;

        try
        {
            var scale = dpi / 72f;
            long heightSum = 0;
            foreach (var page in pages)
            {
                var pageWidth = Math.Max(1, checked((int)Math.Ceiling(page.WidthPoints * scale)));
                var pageHeight = Math.Max(1, checked((int)Math.Ceiling(page.HeightPoints * scale)));
                width = Math.Max(width, pageWidth);
                heightSum = checked(heightSum + pageHeight);
                if (heightSum > int.MaxValue || (long)width * heightSum > maxPixels)
                    return false;
            }

            totalHeight = checked((int)heightSum);
            return width > 0 && totalHeight > 0;
        }
        catch (OverflowException)
        {
            width = 0;
            totalHeight = 0;
            return false;
        }
    }

    private static PlatformClipboardImage? ComposePagesAsClipboardBitmap(
        IEnumerable<byte[]> pagePngs,
        int expectedPageCount,
        int width,
        int totalHeight)
    {
        if (expectedPageCount <= 0 || width <= 0 || totalHeight <= 0)
            return null;

        using var composite = new SKBitmap(width, totalHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(composite))
        {
            canvas.Clear(SKColors.White);
            var top = 0;
            var pageCount = 0;
            foreach (var png in pagePngs)
            {
                if (pageCount >= expectedPageCount)
                    return null;

                using var page = SKBitmap.Decode(png);
                if (page is null || page.Width <= 0 || page.Height <= 0 ||
                    page.Width > width || page.Height > totalHeight - top)
                    return null;

                canvas.DrawBitmap(
                    page,
                    new SKRect(
                        (width - page.Width) / 2f,
                        top,
                        (width + page.Width) / 2f,
                        top + page.Height),
                    SKSamplingOptions.Default);
                top += page.Height;
                pageCount++;
            }

            if (pageCount != expectedPageCount || top != totalHeight)
                return null;
            canvas.Flush();
        }

        using var image = SKImage.FromBitmap(composite);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded is null
            ? null
            : new PlatformClipboardImage(encoded.ToArray(), width, totalHeight);
    }
}
