using Free.Shared.AppServices;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeX.App.Services;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private async Task CopySelectedRangeAsShownOnScreenPictureAsync()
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

        var zoomFactor = GetActiveZoomFactor();
        if (!ScreenPictureViewportPlanner.TryPlan(
                _session.ComputeRangeMetrics,
                range,
                zoomFactor,
                minimumColumnWidthDip: 2,
                minimumRowHeightDip: 2,
                out var plan))
        {
            ShowEditIssue("The selected range is too large to copy as one bitmap.");
            return;
        }

        try
        {
            var viewport = _session.BuildScreenPictureViewport(plan);
            var ownedResources = new List<IDisposable>();
            try
            {
                if (CreateScreenPictureSurface(viewport, plan, zoomFactor, ownedResources) is not { } visual)
                {
                    ShowEditIssue("The selected range could not be rendered as one bitmap.");
                    return;
                }

                var pixelWidth = checked((int)visual.Bounds.Width);
                var pixelHeight = checked((int)visual.Bounds.Height);
                using var target = new global::Avalonia.Media.Imaging.RenderTargetBitmap(
                    new global::Avalonia.PixelSize(pixelWidth, pixelHeight),
                    new global::Avalonia.Vector(96, 96));
                target.Render(visual);
                using var stream = new MemoryStream();
                target.Save(stream);
                var image = new PlatformClipboardImage(stream.ToArray(), pixelWidth, pixelHeight);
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
            finally
            {
                foreach (var resource in ownedResources)
                    resource.Dispose();
            }
        }
        catch (Exception ex)
        {
            ShowEditIssue($"Copy as Picture failed: {ex.Message}");
        }
    }

    private global::Avalonia.Controls.Control? CreateScreenPictureSurface(
        ViewportModel viewport,
        ScreenPictureViewportPlan plan,
        double zoomFactor,
        ICollection<IDisposable> ownedResources)
    {
        var sheet = _session.ActiveSheet;
        if (viewport.RowMetrics.Count == 0 || viewport.ColMetrics.Count == 0)
            return null;

        // Mixed small and ordinary metrics grow by each cell's display minimum. Bound the
        // complete rendered extent before building controls or allocating the bitmap.
        if (!ScreenPictureViewportPlanner.TryPlan(
                _ => (
                    viewport.ColMetrics.Sum(metric => Math.Max(MinimumDisplayedColumnWidth, metric.Width)),
                    viewport.RowMetrics.Sum(metric => Math.Max(MinimumDisplayedRowHeight, metric.Height)),
                    viewport.RowMetrics.Count,
                    viewport.ColMetrics.Count),
                plan.Range,
                zoomFactor,
                minimumColumnWidthDip: 0,
                minimumRowHeightDip: 0,
                out var renderedPlan))
        {
            return null;
        }
        plan = renderedPlan;

        var cellsByAddress = viewport.Cells.ToDictionary(cell => (cell.Row, cell.Col));
        var rowMetrics = viewport.RowMetrics;
        var colMetrics = viewport.ColMetrics;
        var grid = new global::Avalonia.Controls.Grid
        {
            ClipToBounds = true,
            Background = global::Avalonia.Media.Brushes.White,
            FlowDirection = sheet.IsRightToLeft
                ? global::Avalonia.Media.FlowDirection.RightToLeft
                : global::Avalonia.Media.FlowDirection.LeftToRight
        };

        foreach (var metric in colMetrics)
            grid.ColumnDefinitions.Add(new global::Avalonia.Controls.ColumnDefinition
            {
                Width = new global::Avalonia.Controls.GridLength(GetDisplayedColumnWidth(metric, zoomFactor))
            });
        foreach (var metric in rowMetrics)
            grid.RowDefinitions.Add(new global::Avalonia.Controls.RowDefinition
            {
                Height = new global::Avalonia.Controls.GridLength(GetDisplayedRowHeight(metric, zoomFactor))
            });

        AddWorksheetBackgroundTiles(grid, BuildWorksheetBackgroundBrush(sheet.BackgroundImage),
            sheet, rowMetrics, colMetrics, zoomFactor, headerOffset: 0, showFormulas: _session.IsShowingFormulas);

        for (var rowIndex = 0; rowIndex < rowMetrics.Count; rowIndex++)
        {
            var rowMetric = rowMetrics[rowIndex];
            var row = rowMetric.Row;
            var rowHeight = GetDisplayedRowHeight(rowMetric, zoomFactor);
            for (var colIndex = 0; colIndex < colMetrics.Count; colIndex++)
            {
                var colMetric = colMetrics[colIndex];
                var col = colMetric.Col;
                var address = new CellAddress(sheet.Id, row, col);
                var mergeRegion = sheet.GetMergeRegion(address);
                if (mergeRegion is { } merge)
                {
                    var isVisibleAnchor = ViewportGeometryPlanner.ResolveVisibleMergeAnchor(merge, rowMetrics, colMetrics) is { } visibleAnchor &&
                        visibleAnchor.Row == row && visibleAnchor.Col == col;
                    if (!isVisibleAnchor)
                        continue;
                }

                var colWidth = GetDisplayedColumnWidth(colMetric, zoomFactor);
                var contentAddress = mergeRegion is { } contentMerge
                    ? new CellAddress(sheet.Id, contentMerge.Start.Row, contentMerge.Start.Col)
                    : address;
                if (!cellsByAddress.TryGetValue((contentAddress.Row, contentAddress.Col), out var cell) &&
                    contentAddress != address &&
                    ResolveOffViewportCell(contentAddress) is { } offViewportCell)
                {
                    cell = offViewportCell;
                }

                var rowSpan = 1;
                var colSpan = 1;
                var cellHeight = rowHeight;
                if (mergeRegion is { } visibleMerge)
                {
                    var span = ViewportGeometryPlanner.CalculateVisibleMergeSpan(
                        visibleMerge,
                        rowIndex,
                        colIndex,
                        rowMetrics,
                        colMetrics,
                        CreateAvaloniaViewportGeometrySettings(viewport, showHeadings: false, zoomFactor),
                        sheet.IsRowEffectivelyHidden,
                        sheet.IsColEffectivelyHidden);
                    (rowSpan, colSpan, cellHeight, colWidth) = (span.RowSpan, span.ColumnSpan, span.Height, span.Width);
                }

                var cellControl = CreateCell(cell, row, col, zoomFactor, colWidth, cellHeight, mergeRegion, includeSelection: false);
                if (rowSpan > 1)
                    global::Avalonia.Controls.Grid.SetRowSpan(cellControl, rowSpan);
                if (colSpan > 1)
                    global::Avalonia.Controls.Grid.SetColumnSpan(cellControl, colSpan);
                global::Avalonia.Controls.Grid.SetRow(cellControl, rowIndex);
                global::Avalonia.Controls.Grid.SetColumn(cellControl, colIndex);
                grid.Children.Add(cellControl);
                if (mergeRegion is null && CreateWorksheetBorderLayer(address, zoomFactor, sheet.IsRightToLeft) is { } borderLayer)
                    AddGridChild(grid, borderLayer, rowIndex, colIndex);
                if (mergeRegion is { } borderedMerge && borderedMerge.Start != borderedMerge.End)
                {
                    var perimeter = CreateMergedBorderPerimeter(
                        borderedMerge, rowMetrics, colMetrics, rowIndex, colIndex, rowSpan, colSpan, zoomFactor, cell.Style,
                        sheet.IsRightToLeft);
                    if (perimeter.Children.Count > 0)
                    {
                        global::Avalonia.Controls.Grid.SetRowSpan(perimeter, rowSpan);
                        global::Avalonia.Controls.Grid.SetColumnSpan(perimeter, colSpan);
                        global::Avalonia.Controls.Grid.SetRow(perimeter, rowIndex);
                        global::Avalonia.Controls.Grid.SetColumn(perimeter, colIndex);
                        grid.Children.Add(perimeter);
                    }
                }
            }
        }

        AddCellTextOverflowOverlayToGrid(
            grid, cellsByAddress, rowMetrics, colMetrics,
            showHeadings: false, zoomFactor, renderingViewport: viewport);
        var objectOverlay = CreateScreenPictureObjectOverlay(viewport, plan, zoomFactor, ownedResources);
        objectOverlay.ZIndex = 100;
        global::Avalonia.Controls.Grid.SetRowSpan(objectOverlay, rowMetrics.Count);
        global::Avalonia.Controls.Grid.SetColumnSpan(objectOverlay, colMetrics.Count);
        grid.Children.Add(objectOverlay);
        grid.Measure(new global::Avalonia.Size(plan.PixelWidth, plan.PixelHeight));
        grid.Arrange(new global::Avalonia.Rect(0, 0, plan.PixelWidth, plan.PixelHeight));
        if (!sheet.IsRightToLeft)
            return grid;

        // A detached visual needs a left-to-right parent for Avalonia to apply the
        // right-to-left mirror transform when the bitmap renders the surface.
        var captureRoot = new global::Avalonia.Controls.Grid
        {
            FlowDirection = global::Avalonia.Media.FlowDirection.LeftToRight,
            Width = plan.PixelWidth,
            Height = plan.PixelHeight,
            ClipToBounds = true,
            Children = { grid }
        };
        captureRoot.Measure(new global::Avalonia.Size(plan.PixelWidth, plan.PixelHeight));
        captureRoot.Arrange(new global::Avalonia.Rect(0, 0, plan.PixelWidth, plan.PixelHeight));
        return captureRoot;
    }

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
