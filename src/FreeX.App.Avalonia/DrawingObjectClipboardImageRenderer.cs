using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Free.Shared.AppServices;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Calc;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia;

/// <summary>
/// R139-shared-clipboard-images: renders a selected chart/shape/picture/text box into a PNG-backed
/// <see cref="PlatformClipboardImage"/> for the OS clipboard, mirroring the WPF host's identical fix
/// (<c>MainWindow.ClipboardCommands.TryRenderDrawingObjectClipboardImage</c>). Picture reuses SkiaSharp's
/// own decoder for full fidelity, including whatever alpha channel the source bytes carry. Charts use
/// the production chart layout and renderer with workbook data, independently of the visible viewport.
/// Shape/TextBox use the worksheet's drawing visuals and authored formatting. Returns null (never throws) when the
/// object can no longer be found or nothing sensible can be rendered.
/// </summary>
internal static class DrawingObjectClipboardImageRenderer
{
    public static PlatformClipboardImage? TryRender(
        Sheet? sheet, Workbook workbook, SelectionPaneObjectKind kind, Guid objectId)
    {
        if (sheet is null)
            return null;

        try
        {
            return kind switch
            {
                SelectionPaneObjectKind.Picture => RenderPicture(sheet, workbook.Theme, objectId),
                SelectionPaneObjectKind.Chart => RenderChart(sheet, workbook, objectId),
                SelectionPaneObjectKind.Shape => RenderShape(sheet, workbook.Theme, objectId),
                SelectionPaneObjectKind.TextBox => RenderTextBox(sheet, workbook.Theme, objectId),
                _ => null,
            };
        }
        catch
        {
            // Best-effort extra clipboard flavor -- never let a rendering hiccup fail the copy itself.
            return null;
        }
    }

    private static PlatformClipboardImage? RenderPicture(Sheet sheet, WorkbookTheme theme, Guid objectId)
    {
        var picture = sheet.Pictures.Find(p => p.Id == objectId);
        if (picture?.Kind == PictureKind.CellRangeSnapshot)
            return RenderDrawing(ViewportService.CreatePictureDrawingBounds(
                picture, 0, 0, picture.Width, picture.Height), theme, sheet.IsRightToLeft);

        if (picture?.DisplayImageBytes is not { Length: > 0 } imageBytes ||
            !double.IsFinite(picture.Width) || !double.IsFinite(picture.Height) ||
            !double.IsFinite(picture.RotationDegrees) || picture.Width <= 0 || picture.Height <= 0)
            return null;

        using var bitmap = SKBitmap.Decode(imageBytes);
        if (bitmap is null || bitmap.Width == 0 || bitmap.Height == 0)
            return null;

        var width = picture.Width;
        var height = picture.Height;
        var radians = picture.RotationDegrees % 360 * Math.PI / 180;
        var cos = Math.Abs(Math.Cos(radians));
        var sin = Math.Abs(Math.Sin(radians));
        // Avoid an extra pixel at exact quarter turns due to floating-point rounding.
        var pixelWidth = Math.Ceiling(width * cos + height * sin - 1e-8);
        var pixelHeight = Math.Ceiling(width * sin + height * cos - 1e-8);
        if (pixelWidth < 1 || pixelHeight < 1 || pixelWidth * pixelHeight > 16_000_000 ||
            pixelWidth > 16384 || pixelHeight > 16384)
            return null;

        if (!double.IsFinite(picture.CropLeft) || !double.IsFinite(picture.CropTop) ||
            !double.IsFinite(picture.CropRight) || !double.IsFinite(picture.CropBottom))
            return null;

        SKRect source;
        var destination = new SKRect((float)(-width / 2), (float)(-height / 2), (float)(width / 2), (float)(height / 2));
        if (picture.CropLeft < 0 || picture.CropTop < 0 || picture.CropRight < 0 || picture.CropBottom < 0)
        {
            var plan = Free.Shared.Drawing.SourceRectCropGeometry.Plan(
                bitmap.Width, bitmap.Height, picture.CropLeft, picture.CropTop, picture.CropRight, picture.CropBottom);
            source = new SKRect(plan.SourceX, plan.SourceY, plan.SourceX + plan.SourceWidth, plan.SourceY + plan.SourceHeight);
            destination = new SKRect(
                (float)(-width / 2 + width * plan.DestinationInsetLeft),
                (float)(-height / 2 + height * plan.DestinationInsetTop),
                (float)(width / 2 - width * plan.DestinationInsetRight),
                (float)(height / 2 - height * plan.DestinationInsetBottom));
        }
        else
        {
            var left = Math.Clamp(picture.CropLeft, 0, 0.99);
            var top = Math.Clamp(picture.CropTop, 0, 0.99);
            var right = Math.Clamp(picture.CropRight, 0, 0.99);
            var bottom = Math.Clamp(picture.CropBottom, 0, 0.99);
            source = new SKRect(
                (float)(left * bitmap.Width), (float)(top * bitmap.Height),
                (float)(Math.Min(1, left + Math.Max(0.01, 1 - left - right)) * bitmap.Width),
                (float)(Math.Min(1, top + Math.Max(0.01, 1 - top - bottom)) * bitmap.Height));
        }

        using var surface = SKSurface.Create(new SKImageInfo((int)pixelWidth, (int)pixelHeight));
        if (surface is null)
            return null;
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Translate((float)(pixelWidth / 2), (float)(pixelHeight / 2));
        canvas.RotateDegrees((float)(picture.RotationDegrees % 360));
        canvas.Scale(picture.FlipHorizontal ? -1 : 1, picture.FlipVertical ? -1 : 1);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawBitmap(bitmap, source, destination, SKSamplingOptions.Default, paint);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data is null ? null : new PlatformClipboardImage(data.ToArray(), (int)pixelWidth, (int)pixelHeight);
    }

