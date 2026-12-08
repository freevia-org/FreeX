using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Free.Shared.Drawing;
using Free.Shared.Pdf;
using SkiaSharp;

namespace Free.Shared.Pdf.Skia;

/// <summary>
/// SkiaSharp PDF backend for the shared draw-op model. Unlike the dependency-free portable WinAnsi
/// writer, Skia <b>automatically embeds/subsets</b> the fonts it draws and maps Unicode text.
/// Text uses direct glyph drawing with codepoint font fallback, not complex-script shaping.
///
/// <para>
/// Consumes the same <see cref="PdfContentDocument"/> as <see cref="PortablePdfWriter"/>, so a
/// caller can route between Unicode (Skia) and dependency-free (portable) output with identical
/// geometry — only text fidelity differs. This is the content-agnostic core of FreeX's original
/// <c>SkiaPdfDocumentExporter</c>, lifted to the shared tier.
/// </para>
/// </summary>
public static class SkiaPdfWriter
{
    private const int LosslessEncodingQuality = 101;

    /// <summary>Serializes the shared content document to an embedded-font PDF.</summary>
    /// <param name="imageDiagnostics">
    /// Optional sink for non-fatal image warnings. An embedded image this backend cannot decode
    /// (e.g. corrupt or truncated bytes for a nominally-supported content type) is omitted from the
    /// page rather than failing the whole export; when this collection is supplied, one message per
    /// omitted image is appended to it so the loss is discoverable instead of silent. Mirrors
    /// <see cref="PortablePdfWriter.WriteToBytes"/>'s diagnostic policy so the two writers agree.
    /// </param>
    public static byte[] WriteToBytes(PdfContentDocument document, ICollection<string>? imageDiagnostics = null)
        => WriteToBytes(document, imageDiagnostics, fontSource: null);

