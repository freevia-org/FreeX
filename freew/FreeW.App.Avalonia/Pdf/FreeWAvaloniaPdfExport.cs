using FreeW.App.Avalonia.Editing;
using Free.Shared.AppServices.Printing;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Avalonia.Pdf;

/// <summary>Result of an Avalonia FreeW PDF export: the page count plus the backend used.</summary>
public sealed record FreeWAvaloniaPdfExportResult(
    int PageCount,
    PdfExportBackend Backend,
    IReadOnlyList<string> ImageDiagnostics)
{
    public IReadOnlyList<string> FontDiagnostics { get; init; } = [];
}

/// <summary>
/// FreeW's Avalonia (Linux/macOS) PDF export. It mirrors FreeX's Avalonia routing: build the shared
/// app-agnostic <see cref="PdfContentDocument"/> from the editor layout
/// (<see cref="DocumentView.BuildPdfContent"/>) and prefer the Unicode-capable
/// <see cref="SkiaPdfWriter"/> (auto font embedding); fall back to the dependency-free
/// <see cref="PortablePdfWriter"/> (WinAnsi) when the Skia native asset is missing
/// (headless / no-Skia environments).
/// </summary>
public static class FreeWAvaloniaPdfExport
{
    public static FreeWAvaloniaPdfExportResult Save(DocumentView view, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanWrite)
            throw new ArgumentException("PDF export requires a writable stream.", nameof(stream));

        using var fonts = view.AcquireEmbeddedFontExport();
        using var shapedFonts = new DocumentView.ShapedPdfExportSource(fonts.Open);
        var document = view.BuildPdfContentForSave(shapedFonts);
        return Write(document, stream, fonts, shapedFonts);
    }

    public static FreeWAvaloniaPdfExportResult Save(
        DocumentView view,
        Stream stream,
        PrintSelection selection)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(selection);
        if (!stream.CanWrite)
            throw new ArgumentException("PDF export requires a writable stream.", nameof(stream));

        using var fonts = view.AcquireEmbeddedFontExport();
        using var shapedFonts = new DocumentView.ShapedPdfExportSource(fonts.Open);
        return Write(FreeWFixedLayoutPdfPlanner.Apply(view.BuildPdfContentForSave(shapedFonts), selection),
            stream, fonts, shapedFonts);
    }

    private static FreeWAvaloniaPdfExportResult Write(PdfContentDocument document, Stream stream,
        DocumentView.EmbeddedFontExport fonts, DocumentView.ShapedPdfExportSource shapedFonts)
    {
        // Populated by the shared writer when an embedded picture's bytes cannot be decoded (corrupt
        // or an unrecognized format): that image is silently omitted from the page unless this sink
        // catches the diagnostic, so callers can surface the loss instead of the export looking clean.
        var imageDiagnostics = new List<string>();

        // Keep the editor's selected bundled Calibri fallback in the PDF too. Skia embeds
        // the selected fonts; direct text drawing does not establish complex-script shaping.
        // Missing native Skia assets still use the dependency-free WinAnsi writer.
        var result = PdfBackendFallbackExecutor.Execute(
            stream,
            target => SkiaPdfWriter.Write(document, target, imageDiagnostics, shapedFonts.Open),
            target =>
            {
                imageDiagnostics.Clear();
                var bytes = PortablePdfWriter.WriteToBytes(
                    document,
                    "FreeW portable PDF",
                    imageDiagnostics);
                target.Write(bytes);
                return document.Pages.Count;
            });

        return new FreeWAvaloniaPdfExportResult(result.Result, result.Backend, imageDiagnostics)
        {
            FontDiagnostics = fonts.Diagnostics.Concat(shapedFonts.Diagnostics).Distinct(StringComparer.Ordinal).ToArray(),
        };
    }
}