    private static PlatformClipboardImage? RenderChart(Sheet sheet, Workbook workbook, Guid objectId)
    {
        var chart = sheet.Charts.Find(c => c.Id == objectId);
        if (chart is null || CreateChartVisual(workbook, chart, hostSheetId: sheet.Id) is not { } visual)
            return null;

        var size = new Size(visual.Width, visual.Height);
        visual.Measure(size);
        visual.Arrange(new Rect(size));
        var pixels = new PixelSize((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height));
        using var target = new RenderTargetBitmap(pixels, new Vector(96, 96));
        target.Render(visual);
        return EncodeBitmap(target, pixels.Width, pixels.Height);
    }

    // A fresh visual excludes selection handles and other on-sheet interaction chrome. Read the
    // workbook directly: a chart may reference another sheet or cells outside the viewport sample.
    internal static Canvas? CreateChartVisual(
        Workbook workbook,
        ChartModel chart,
        double? renderWidth = null,
        double? renderHeight = null,
        SheetId? hostSheetId = null)
    {
        if (!ChartLayoutEngine.IsSupported(chart.Type))
            return null;

        var readCell = ViewportService.CreateChartDataCellReader(workbook, chart, includeHiddenCells: true);
        bool ReadCell(uint row, uint col, out ScalarValue? rawValue, out double value, out string text)
        {
            (rawValue, text) = readCell(row, col);
            return ChartRenderPolicyPlanner.TryGetNumericValue(rawValue, text, out value);
        }

        var width = Math.Max(1, renderWidth ?? chart.Width);
        var height = Math.Max(1, renderHeight ?? chart.Height);
        var inset = Math.Min(28, Math.Min(width, height) / 4);
        var plotArea = new PlotRect(inset, inset, Math.Max(1, width - (2 * inset)), Math.Max(1, height - (2 * inset)));
        var request = ChartLayoutRequestBuilder.TryBuild(chart, plotArea, ReadCell, new AvaloniaTextMeasurer(),
            workbook.GetSheet(chart.DataRange.Start.Sheet), FreeX.App.Services.ChartSeriesNameResolver.Create(workbook, chart), FreeX.App.Services.ChartSeriesValueResolver.Create(workbook, chart));
        if (request is null)
            return null;

        request = FreeX.App.Services.ChartErrorBarRangeResolver.Apply(workbook, request, hostSheetId);
        request = FreeX.App.Services.ChartRangeDataLabelResolver.Apply(workbook, request, hostSheetId);
        var visual = AvaloniaChartVisualFactory.Render(chart, request, workbook.Theme, width, height).Canvas;
        if (AvaloniaPivotChartFieldButtonVisual.Create(chart) is { } fieldButtons)
        {
            // The chart canvas clips to its authored bounds. Print preview scales the whole
            // visual, including these labels, into the page-space chart rectangle.
            Canvas.SetLeft(fieldButtons, PivotChartFieldButtonPlanner.Inset);
            Canvas.SetTop(fieldButtons, PivotChartFieldButtonPlanner.Inset);
            visual.Children.Add(fieldButtons);
        }
        return visual;
    }