    /// <summary>Writes embedded-font PDF text using an optional caller-selected font source.</summary>
    public static byte[] WriteToBytes(
        PdfContentDocument document,
        ICollection<string>? imageDiagnostics,
        PdfFontSourceResolver? fontSource)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var stream = new MemoryStream();
        Write(document, stream, imageDiagnostics, fontSource);
        return stream.ToArray();
    }

    /// <summary>
    /// Uses the Unicode-capable Skia backend when its native asset is available and retains the
    /// dependency-free writer as a platform fallback when Skia cannot initialize.
    /// </summary>
    /// <remarks>
    /// The one-parameter overload remains available for method-group bindings. Callers that collect
    /// non-fatal image warnings can use the required two-parameter overload below.
    /// </remarks>
    public static byte[] WriteToBytesWithPortableFallback(
        PdfContentDocument document,
        string headerComment = PortablePdfWriter.DefaultHeaderComment)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var stream = new MemoryStream();
        PdfBackendFallbackExecutor.Execute(
            stream,
            target => Write(document, target),
            target =>
            {
                // r280: the fallback used to drop the caller's header and take the shared default,
                // which named FreeX.
                PortablePdfWriter.Write(document, target, headerComment);
                return document.Pages.Count;
            });
        return stream.ToArray();
    }

    /// <summary>
    /// Uses the same Skia-then-portable fallback while forwarding non-fatal image diagnostics from
    /// the backend that ultimately produced the document.
    /// </summary>
    public static byte[] WriteToBytesWithPortableFallback(
        PdfContentDocument document,
        ICollection<string> imageDiagnostics,
        string headerComment = PortablePdfWriter.DefaultHeaderComment)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(imageDiagnostics);

        try
        {
            return WriteToBytes(document, imageDiagnostics);
        }
        catch (Exception ex) when (SkiaPdfAvailabilityHelper.IsSkiaUnavailable(ex))
        {
            imageDiagnostics.Clear();
            return PortablePdfWriter.WriteToBytes(document, headerComment, imageDiagnostics);
        }
    }

    public static IReadOnlyList<byte[]> RenderPagesToPng(PdfContentDocument document, int dpi = 96)
        => RenderPagesToPng(document, dpi, fontSource: null);

    /// <summary>Renders pages with the same caller-selected fonts used by vector PDF export.</summary>
    public static IReadOnlyList<byte[]> RenderPagesToPng(
        PdfContentDocument document,
        int dpi,
        PdfFontSourceResolver? fontSource)
    {
        return EnumeratePagesToPng(document, dpi, fontSource).ToArray();
    }

    /// <summary>
    /// Renders a document one page at a time. Consumers that compose or upload the output can
    /// release each encoded page before the next page is rendered instead of retaining the whole
    /// document's raster output in memory.
    /// </summary>
    public static IEnumerable<byte[]> EnumeratePagesToPng(PdfContentDocument document, int dpi = 96)
        => EnumeratePagesToPng(document, dpi, fontSource: null);

    /// <summary>Renders one page at a time using caller-selected fonts before system fallback.</summary>
    public static IEnumerable<byte[]> EnumeratePagesToPng(
        PdfContentDocument document,
        int dpi,
        PdfFontSourceResolver? fontSource)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.Pages.Count == 0)
            throw new InvalidOperationException("Raster rendering requires at least one page.");
        ValidateRasterDpi(dpi);

        return EnumeratePagesToPngCore(document, dpi, fontSource);
    }

    private static IEnumerable<byte[]> EnumeratePagesToPngCore(
        PdfContentDocument document, int dpi, PdfFontSourceResolver? fontSource)
    {
        using var typefaces = PdfTypefaceSet.Create(fontSource);
        using var textRenderer = new FallbackTextRenderer();
        var scale = dpi / 72f;
        foreach (var page in document.Pages)
        {
            var width = Math.Max(1, checked((int)Math.Ceiling(page.WidthPoints * scale)));
            var height = Math.Max(1, checked((int)Math.Ceiling(page.HeightPoints * scale)));
            using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.White);
            canvas.Scale(scale, scale);
            RenderPage(canvas, page, typefaces, textRenderer);
            canvas.Flush();
            using var image = SKImage.FromBitmap(bitmap);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            yield return encoded.ToArray();
        }
    }

    /// <summary>
    /// Renders <paramref name="document"/> to <paramref name="stream"/> via Skia's PDF backend.
    /// Draw ops are interpreted in PDF user space (origin bottom-left, y-up) and mapped to Skia's
    /// top-left, y-down canvas, matching the portable writer's geometry.
    /// </summary>
    /// <param name="imageDiagnostics">See <see cref="WriteToBytes"/>.</param>
    public static int Write(PdfContentDocument document, Stream stream, ICollection<string>? imageDiagnostics = null) =>
        WriteCore(document, stream, rasterization: null, imageDiagnostics, fontSource: null);

    /// <summary>Writes vector PDF text using caller-selected font data before system fallback.</summary>
    public static int Write(
        PdfContentDocument document,
        Stream stream,
        ICollection<string>? imageDiagnostics,
        PdfFontSourceResolver? fontSource) =>
        WriteCore(document, stream, rasterization: null, imageDiagnostics, fontSource);

    /// <summary>Writes raster pages at the requested DPI, with optional selectable text and live PDF annotations.</summary>
    /// <param name="imageDiagnostics">See <see cref="WriteToBytes"/>.</param>
    public static int WriteRasterized(
        PdfContentDocument document,
        Stream stream,
        int dpi,
        bool includeSelectableText,
        ICollection<string>? imageDiagnostics = null)
    {
        ValidateRasterDpi(dpi);
        return WriteCore(document, stream, new Rasterization(dpi, includeSelectableText), imageDiagnostics, fontSource: null);
    }

    /// <summary>Uses caller-selected fonts for raster pages and their selectable-text overlays.</summary>
    public static int WriteRasterized(
        PdfContentDocument document,
        Stream stream,
        int dpi,
        bool includeSelectableText,
        ICollection<string>? imageDiagnostics,
        PdfFontSourceResolver? fontSource)
    {
        ValidateRasterDpi(dpi);
        return WriteCore(document, stream, new Rasterization(dpi, includeSelectableText), imageDiagnostics, fontSource);
    }

    private readonly record struct Rasterization(int Dpi, bool IncludeSelectableText);

    private static int WriteCore(
        PdfContentDocument document,
        Stream stream,
        Rasterization? rasterization,
        ICollection<string>? imageDiagnostics,
        PdfFontSourceResolver? fontSource)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanWrite)
            throw new ArgumentException("PDF export requires a writable stream.", nameof(stream));
        if (document.Pages.Count == 0)
            throw new InvalidOperationException("PDF export requires at least one rendered page.");

        SkiaPdfDestinationEncoding.ValidateEmittedNames(document);
        PdfLinkTargetEncoding.ValidateEmittedExternalUris(document);

        if (stream.CanSeek)
        {
            stream.Position = 0;
            stream.SetLength(0);
        }

        var needsUpdate = document.Pages.Any(SkiaPdfCatalog.HasFractionalPageSize)
            || document.Pages.Any(page => PdfAnnotationPlanner.BuildLinkAnnotations(page).Count > 0)
            || document.Properties is { } properties
                && (!string.IsNullOrWhiteSpace(properties.Language) || properties.ViewerSettings is not null || properties.Outlines.Count > 0);
        // SKManagedWStream queries Position from a native callback, including on streams whose
        // CanSeek is false. Buffer those outputs even when no catalog/geometry revision is needed.
        if (!needsUpdate && stream.CanSeek)
            return WriteDocument(document, stream, rasterization, imageDiagnostics, fontSource);

        if (stream.CanRead && stream.CanSeek)
        {
            var pageCount = WriteDocument(document, stream, rasterization, imageDiagnostics, fontSource);
            SkiaPdfCatalog.AppendUpdate(stream, document.Properties, pageCount, document.Pages);
            return pageCount;
        }

        // The incremental update must read the generated PDF. Stage only for destinations
        // that cannot be read and repositioned, or cannot report the native writer's position.
        using var buffer = new MemoryStream();
        var bufferedPageCount = WriteDocument(document, buffer, rasterization, imageDiagnostics, fontSource);
        if (needsUpdate)
            SkiaPdfCatalog.AppendUpdate(buffer, document.Properties, bufferedPageCount, document.Pages);
        buffer.Position = 0;
        buffer.CopyTo(stream);
        return bufferedPageCount;
    }

    private static int WriteDocument(
        PdfContentDocument document,
        Stream stream,
        Rasterization? rasterization,
        ICollection<string>? imageDiagnostics,
        PdfFontSourceResolver? fontSource)
    {
        using var typefaces = PdfTypefaceSet.Create(fontSource);

        var pageCount = 0;
        using var textRenderer = new FallbackTextRenderer();
        var metadata = BuildMetadata(document.Properties);
        // Match the lossless page PNGs used by Windows. The quality setting controls the raster DPI.
        if (rasterization.HasValue)
            metadata.EncodingQuality = LosslessEncodingQuality;
        using (var pdf = SKDocument.CreatePdf(stream, metadata))
        {
            foreach (var page in document.Pages)
            {
                var fractionalSize = SkiaPdfCatalog.HasFractionalPageSize(page);
                var canvasWidth = fractionalSize ? Math.Ceiling(page.WidthPoints) : page.WidthPoints;
                var canvasHeight = fractionalSize ? Math.Ceiling(page.HeightPoints) : page.HeightPoints;
                var canvas = pdf.BeginPage((float)canvasWidth, (float)canvasHeight);
                if (fractionalSize)
                {
                    // Skia M119 rounds the PDF device to integral points. Reserve the entire page,
                    // then align its PDF bottom-left with the authored height before rendering
                    // content AND annotations. The catalog update restores the exact MediaBox.
                    canvas.Translate(0, (float)(canvasHeight - page.HeightPoints));
                    canvas.ClipRect(new SKRect(0, 0, (float)page.WidthPoints, (float)page.HeightPoints));
                }
                canvas.Clear(SKColors.White);
                if (rasterization is { } settings)
                {
                    using var image = RasterizePage(page, settings.Dpi, typefaces, textRenderer, imageDiagnostics);
                    canvas.DrawImage(image, new SKRect(0, 0, (float)page.WidthPoints, (float)page.HeightPoints), SKSamplingOptions.Default);
                    if (settings.IncludeSelectableText)
                        RenderPage(canvas, page, typefaces, textRenderer, selectableTextOnly: true);
                }
                else
                {
                    RenderPage(canvas, page, typefaces, textRenderer, imageDiagnostics);
                }

                AddNamedDestinations(canvas, page);
                AddLinkAnnotations(canvas, page);
                pdf.EndPage();
                pageCount++;
            }

            pdf.Close();
        }

        return pageCount;
    }

    internal static void ValidateRasterDpi(int dpi)
    {
        if (dpi is < 36 or > 600)
            throw new ArgumentOutOfRangeException(nameof(dpi));
    }

    internal static SKImage RasterizePage(
        PdfContentPage page,
        int dpi,
        PdfTypefaceSet typefaces,
        FallbackTextRenderer textRenderer,
        ICollection<string>? imageDiagnostics = null,
        bool transparentBackground = false)
    {
        var width = Math.Max(1, checked((int)Math.Ceiling(page.WidthPoints * dpi / 72d)));
        var height = Math.Max(1, checked((int)Math.Ceiling(page.HeightPoints * dpi / 72d)));
        var alphaType = transparentBackground ? SKAlphaType.Premul : SKAlphaType.Opaque;
        var imageInfo = new SKImageInfo(width, height, SKColorType.Rgba8888, alphaType);
        using var surface = SKSurface.Create(imageInfo)
            ?? throw new InvalidOperationException("Could not allocate the PDF page raster.");
        var canvas = surface.Canvas;
        canvas.Clear(transparentBackground ? SKColors.Transparent : SKColors.White);
        canvas.Scale(dpi / 72f);
        RenderPage(canvas, page, typefaces, textRenderer, imageDiagnostics);
        canvas.Flush();
        return surface.Snapshot();
    }

    private static void AddNamedDestinations(SKCanvas canvas, PdfContentPage page)
    {
        foreach (var destination in PdfAnnotationPlanner.BuildNamedDestinations(page))
        {
            using var name = SkiaPdfDestinationEncoding.CreateData(destination.Name);
            canvas.DrawNamedDestinationAnnotation(
                new SKPoint((float)destination.X, (float)destination.Y),
                name);
        }
    }

    private static void AddLinkAnnotations(SKCanvas canvas, PdfContentPage page)
    {
        foreach (var link in PdfAnnotationPlanner.BuildLinkAnnotations(page))
        {
            var rect = new SKRect((float)link.Left, (float)link.Top, (float)link.Right, (float)link.Bottom);
            if (!string.IsNullOrEmpty(link.Uri))
            {
                using var annotation = canvas.DrawUrlAnnotation(rect, PdfLinkTargetEncoding.EncodeExternalUri(link.Uri));
            }
            else
            {
                using var name = SkiaPdfDestinationEncoding.CreateData(link.DestinationName!);
                canvas.DrawLinkDestinationAnnotation(rect, name);
            }
        }
    }

    private static SKDocumentPdfMetadata BuildMetadata(PdfDocumentProperties? properties)
    {
        var metadata = new SKDocumentPdfMetadata();
        if (properties is null)
            return metadata;

        if (!string.IsNullOrWhiteSpace(properties.Title))
            metadata.Title = properties.Title;
        if (!string.IsNullOrWhiteSpace(properties.Author))
            metadata.Author = properties.Author;
        if (!string.IsNullOrWhiteSpace(properties.Subject))
            metadata.Subject = properties.Subject;
        if (!string.IsNullOrWhiteSpace(properties.Keywords))
            metadata.Keywords = properties.Keywords;
        if (!string.IsNullOrWhiteSpace(properties.Creator))
            metadata.Creator = properties.Creator;
        return metadata;
    }

    private static void RenderPage(
        SKCanvas canvas,
        PdfContentPage page,
        PdfTypefaceSet typefaces,
        FallbackTextRenderer textRenderer,
        ICollection<string>? imageDiagnostics = null,
        bool selectableTextOnly = false)
    {
        var pageHeight = (float)page.HeightPoints;
        using var fillPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        using var strokePaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke };
        using var textPaint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };

        foreach (var op in page.Ops)
            RenderDrawOp(canvas, op, pageHeight, typefaces, fillPaint, strokePaint, textPaint, textRenderer,
                imageDiagnostics: imageDiagnostics, selectableTextOnly: selectableTextOnly);
    }

    private static void RenderDrawOp(
        SKCanvas canvas,
        PdfDrawOp op,
        float pageHeight,
        PdfTypefaceSet typefaces,
        SKPaint fillPaint,
        SKPaint strokePaint,
        SKPaint textPaint,
        FallbackTextRenderer textRenderer,
        PdfColor? colorOverride = null,
        ICollection<string>? imageDiagnostics = null,
        bool selectableTextOnly = false)
    {
        if (selectableTextOnly && op is not (PdfText or PdfRotationGroup or PdfClipGroup or PdfOpacityGroup))
            return;

        switch (op)
        {
            case PdfFillRect fill:
            {
                // PDF y-up rect (x,y = bottom-left) -> Skia y-down rect.
                var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, fill.Y, fill.Height);
                fillPaint.Color = ToSkColor(colorOverride ?? fill.Color);
                canvas.DrawRect(new SKRect((float)fill.X, top, (float)(fill.X + fill.Width), top + (float)fill.Height), fillPaint);
                break;
            }

            case PdfFillRectLinearGradient fill:
            {
                var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, fill.Y, fill.Height);
                fillPaint.Color = ToSkColor(colorOverride ?? fill.FallbackColor);
                if (colorOverride is null)
                    ApplyLinearGradient(fillPaint, fill.Gradient, pageHeight, fill.FallbackColor);
                canvas.DrawRect(new SKRect((float)fill.X, top, (float)(fill.X + fill.Width), top + (float)fill.Height), fillPaint);
                fillPaint.Shader = null;
                break;
            }

            case PdfFillRectPattern fill:
            {
                var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, fill.Y, fill.Height);
                var rect = new SKRect(
                    (float)fill.X,
                    top,
                    (float)(fill.X + fill.Width),
                    top + (float)fill.Height);
                if (colorOverride is { } rectPatternColor)
                {
                    fillPaint.Color = ToSkColor(rectPatternColor);
                    fillPaint.Shader = null;
                    canvas.DrawRect(rect, fillPaint);
                }
                else
                {
                    DrawPattern(canvas, fillPaint, fill.Pattern, () => canvas.DrawRect(rect, fillPaint));
                }
                break;
            }

            case PdfStrokeRect stroke:
            {
                var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, stroke.Y, stroke.Height);
                strokePaint.Color = ToSkColor(colorOverride ?? stroke.Color);
                strokePaint.StrokeWidth = (float)stroke.LineWidth;
                using var strokeDash = CreateDashEffect(stroke.Dash);
                strokePaint.PathEffect = strokeDash;
                canvas.DrawRect(new SKRect((float)stroke.X, top, (float)(stroke.X + stroke.Width), top + (float)stroke.Height), strokePaint);
                strokePaint.PathEffect = null;
                break;
            }

            case PdfStrokeRectLinearGradient stroke:
            {
                var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, stroke.Y, stroke.Height);
                strokePaint.Color = ToSkColor(colorOverride ?? stroke.FallbackColor);
                if (colorOverride is null)
                    ApplyLinearGradient(strokePaint, stroke.Gradient, pageHeight, stroke.FallbackColor);
                strokePaint.StrokeWidth = (float)stroke.LineWidth;
                using var gradientStrokeDash = CreateDashEffect(stroke.Dash);
                strokePaint.PathEffect = gradientStrokeDash;
                canvas.DrawRect(new SKRect((float)stroke.X, top, (float)(stroke.X + stroke.Width), top + (float)stroke.Height), strokePaint);
                strokePaint.PathEffect = null;
                strokePaint.Shader = null;
                break;
            }

            case PdfFillEllipse fillEllipse:
            {
                var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, fillEllipse.Y, fillEllipse.Height);
                fillPaint.Color = ToSkColor(colorOverride ?? fillEllipse.Color);
                canvas.DrawOval(new SKRect(
                    (float)fillEllipse.X,
                    top,
                    (float)(fillEllipse.X + fillEllipse.Width),
                    top + (float)fillEllipse.Height), fillPaint);
                break;
            }

            case PdfFillEllipseLinearGradient fillEllipse:
            {
                var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, fillEllipse.Y, fillEllipse.Height);
                fillPaint.Color = ToSkColor(colorOverride ?? fillEllipse.FallbackColor);
                if (colorOverride is null)
                    ApplyLinearGradient(fillPaint, fillEllipse.Gradient, pageHeight, fillEllipse.FallbackColor);
                canvas.DrawOval(new SKRect(
                    (float)fillEllipse.X,
                    top,
                    (float)(fillEllipse.X + fillEllipse.Width),
                    top + (float)fillEllipse.Height), fillPaint);
                fillPaint.Shader = null;
                break;
            }

            case PdfFillEllipsePattern fillEllipse:
            {
                var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, fillEllipse.Y, fillEllipse.Height);
                var oval = new SKRect(
                    (float)fillEllipse.X,
                    top,
                    (float)(fillEllipse.X + fillEllipse.Width),
                    top + (float)fillEllipse.Height);
                if (colorOverride is { } ellipsePatternColor)
                {
                    fillPaint.Color = ToSkColor(ellipsePatternColor);
                    fillPaint.Shader = null;
                    canvas.DrawOval(oval, fillPaint);
                }
                else
                {
                    DrawPattern(canvas, fillPaint, fillEllipse.Pattern, () => canvas.DrawOval(oval, fillPaint));
                }
                break;
            }

            case PdfStrokeEllipse strokeEllipse:
            {
                var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, strokeEllipse.Y, strokeEllipse.Height);
                strokePaint.Color = ToSkColor(colorOverride ?? strokeEllipse.Color);
                strokePaint.StrokeWidth = (float)strokeEllipse.LineWidth;
                using var ellipseStrokeDash = CreateDashEffect(strokeEllipse.Dash);
                strokePaint.PathEffect = ellipseStrokeDash;
                canvas.DrawOval(new SKRect(
                    (float)strokeEllipse.X,
                    top,
                    (float)(strokeEllipse.X + strokeEllipse.Width),
                    top + (float)strokeEllipse.Height), strokePaint);
                strokePaint.PathEffect = null;
                break;
            }

            case PdfStrokeEllipseLinearGradient strokeEllipse:
            {
                var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, strokeEllipse.Y, strokeEllipse.Height);
                strokePaint.Color = ToSkColor(colorOverride ?? strokeEllipse.FallbackColor);
                if (colorOverride is null)
                    ApplyLinearGradient(strokePaint, strokeEllipse.Gradient, pageHeight, strokeEllipse.FallbackColor);
                strokePaint.StrokeWidth = (float)strokeEllipse.LineWidth;
                using var gradientEllipseStrokeDash = CreateDashEffect(strokeEllipse.Dash);
                strokePaint.PathEffect = gradientEllipseStrokeDash;
                canvas.DrawOval(new SKRect(
                    (float)strokeEllipse.X,
                    top,
                    (float)(strokeEllipse.X + strokeEllipse.Width),
                    top + (float)strokeEllipse.Height), strokePaint);
                strokePaint.PathEffect = null;
                strokePaint.Shader = null;
                break;
            }

            case PdfText text:
            {
                if (string.IsNullOrEmpty(text.Text))
                {
                    if (text.Shaping is not null) throw new InvalidDataException("Shaped text requires Unicode text.");
                    break;
                }

                // PDF text origin is the baseline (y-up). Skia DrawText baseline is y-down.
                var baseline = (float)PdfRenderGeometry.ToCanvasY(pageHeight, text.Y);
                textPaint.Color = ToSkColor(colorOverride ?? text.Color);
                if (selectableTextOnly)
                    textPaint.Color = textPaint.Color.WithAlpha(SkiaRasterPdfWriter.SelectableTextOverlayAlpha);
                if (text.Shaping is { } shaping)
                {
                    var typeface = typefaces.ForShaped(text.FontFamily, text.Face, shaping.FontSha256);
                    DrawShapedText(canvas, text, baseline, typeface, textPaint);
                }
                else
                    textRenderer.DrawText(canvas, text.Text, (float)text.X, baseline,
                        typefaces.For(text.FontFamily, text.Face), (float)text.FontSize, textPaint);
                break;
            }

            case PdfLine line:
            {
                // PDF coordinates are y-up; flip y for Skia's y-down canvas.
                strokePaint.Color = ToSkColor(colorOverride ?? line.Color);
                strokePaint.StrokeWidth = (float)line.LineWidth;
                canvas.DrawLine(
                    (float)line.X1, (float)PdfRenderGeometry.ToCanvasY(pageHeight, line.Y1),
                    (float)line.X2, (float)PdfRenderGeometry.ToCanvasY(pageHeight, line.Y2),
                    strokePaint);
                break;
            }

            case PdfLineLinearGradient line:
            {
                strokePaint.Color = ToSkColor(colorOverride ?? line.FallbackColor);
                if (colorOverride is null)
                    ApplyLinearGradient(strokePaint, line.Gradient, pageHeight, line.FallbackColor);
                strokePaint.StrokeWidth = (float)line.LineWidth;
                canvas.DrawLine(
                    (float)line.X1, (float)PdfRenderGeometry.ToCanvasY(pageHeight, line.Y1),
                    (float)line.X2, (float)PdfRenderGeometry.ToCanvasY(pageHeight, line.Y2),
                    strokePaint);
                strokePaint.Shader = null;
                break;
            }

            case PdfFilledTriangle triangle:
            {
                fillPaint.Color = ToSkColor(colorOverride ?? triangle.Color);
                using var builder = new SKPathBuilder();
                builder.MoveTo((float)triangle.X1, (float)PdfRenderGeometry.ToCanvasY(pageHeight, triangle.Y1));
                builder.LineTo((float)triangle.X2, (float)PdfRenderGeometry.ToCanvasY(pageHeight, triangle.Y2));
                builder.LineTo((float)triangle.X3, (float)PdfRenderGeometry.ToCanvasY(pageHeight, triangle.Y3));
                builder.Close();
                using var path = builder.Detach();
                canvas.DrawPath(path, fillPaint);
                break;
            }

            case PdfPath pdfPath:
            {
                using var skPath = ToSkPath(pdfPath, pageHeight);
                if (pdfPath.FillColor is { } fill)
                {
                    fillPaint.Color = ToSkColor(colorOverride ?? fill);
                    canvas.DrawPath(skPath, fillPaint);
                }

                if (pdfPath.StrokeColor is { } stroke)
                {
                    strokePaint.Color = ToSkColor(colorOverride ?? stroke);
                    strokePaint.StrokeWidth = (float)Math.Max(0.1, pdfPath.StrokeWidth);
                    using var pathStrokeDash = CreateDashEffect(pdfPath.StrokeDash);
                    strokePaint.PathEffect = pathStrokeDash;
                    canvas.DrawPath(skPath, strokePaint);
                    strokePaint.PathEffect = null;
                }

                break;
            }

            case PdfPathPattern pdfPath:
            {
                using var skPath = ToSkPath(pdfPath.Contours, pageHeight);
                if (colorOverride is { } pathPatternColor)
                {
                    fillPaint.Color = ToSkColor(pathPatternColor);
                    fillPaint.Shader = null;
                    canvas.DrawPath(skPath, fillPaint);
                }
                else
                {
                    DrawPattern(canvas, fillPaint, pdfPath.Pattern, () => canvas.DrawPath(skPath, fillPaint));
                }
                if (pdfPath.StrokeColor is { } stroke)
                {
                    strokePaint.Color = ToSkColor(colorOverride ?? stroke);
                    strokePaint.StrokeWidth = (float)Math.Max(0.1, pdfPath.StrokeWidth);
                    using var patternPathStrokeDash = CreateDashEffect(pdfPath.StrokeDash);
                    strokePaint.PathEffect = patternPathStrokeDash;
                    canvas.DrawPath(skPath, strokePaint);
                    strokePaint.PathEffect = null;
                }

                break;
            }

            case PdfPathLinearGradient pdfPath:
            {
                using var skPath = ToSkPath(pdfPath.Contours, pageHeight);
                if (colorOverride is { } pathGradientColor)
                {
                    if (pdfPath.FillGradient is not null || pdfPath.FillFallbackColor is not null)
                    {
                        fillPaint.Color = ToSkColor(pathGradientColor);
                        fillPaint.Shader = null;
                        canvas.DrawPath(skPath, fillPaint);
                    }
                }
                else if (pdfPath.FillGradient is not null || pdfPath.FillFallbackColor is not null)
                {
                    if (pdfPath.FillGradient is { } fillGradient)
                        ApplyLinearGradient(fillPaint, fillGradient, pageHeight, pdfPath.FillFallbackColor);
                    else
                        fillPaint.Color = ToSkColor(pdfPath.FillFallbackColor!.Value);
                    canvas.DrawPath(skPath, fillPaint);
                    fillPaint.Shader = null;
                }

                if (colorOverride is { } pathGradientStrokeColor)
                {
                    if (pdfPath.StrokeGradient is not null || pdfPath.StrokeFallbackColor is not null)
                    {
                        strokePaint.Color = ToSkColor(pathGradientStrokeColor);
                        strokePaint.Shader = null;
                        strokePaint.StrokeWidth = (float)Math.Max(0.1, pdfPath.StrokeWidth);
                        using var overrideGradientPathStrokeDash = CreateDashEffect(pdfPath.StrokeDash);
                        strokePaint.PathEffect = overrideGradientPathStrokeDash;
                        canvas.DrawPath(skPath, strokePaint);
                        strokePaint.PathEffect = null;
                    }
                }
                else if (pdfPath.StrokeGradient is not null || pdfPath.StrokeFallbackColor is not null)
                {
                    if (pdfPath.StrokeGradient is { } strokeGradient)
                        ApplyLinearGradient(strokePaint, strokeGradient, pageHeight, pdfPath.StrokeFallbackColor);
                    else
                        strokePaint.Color = ToSkColor(pdfPath.StrokeFallbackColor!.Value);
                    strokePaint.StrokeWidth = (float)Math.Max(0.1, pdfPath.StrokeWidth);
                    using var gradientPathStrokeDash = CreateDashEffect(pdfPath.StrokeDash);
                    strokePaint.PathEffect = gradientPathStrokeDash;
                    canvas.DrawPath(skPath, strokePaint);
                    strokePaint.PathEffect = null;
                    strokePaint.Shader = null;
                }

                break;
            }

            case PdfRotationGroup group:
            {
                if (group.Ops.Count == 0)
                    break;

                var centerX = (float)group.CenterX;
                var centerY = (float)PdfRenderGeometry.ToCanvasY(pageHeight, group.CenterY);
                canvas.Save();
                canvas.Translate(centerX, centerY);
                canvas.Scale(group.FlipH ? -1 : 1, group.FlipV ? -1 : 1);
                canvas.RotateDegrees((float)group.RotationDegrees);
                canvas.Translate(-centerX, -centerY);
                foreach (var child in group.Ops)
                    RenderDrawOp(canvas, child, pageHeight, typefaces, fillPaint, strokePaint, textPaint, textRenderer,
                        colorOverride, imageDiagnostics, selectableTextOnly);
                canvas.Restore();
                break;
            }

            case PdfClipGroup group:
            {
                if (group.Ops.Count == 0 || group.Width <= 0 || group.Height <= 0)
                    break;

                var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, group.Y, group.Height);
                canvas.Save();
                canvas.ClipRect(new SKRect(
                    (float)group.X,
                    top,
                    (float)(group.X + group.Width),
                    top + (float)group.Height));
                foreach (var child in group.Ops)
                    RenderDrawOp(canvas, child, pageHeight, typefaces, fillPaint, strokePaint, textPaint, textRenderer,
                        colorOverride, imageDiagnostics, selectableTextOnly);
                canvas.Restore();
                break;
            }

            case PdfOpacityGroup group:
            {
                var alpha = ToAlphaByte(group.Opacity);
                if (group.Ops.Count == 0 || (selectableTextOnly && alpha == 0))
                    break;

                using var layerPaint = selectableTextOnly ? null : new SKPaint
                {
                    Color = new SKColor(255, 255, 255, alpha),
                };
                // Keep overlay glyphs as PDF text even where the visible group was composited.
                if (layerPaint is not null)
                    canvas.SaveLayer(layerPaint);
                foreach (var child in group.Ops)
                    RenderDrawOp(canvas, child, pageHeight, typefaces, fillPaint, strokePaint, textPaint, textRenderer,
                        colorOverride, imageDiagnostics, selectableTextOnly);
                if (layerPaint is not null)
                    canvas.Restore();
                break;
            }

            case PdfEffectGroup group:
                RenderEffectGroup(canvas, group, pageHeight, typefaces, fillPaint, strokePaint, textPaint, textRenderer, imageDiagnostics);
                break;

            case PdfImage image:
            {
                if (!PdfRenderGeometry.IsSupportedImageContentType(image.ContentType) || image.ImageBytes.Length == 0)
                    break;

                using var data = SKData.CreateCopy(image.ImageBytes);
                using var skImage = SKImage.FromEncodedData(data);
                if (skImage is null)
                {
                    // Bytes for a nominally-supported content type (PNG/JPEG) that Skia's native
                    // decoder still rejects (corrupt, truncated, or otherwise malformed). Omit the
                    // image from the page rather than failing the whole export -- but surface it
                    // instead of leaving a silent hole, matching PortablePdfWriter's policy.
                    imageDiagnostics?.Add(
                        $"Image at ({FormatNumber(image.X)}, {FormatNumber(image.Y)}) [{image.ContentType}] could " +
                        $"not be decoded and was omitted from the exported document.");
                    break;
                }

                using var transformedImage = ApplyColorEffects(skImage, image.ColorEffects);
                var drawImage = transformedImage ?? skImage;
                var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, image.Y, image.Height);
                var left = (float)image.X;
                var width = (float)image.Width;
                var height = (float)image.Height;
                using var imagePaint = CreateImagePaint(image.Opacity);
                canvas.Save();
                if (Math.Abs(image.RotationDegrees) > 0.001)
                {
                    canvas.Translate(left + width / 2f, top + height / 2f);
                    canvas.RotateDegrees((float)image.RotationDegrees);
                    var localRect = new SKRect(-width / 2f, -height / 2f, width / 2f, height / 2f);
                    ClipImage(canvas, image.ClipKind, localRect);
                    DrawImage(canvas, drawImage, image, localRect, imagePaint);
                }
                else
                {
                    var destRect = new SKRect(left, top, left + width, top + height);
                    ClipImage(canvas, image.ClipKind, destRect);
                    DrawImage(canvas, drawImage, image, destRect, imagePaint);
                }

                canvas.Restore();
                break;
            }
        }
    }

    private static void DrawImage(
        SKCanvas canvas,
        SKImage skImage,
        PdfImage image,
        SKRect destRect,
        SKPaint imagePaint)
    {
        var plan = PdfRenderGeometry.GetImageCropPlan(skImage.Width, skImage.Height, image.SourceCrop);

        // Negative a:srcRect insets outset rather than crop: the bitmap covers only part of the
        // frame and the remainder stays transparent. The clip was already applied to the full frame
        // by the caller, so only the painted rectangle shrinks.
        var target = destRect;
        if (plan.HasDestinationInset)
        {
            target = new SKRect(
                destRect.Left + (float)(plan.DestinationInsetLeft * destRect.Width),
                destRect.Top + (float)(plan.DestinationInsetTop * destRect.Height),
                destRect.Right - (float)(plan.DestinationInsetRight * destRect.Width),
                destRect.Bottom - (float)(plan.DestinationInsetBottom * destRect.Height));
            if (target.Width <= 0 || target.Height <= 0)
                return;
        }

        if (plan.HasSourceCrop)
        {
            canvas.DrawImage(
                skImage,
                SKRect.Create(plan.SourceX, plan.SourceY, plan.SourceWidth, plan.SourceHeight),
                target,
                SKSamplingOptions.Default,
                imagePaint);
        }
        else
            canvas.DrawImage(skImage, target, SKSamplingOptions.Default, imagePaint);
    }

    private static void RenderEffectGroup(
        SKCanvas canvas,
        PdfEffectGroup group,
        float pageHeight,
        PdfTypefaceSet typefaces,
        SKPaint fillPaint,
        SKPaint strokePaint,
        SKPaint textPaint,
        FallbackTextRenderer textRenderer,
        ICollection<string>? imageDiagnostics = null)
    {
        if (group.Ops.Count == 0)
            return;

        var parameters = group.Parameters;
        var opacity = PdfRenderGeometry.NormalizeOpacity(parameters.Opacity);
        switch (group.Kind)
        {
            case PdfEffectKind.Shadow:
                RenderEffectPass(canvas, group.Ops, parameters.Color, opacity,
                    parameters.OffsetX, parameters.OffsetY, parameters.Radius * 0.5,
                    pageHeight, typefaces, fillPaint, strokePaint, textPaint, textRenderer, imageDiagnostics);
                break;
            case PdfEffectKind.Glow:
                RenderEffectPass(canvas, group.Ops, parameters.Color, opacity * 0.72,
                    0, 0, Math.Max(1, parameters.Radius) * 0.5,
                    pageHeight, typefaces, fillPaint, strokePaint, textPaint, textRenderer, imageDiagnostics);
                break;
            case PdfEffectKind.SoftEdge:
                RenderEffectPass(canvas, group.Ops, parameters.Color, opacity * 0.34,
                    0, 0, Math.Max(1, parameters.Radius) * 0.5,
                    pageHeight, typefaces, fillPaint, strokePaint, textPaint, textRenderer, imageDiagnostics);
                break;
            case PdfEffectKind.Reflection:
            {
                canvas.Save();
                var centerX = (float)group.BoundsX + (float)group.BoundsWidth / 2;
                var centerY = (float)(pageHeight - group.BoundsY + parameters.ReflectionGap / 2);
                var axisAngle = (float)(parameters.ReflectionDirectionDegrees - 90);
                canvas.Translate(centerX, centerY);
                canvas.RotateDegrees(axisAngle);
                canvas.Skew(
                    ToSkewFactor(parameters.ReflectionSkewXDegrees),
                    ToSkewFactor(parameters.ReflectionSkewYDegrees));
                canvas.Scale((float)parameters.ReflectionScaleX, (float)parameters.ReflectionScaleY);
                canvas.RotateDegrees(-axisAngle);
                canvas.Translate(-centerX, -centerY);
                using var reflectionFilter = parameters.Radius > 0
                    ? SKImageFilter.CreateBlur((float)parameters.Radius * 0.5f, (float)parameters.Radius * 0.5f)
                    : null;
                using var reflectionLayer = new SKPaint
                {
                    Color = new SKColor(255, 255, 255, ToAlphaByte(opacity)),
                    ImageFilter = reflectionFilter,
                };
                canvas.SaveLayer(reflectionLayer);
                foreach (var op in group.Ops)
                    RenderDrawOp(canvas, op, pageHeight, typefaces, fillPaint, strokePaint, textPaint, textRenderer, parameters.Color, imageDiagnostics);
                ApplyReflectionFade(canvas, group, pageHeight, opacity);
                canvas.Restore();
                canvas.Restore();
                break;
            }
            case PdfEffectKind.Bevel:
                RenderEffectBevel(canvas, group, opacity, pageHeight, typefaces,
                    fillPaint, strokePaint, textPaint, textRenderer, imageDiagnostics);
                break;
        }
    }

    private static void RenderEffectBevel(
        SKCanvas canvas,
        PdfEffectGroup group,
        double opacity,
        float pageHeight,
        PdfTypefaceSet typefaces,
        SKPaint fillPaint,
        SKPaint strokePaint,
        SKPaint textPaint,
        FallbackTextRenderer textRenderer,
        ICollection<string>? imageDiagnostics = null)
    {
        var shadowColor = group.Parameters.SecondaryColor ?? group.Parameters.Color;
        var boundsTop = (float)PdfRenderGeometry.ToCanvasTop(
            pageHeight, group.BoundsY, group.BoundsHeight);
        var bounds = new SKRect(
            (float)group.BoundsX,
            boundsTop,
            (float)(group.BoundsX + group.BoundsWidth),
            boundsTop + (float)group.BoundsHeight);

        foreach (var band in PdfRenderGeometry.GetBevelBands(group))
        {
            using var layerPaint = new SKPaint
            {
                Color = new SKColor(255, 255, 255,
                    ToAlphaByte(opacity * band.OpacityScale)),
            };
            using var builder = new SKPathBuilder();
            builder.MoveTo(
                (float)band.Points[0].X,
                (float)PdfRenderGeometry.ToCanvasY(pageHeight, band.Points[0].Y));
            for (var index = 1; index < band.Points.Count; index++)
            {
                builder.LineTo(
                    (float)band.Points[index].X,
                    (float)PdfRenderGeometry.ToCanvasY(pageHeight, band.Points[index].Y));
            }
            builder.Close();
            using var path = builder.Detach();

            canvas.Save();
            canvas.ClipRect(bounds);
            canvas.ClipPath(path);
            canvas.SaveLayer(layerPaint);
            if (band.OffsetX != 0 || band.OffsetY != 0)
                canvas.Translate((float)band.OffsetX, (float)-band.OffsetY);
            var color = band.IsHighlight ? group.Parameters.Color : shadowColor;
            foreach (var op in group.Ops)
                RenderDrawOp(canvas, op, pageHeight, typefaces, fillPaint, strokePaint,
                    textPaint, textRenderer, color, imageDiagnostics);
            canvas.Restore();
            canvas.Restore();
        }
    }

    private static void RenderEffectPass(
        SKCanvas canvas,
        IReadOnlyList<PdfDrawOp> ops,
        PdfColor? color,
        double opacity,
        double offsetX,
        double offsetY,
        double blurRadius,
        float pageHeight,
        PdfTypefaceSet typefaces,
        SKPaint fillPaint,
        SKPaint strokePaint,
        SKPaint textPaint,
        FallbackTextRenderer textRenderer,
        ICollection<string>? imageDiagnostics = null)
    {
        using var imageFilter = blurRadius > 0
            ? SKImageFilter.CreateBlur((float)blurRadius, (float)blurRadius)
            : null;
        using var layerPaint = new SKPaint
        {
            Color = new SKColor(255, 255, 255, ToAlphaByte(opacity)),
            ImageFilter = imageFilter,
        };
        canvas.SaveLayer(layerPaint);
        canvas.Translate((float)offsetX, (float)-offsetY);
        foreach (var op in ops)
            RenderDrawOp(canvas, op, pageHeight, typefaces, fillPaint, strokePaint, textPaint, textRenderer, color, imageDiagnostics);
        canvas.Restore();
    }

    private static void ApplyReflectionFade(
        SKCanvas canvas,
        PdfEffectGroup group,
        float pageHeight,
        double startOpacity)
    {
        var width = (float)Math.Max(0, group.BoundsWidth);
        var height = (float)Math.Max(0, group.BoundsHeight);
        if (width <= 0 || height <= 0)
            return;

        var start = PdfRenderGeometry.NormalizeOpacity(startOpacity);
        var end = PdfRenderGeometry.NormalizeOpacity(group.Parameters.ReflectionEndOpacity);
        var endMask = start <= 0 ? 0 : Math.Clamp(end / start, 0, 1);
        var top = (float)PdfRenderGeometry.ToCanvasTop(pageHeight, group.BoundsY, group.BoundsHeight);
        var bottom = top + height;
        var center = new SKPoint((float)group.BoundsX + width / 2, top + height / 2);
        var direction = (group.Parameters.ReflectionFadeDirectionDegrees - 90) * Math.PI / 180d;
        var dx = (float)Math.Sin(direction);
        var dy = (float)Math.Cos(direction);
        var halfLength = MathF.Sqrt(width * width + height * height) / 2;
        var axisStart = new SKPoint(center.X + dx * halfLength, center.Y + dy * halfLength);
        var axisEnd = new SKPoint(center.X - dx * halfLength, center.Y - dy * halfLength);
        var startPosition = Math.Clamp(group.Parameters.ReflectionStartPosition, 0, 1);
        var endPosition = Math.Clamp(group.Parameters.ReflectionEndPosition, 0, 1);
        if (endPosition <= startPosition)
        {
            startPosition = 0;
            endPosition = 1;
        }

        var gradientStart = Lerp(axisStart, axisEnd, startPosition);
        var gradientEnd = Lerp(axisStart, axisEnd, endPosition);
        using var shader = SKShader.CreateLinearGradient(
            gradientStart,
            gradientEnd,
            [new SKColor(255, 255, 255, 255), new SKColor(255, 255, 255, ToAlphaByte(endMask))],
            [0, 1],
            SKShaderTileMode.Clamp);
        using var maskPaint = new SKPaint
        {
            Shader = shader,
            BlendMode = SKBlendMode.DstIn,
        };
        canvas.DrawRect(new SKRect((float)group.BoundsX, top, (float)group.BoundsX + width, bottom), maskPaint);
    }

    private static SKPoint Lerp(SKPoint start, SKPoint end, double amount) =>
        new(
            start.X + (end.X - start.X) * (float)amount,
            start.Y + (end.Y - start.Y) * (float)amount);

    internal static float ToSkewFactor(double degrees) =>
        (float)Math.Tan(degrees * Math.PI / 180d);

    internal static SKImage? ApplyColorEffects(SKImage image, PdfImageColorEffects effects)
    {
        if (!effects.HasPixelEffects || image.Width <= 0 || image.Height <= 0)
            return null;

        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        if (!image.ReadPixels(info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0))
            return null;

        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var color = bitmap.GetPixel(x, y);
                var (r, g, b) = PdfImageColorEffectPixels.TransformRgb(color.Red, color.Green, color.Blue, effects);
                bitmap.SetPixel(x, y, new SKColor(r, g, b, color.Alpha));
            }
        }

        return SKImage.FromBitmap(bitmap);
    }

    internal static bool TryGetSourceRect(SKImage image, PdfImageSourceCrop crop, out SKRect sourceRect)
    {
        sourceRect = default;
        if (!PdfRenderGeometry.TryGetImageSourceRect(image.Width, image.Height, crop, out var pdfRect))
            return false;

        sourceRect = SKRect.Create(pdfRect.X, pdfRect.Y, pdfRect.Width, pdfRect.Height);
        return true;
    }

    private static SKPath ToSkPath(PdfPath pdfPath, float pageHeight)
        => ToSkPath(pdfPath.Contours, pageHeight);

    private static SKPath ToSkPath(IReadOnlyList<PdfPathContour> contours, float pageHeight)
    {
        using var path = new SKPathBuilder();
        foreach (var contour in contours)
        {
            path.MoveTo((float)contour.Start.X, (float)PdfRenderGeometry.ToCanvasY(pageHeight, contour.Start.Y));
            foreach (var segment in contour.Segments)
            {
                switch (segment.Kind)
                {
                    case PdfPathSegmentKind.Line:
                        path.LineTo((float)segment.End.X, (float)PdfRenderGeometry.ToCanvasY(pageHeight, segment.End.Y));
                        break;
                    case PdfPathSegmentKind.CubicBezier:
                        path.CubicTo(
                            (float)segment.Control1.X,
                            (float)PdfRenderGeometry.ToCanvasY(pageHeight, segment.Control1.Y),
                            (float)segment.Control2.X,
                            (float)PdfRenderGeometry.ToCanvasY(pageHeight, segment.Control2.Y),
                            (float)segment.End.X,
                            (float)PdfRenderGeometry.ToCanvasY(pageHeight, segment.End.Y));
                        break;
                }
            }

            if (contour.Closed)
                path.Close();
        }

        return path.Detach();
    }

    private static void ApplyLinearGradient(
        SKPaint paint,
        PdfLinearGradient gradient,
        float pageHeight,
        PdfColor? fallbackColor)
    {
        paint.Color = ToSkColor(fallbackColor ?? PdfColor.Black);
        paint.Shader = null;
        if (!PdfRenderGeometry.TryNormalizeGradient(gradient, out var stops) ||
            Math.Abs(gradient.StartX) > float.MaxValue || Math.Abs(gradient.StartY) > float.MaxValue ||
            Math.Abs(gradient.EndX) > float.MaxValue || Math.Abs(gradient.EndY) > float.MaxValue)
        {
            if (fallbackColor is null) throw new InvalidOperationException("A path gradient must be representable or provide a solid fallback.");
            return;
        }

        var colors = stops.Select(stop => ToSkColor(stop.Color)).ToArray();
        var positions = stops.Select(stop => (float)stop.Position).ToArray();
        paint.Shader = SKShader.CreateLinearGradient(
            new SKPoint((float)gradient.StartX, (float)PdfRenderGeometry.ToCanvasY(pageHeight, gradient.StartY)),
            new SKPoint((float)gradient.EndX, (float)PdfRenderGeometry.ToCanvasY(pageHeight, gradient.EndY)),
            colors,
            positions,
            SKShaderTileMode.Clamp);
        if (paint.Shader is null && fallbackColor is null)
            throw new InvalidOperationException("A path gradient must be representable or provide a solid fallback.");
    }

    private static void DrawPattern(SKCanvas canvas, SKPaint paint, PdfPatternFill pattern, Action draw)
    {
        using var bitmap = CreatePatternBitmap(pattern);
        using var shader = SKShader.CreateBitmap(bitmap, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat);
        paint.Shader = shader;
        draw();
        paint.Shader = null;
    }

    private static SKBitmap CreatePatternBitmap(PdfPatternFill pattern)
    {
        var width = Math.Max(1, (int)Math.Round(pattern.TileWidth));
        var height = Math.Max(1, (int)Math.Round(pattern.TileHeight));
        var scaleX = width / pattern.TileWidth;
        var scaleY = height / pattern.TileHeight;
        var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            foreach (var primitive in pattern.Recipe.Primitives)
            {
                var color = primitive.ColorRole == DrawingMlPatternFillColorRole.Foreground
                    ? pattern.Foreground
                    : pattern.Background;
                using var paint = new SKPaint { Color = ToSkColor(color), IsAntialias = true };
                switch (primitive)
                {
                    case DrawingMlPatternFillRectangle rectangle:
                        paint.Style = SKPaintStyle.Fill;
                        canvas.DrawRect(
                            (float)(rectangle.X * pattern.UnitScale * scaleX),
                            (float)(rectangle.Y * pattern.UnitScale * scaleY),
                            (float)(rectangle.Width * pattern.UnitScale * scaleX),
                            (float)(rectangle.Height * pattern.UnitScale * scaleY),
                            paint);
                        break;
                    case DrawingMlPatternFillLine line:
                        paint.Style = SKPaintStyle.Stroke;
                        paint.StrokeWidth = (float)(line.StrokeWidth * pattern.UnitScale * Math.Min(scaleX, scaleY));
                        canvas.DrawLine(
                            (float)(line.Start.X * pattern.UnitScale * scaleX),
                            (float)(line.Start.Y * pattern.UnitScale * scaleY),
                            (float)(line.End.X * pattern.UnitScale * scaleX),
                            (float)(line.End.Y * pattern.UnitScale * scaleY),
                            paint);
                        break;
                    case DrawingMlPatternFillEllipse ellipse:
                        paint.Style = SKPaintStyle.Fill;
                        canvas.DrawOval(
                            new SKRect(
                                (float)((ellipse.CenterX - ellipse.RadiusX) * pattern.UnitScale * scaleX),
                                (float)((ellipse.CenterY - ellipse.RadiusY) * pattern.UnitScale * scaleY),
                                (float)((ellipse.CenterX + ellipse.RadiusX) * pattern.UnitScale * scaleX),
                                (float)((ellipse.CenterY + ellipse.RadiusY) * pattern.UnitScale * scaleY)),
                            paint);
                        break;
                    default:
                        throw new InvalidOperationException($"Unsupported pattern primitive {primitive.GetType().Name}.");
                }
            }
        }

        return bitmap;
    }

    private static SKPathEffect? CreateDashEffect(PdfDashPattern? dash)
    {
        if (dash is null)
            return null;

        if (dash.Segments.Count == 0 || dash.Segments.Any(segment => !double.IsFinite(segment) || segment < 0 || segment > float.MaxValue) ||
            !dash.Segments.Any(segment => segment > 0)) return null;
        // Skia requires an even count; PDF repeats an odd pattern in its entirety.
        var values = dash.Segments.Count % 2 == 0 ? dash.Segments : dash.Segments.Concat(dash.Segments);
        var segments = values.Select(segment => (float)segment).ToArray();
        return SKPathEffect.CreateDash(segments, (float)(double.IsFinite(dash.Phase) && Math.Abs(dash.Phase) <= float.MaxValue ? dash.Phase : 0));
    }

    private static SKPaint CreateImagePaint(double opacity) =>
        new()
        {
            IsAntialias = true,
            Color = new SKColor(255, 255, 255, ToAlphaByte(opacity)),
        };

    private static void ClipImage(SKCanvas canvas, PdfImageClipKind clipKind, SKRect bounds)
    {
        switch (clipKind)
        {
            case PdfImageClipKind.Ellipse:
            {
                using var builder = new SKPathBuilder();
                builder.AddOval(bounds, SKPathDirection.Clockwise);
                using var path = builder.Detach();
                canvas.ClipPath(path, antialias: true);
                break;
            }
            case PdfImageClipKind.RoundedRectangle:
            {
                var radius = (float)PdfRenderGeometry.RoundedClipRadius(bounds.Width, bounds.Height);
                using var roundRect = new SKRoundRect(bounds, radius, radius);
                canvas.ClipRoundRect(roundRect, antialias: true);
                break;
            }
            case PdfImageClipKind.Triangle:
            case PdfImageClipKind.Diamond:
            case PdfImageClipKind.Parallelogram:
            case PdfImageClipKind.Hexagon:
            case PdfImageClipKind.Chevron:
            {
                using var path = CreatePresetClipPath(clipKind, bounds);
                canvas.ClipPath(path, antialias: true);
                break;
            }
        }
    }

    internal static SKPath CreatePresetClipPath(PdfImageClipKind clipKind, SKRect bounds)
    {
        using var path = new SKPathBuilder();
        var pdfPoints = PdfRenderGeometry.GetPresetClipPolygonPoints(
            bounds.Left,
            bounds.Top,
            bounds.Width,
            bounds.Height,
            clipKind);
        if (pdfPoints.Length == 0)
            return path.Detach();

        var canvasYSum = bounds.Top + bounds.Bottom;
        path.MoveTo((float)pdfPoints[0].X, canvasYSum - (float)pdfPoints[0].Y);
        for (var i = 1; i < pdfPoints.Length; i++)
            path.LineTo((float)pdfPoints[i].X, canvasYSum - (float)pdfPoints[i].Y);
        path.Close();
        return path.Detach();
    }

    private static SKColor ToSkColor(PdfColor color) => new(color.R, color.G, color.B);

    internal static byte ToAlphaByte(double opacity) =>
        (byte)Math.Clamp(Math.Round((double.IsFinite(opacity) ? opacity : 1.0) * 255.0), 0, 255);

    private static string FormatNumber(double value) =>
        (Math.Abs(value) < 0.0005 ? 0d : value).ToString("0.###", CultureInfo.InvariantCulture);

    private static void DrawShapedText(SKCanvas canvas, PdfText text, float baseline, SKTypeface typeface, SKPaint paint)
    {
        var shaping = text.Shaping!;
        var clusters = shaping.GetUtf8Clusters(text.Text);
        if (!double.IsFinite(text.FontSize) || text.FontSize <= 0 || !float.IsFinite((float)text.FontSize)
            || !double.IsFinite(text.X) || !float.IsFinite((float)text.X) || !float.IsFinite(baseline))
            throw new InvalidDataException("Shaped text requires a finite origin and positive representable font size.");
        var utf8 = Encoding.UTF8.GetBytes(text.Text);
        using var font = SkiaPdfTextFont.Create(typeface, (float)text.FontSize);
        using var builder = new SKTextBlobBuilder();
        var buffer = builder.AllocatePositionedTextRun(font, shaping.Glyphs.Count, utf8.Length);
        var advance = 0d;
        for (var index = 0; index < shaping.Glyphs.Count; index++)
        {
            var glyph = shaping.Glyphs[index];
            var x = (advance + glyph.OffsetXEm) * text.FontSize;
            var y = -glyph.OffsetYEm * text.FontSize;
            if (glyph.GlyphId >= typeface.GlyphCount || !float.IsFinite((float)x) || !float.IsFinite((float)y)
                || !float.IsFinite((float)text.X + (float)x) || !float.IsFinite(baseline + (float)y))
                throw new InvalidDataException("Shaped glyphs do not fit their exact font or position range.");
            buffer.Glyphs[index] = glyph.GlyphId;
            buffer.Positions[index] = new SKPoint((float)x, (float)y);
            advance += glyph.AdvanceEm;
            if (!double.IsFinite(advance)) throw new InvalidDataException("Shaped glyph advances exceed the supported range.");
        }
        utf8.AsSpan().CopyTo(buffer.Text);
        clusters.AsSpan().CopyTo(buffer.Clusters);
        using var blob = builder.Build();
        canvas.DrawText(blob, (float)text.X, baseline, paint);
    }

    // internal (not private): reused by SkiaRasterPdfWriter to draw the same embedded-font text for
    // raster-page selectable-text overlays, so both Skia PDF backends share one font-resolution path.
    internal sealed class PdfTypefaceSet : IDisposable
    {
        private readonly Dictionary<(string Family, PdfFontFace Face), SKTypeface> _cache = new();
        private readonly List<SKData> _sourceData = [];
        private readonly PdfFontSourceResolver? _fontSource;
        private readonly Dictionary<(string Family, PdfFontFace Face), string> _sourceHashes = [];
        private readonly HashSet<(string Family, PdfFontFace Face)> _shapedSources = [];

        private PdfTypefaceSet(PdfFontSourceResolver? fontSource)
        {
            _fontSource = fontSource;
        }

        public static PdfTypefaceSet Create() => new(null);
        public static PdfTypefaceSet Create(PdfFontSourceResolver? fontSource) => new(fontSource);

        public SKTypeface For(string? fontFamily, PdfFontFace face)
        {
            var family = string.IsNullOrWhiteSpace(fontFamily) ? string.Empty : fontFamily.Trim();
            var key = (family, face);
            if (_cache.TryGetValue(key, out var cached))
                return cached;

            var (weight, slant) = face switch
            {
                PdfFontFace.Bold => (SKFontStyleWeight.Bold, SKFontStyleSlant.Upright),
                PdfFontFace.Italic => (SKFontStyleWeight.Normal, SKFontStyleSlant.Italic),
                PdfFontFace.BoldItalic => (SKFontStyleWeight.Bold, SKFontStyleSlant.Italic),
                _ => (SKFontStyleWeight.Normal, SKFontStyleSlant.Upright),
            };
            // Preserve the caller's exact font source before trying system-family fallback.
            var typeface = FromSource(family, face) ?? SkiaTypefaceResolver.Resolve(family, weight, slant);
            _cache[key] = typeface;
            return typeface;
        }

        public SKTypeface ForShaped(string? fontFamily, PdfFontFace face, string expectedHash)
        {
            var family = fontFamily?.Trim();
            if (string.IsNullOrEmpty(family))
                throw new InvalidDataException("Shaped glyphs require an exact font source key.");
            var key = (family, face);
            if (_cache.TryGetValue(key, out var cached))
            {
                if (_sourceHashes.GetValueOrDefault(key) == expectedHash && _shapedSources.Contains(key)) return cached;
                throw new InvalidDataException("A shaped font source did not match its measured font identity.");
            }
            var typeface = FromSource(family, face, expectedHash)
                ?? throw new InvalidDataException("The exact source for shaped glyphs is unavailable.");
            _cache[key] = typeface;
            return typeface;
        }

        private SKTypeface? FromSource(string family, PdfFontFace face, string? expectedHash = null)
        {
            if (_fontSource is null)
                return null;
            var context = expectedHash is not null
                ? "Could not load the exact font used to draw the measured PDF text."
                : $"Could not load the supplied PDF font '{family}' ({face}).";
            Stream? source;
            try { source = _fontSource(family, face); }
            catch (Exception exception) { throw new InvalidDataException(context, exception); }
            if (source is null)
                return null;

            SKData? data = null;
            SKTypeface? typeface = null;
            try
            {
                using (source)
                {
                    if (!source.CanRead)
                        throw new InvalidDataException("The font source is not readable.");
                    using var bytes = new MemoryStream();
                    source.CopyTo(bytes);
                    var fontBytes = bytes.ToArray();
                    var sourceHash = Convert.ToHexStringLower(SHA256.HashData(fontBytes));
                    if (expectedHash is not null && sourceHash != expectedHash)
                        throw new InvalidDataException("The supplied font bytes do not match the shaped glyph source.");
                    var staticSource = PdfShapedText.IsStaticTrueTypeFont(fontBytes);
                    if (expectedHash is not null && !staticSource)
                        throw new InvalidDataException("Shaped glyphs require a static single-face TrueType font source.");
                    data = SKData.CreateCopy(fontBytes);
                    typeface = SKTypeface.FromData(data);
                    if (typeface is null)
                        throw new InvalidDataException("The supplied data is not a supported single-face font.");
                    var faceMatches = typeface.IsBold == (face is PdfFontFace.Bold or PdfFontFace.BoldItalic)
                        && typeface.IsItalic == (face is PdfFontFace.Italic or PdfFontFace.BoldItalic);
                    if (expectedHash is not null && !faceMatches)
                        throw new InvalidDataException("The supplied font face does not match the shaped glyph face.");
                    _sourceHashes[(family, face)] = sourceHash;
                    if (staticSource && faceMatches) _shapedSources.Add((family, face));
                }
                _sourceData.Add(data);
                return typeface;
            }
            catch (Exception exception)
            {
                typeface?.Dispose();
                data?.Dispose();
                throw new InvalidDataException(context, exception);
            }
        }

        public void Dispose()
        {
            foreach (var typeface in _cache.Values.Distinct())
            {
                if (ReferenceEquals(typeface, SKTypeface.Default))
                    continue;
                typeface.Dispose();
            }
            _cache.Clear();
            _sourceHashes.Clear();
            _shapedSources.Clear();
            foreach (var data in _sourceData)
                data.Dispose();
            _sourceData.Clear();
        }
    }

    /// <summary>
    /// Draws text with per-codepoint font fallback: characters the base typeface cannot render
    /// (e.g. CJK with a Latin default font) are drawn with a system typeface resolved via
    /// <see cref="SKFontManager.MatchCharacter(string, int)"/>. Skia embeds whatever it draws, so
    /// the fallback glyphs are subset into the PDF too. Fallback typefaces are cached by family
    /// and disposed with the renderer.
    /// </summary>
    // internal (not private): reused by SkiaRasterPdfWriter -- see PdfTypefaceSet above.
    internal sealed class FallbackTextRenderer : IDisposable
    {
        private readonly SKFontManager _fontManager = SKFontManager.Default;
        private readonly Dictionary<string, SKTypeface> _fallbackByFamily = new(StringComparer.Ordinal);
        private readonly Dictionary<SKTypeface, SKFont> _glyphLookupFonts = new(ReferenceEqualityComparer.Instance);

        public void DrawText(
            SKCanvas canvas,
            string text,
            float x,
            float baseline,
            SKTypeface baseTypeface,
            float sizePoints,
            SKPaint paint)
        {
            if (string.IsNullOrEmpty(text))
                return;

            var cursorX = x;
            var index = 0;
            while (index < text.Length)
            {
                var runTypeface = ResolveRun(text, index, baseTypeface, out var runEnd);
                var run = text[index..runEnd];
                using var font = SkiaPdfTextFont.Create(runTypeface, sizePoints);
                canvas.DrawText(run, cursorX, baseline, SKTextAlign.Left, font, paint);
                cursorX += font.MeasureText(run);
                index = runEnd;
            }
        }

        internal SKTypeface ResolveRun(string text, int start, SKTypeface baseTypeface, out int end)
        {
            var typeface = Resolve(baseTypeface, CodepointAt(text, start));
            end = start + AdvanceLength(text, start);
            while (end < text.Length && ReferenceEquals(Resolve(baseTypeface, CodepointAt(text, end)), typeface))
                end += AdvanceLength(text, end);
            return typeface;
        }

        private SKTypeface Resolve(SKTypeface baseTypeface, int codepoint)
        {
            if (!_glyphLookupFonts.TryGetValue(baseTypeface, out var lookupFont))
            {
                lookupFont = new SKFont(baseTypeface);
                _glyphLookupFonts[baseTypeface] = lookupFont;
            }

            if (lookupFont.GetGlyph(codepoint) != 0)
                return baseTypeface;

            var match = _fontManager.MatchCharacter(baseTypeface.FamilyName, codepoint);
            if (match is null)
                return baseTypeface;

            if (_fallbackByFamily.TryGetValue(match.FamilyName, out var cached))
            {
                if (!ReferenceEquals(cached, match))
                    match.Dispose();
                return cached;
            }

            _fallbackByFamily[match.FamilyName] = match;
            return match;
        }

        private static int CodepointAt(string text, int index) =>
            char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1])
                ? char.ConvertToUtf32(text[index], text[index + 1])
                : text[index];

        private static int AdvanceLength(string text, int index) =>
            char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1])
                ? 2
                : 1;

        public void Dispose()
        {
            foreach (var font in _glyphLookupFonts.Values)
                font.Dispose();
            _glyphLookupFonts.Clear();
            foreach (var typeface in _fallbackByFamily.Values)
                typeface.Dispose();
            _fallbackByFamily.Clear();
        }
    }
}