    private static PlatformClipboardImage? RenderShape(Sheet sheet, WorkbookTheme theme, Guid objectId)
    {
        var shape = sheet.DrawingShapes.Find(s => s.Id == objectId);
        return shape is null ? null : RenderDrawing(
            ViewportService.CreateShapeDrawingBounds(shape, theme, 0, 0, shape.Width, shape.Height), theme);
    }

    private static PlatformClipboardImage? RenderTextBox(Sheet sheet, WorkbookTheme theme, Guid objectId)
    {
        var textBox = TextBoxModel.FindById(sheet.TextBoxes, objectId);
        return textBox is null ? null : RenderDrawing(
            ViewportService.CreateTextBoxDrawingBounds(textBox, theme, 0, 0, textBox.Width, textBox.Height), theme);
    }

    private static PlatformClipboardImage? RenderDrawing(
        DrawingObjectBounds bounds, WorkbookTheme theme, bool isSheetRightToLeft = false)
    {
        if (!double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) ||
            !double.IsFinite(bounds.RotationDegrees) || bounds.Width <= 0 || bounds.Height <= 0)
            return null;

        var radians = bounds.RotationDegrees % 360 * Math.PI / 180;
        var cos = Math.Abs(Math.Cos(radians));
        var sin = Math.Abs(Math.Sin(radians));
        var width = Math.Ceiling(bounds.Width * cos + bounds.Height * sin - 1e-8);
        var height = Math.Ceiling(bounds.Width * sin + bounds.Height * cos - 1e-8);
        if (width < 1 || height < 1 || width * height > 16_000_000 || width > 16384 || height > 16384)
            return null;

        var plan = DrawingObjectRenderPlanner.Plan(bounds);
        if (!plan.IsReady)
            return null;

        var visual = MainWindow.CreateDrawingObjectVisual(
            plan, bounds.Width, bounds.Height, theme, isSheetRightToLeft, mirrorSheetCoordinates: false);
        var canvas = new Canvas { Width = width, Height = height, ClipToBounds = true };
        Canvas.SetLeft(visual, (width - bounds.Width) / 2);
        Canvas.SetTop(visual, (height - bounds.Height) / 2);
        canvas.Children.Add(visual);
        var size = new Size(width, height);
        canvas.Measure(size);
        canvas.Arrange(new Rect(size));
        using var target = new RenderTargetBitmap(new PixelSize((int)width, (int)height), new Vector(96, 96));
        target.Render(canvas);
        return EncodeBitmap(target, (int)width, (int)height);
    }

    private static PlatformClipboardImage? EncodeBitmap(RenderTargetBitmap target, int width, int height)
    {
        using var stream = new MemoryStream();
        target.Save(stream);
        return stream.Length == 0 ? null : new PlatformClipboardImage(stream.ToArray(), width, height);
    }
}
