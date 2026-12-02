using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView : IDisposable
{
    private DocumentEmbeddedFontScope? _embeddedFonts;

    /// <summary>Embedded font fallbacks encountered while laying out or exporting this document.</summary>
    public IReadOnlyList<string> EmbeddedFontDiagnostics => _embeddedFonts?.Diagnostics ?? [];

    private DocumentEmbeddedFontScope? EmbeddedFonts => _embeddedFonts ??=
        _doc.EmbeddedFonts.Count == 0 ? null : new DocumentEmbeddedFontScope(_doc.EmbeddedFonts);

    private FontFamily ResolveDocumentFontFamily(string? family, bool bold = false, bool italic = false) =>
        EmbeddedFonts?.Resolve(family, DocumentEmbeddedFontScope.Face(bold, italic))
        ?? DocumentFontFamilyResolver.Resolve(family);

    // Called at the existing model-notification boundaries. Direct edits of the mutable model's
    // font list/arrays must use the same InvalidateAfterExternalMutation/RefreshFromSharedDocument
    // contract as other layout inputs. The scope snapshots bytes, so an active export is unaffected.
    private void RefreshEmbeddedFonts()
    {
        if (_embeddedFonts is not null && !_embeddedFonts.Matches(_doc.EmbeddedFonts))
            ReleaseEmbeddedFonts();
    }

    private void ReleaseEmbeddedFonts()
    {
        ClearBodyTextLines();
        ClearHeaderFooterTableLayout();
        _headerFooterItems.Clear();
        _placed.Clear();
        _laidOutWidth = -1;
        _embeddedFonts?.Dispose();
        _embeddedFonts = null;
    }

    /// <summary>
    /// Releases this view's document-font ownership. Previously returned lazy text and recorded
    /// drawings remain valid; a detached or reused view can resolve its document again on demand.
    /// </summary>
    public void Dispose() => ReleaseEmbeddedFonts();

    private string? PdfFamilyForSelectedGlyphs(string? authored, GlyphTypeface selected) =>
        EmbeddedFonts?.PdfFamily(authored, selected)
        ?? DocumentFontFamilyResolver.PdfFamilyForSelectedGlyphs(authored, selected.FamilyName);

    private string? PdfFontFamilyForFormatting(string text, RunFormatting formatting)
    {
        var scope = EmbeddedFonts;
        if (scope?.Resolve(formatting.FontFamily,
                DocumentEmbeddedFontScope.Face(formatting.Bold, formatting.Italic)) is null)
            return formatting.FontFamily;
        // A family name alone does not identify a font: fallback can select another face. Bind
        // the embedded source only when the actual shaped glyphs all use this exact loaded face.
        using var layout = BuildHeaderFooterLiteralLayout(text, formatting);
        var families = layout.TextLines.SelectMany(line => line.TextRuns).OfType<ShapedTextRun>()
            .Select(run => scope.PdfFamily(formatting.FontFamily, run.ShapedBuffer.GlyphTypeface)).ToArray();
        if (families.Length > 0 && families[0] is { } family && families.All(value => value == family))
            return family;
        scope.Diagnostic($"Embedded font '{formatting.FontFamily}' uses glyph fallback for this text; the existing PDF fallback is retained.");
        return formatting.FontFamily;
    }

    internal EmbeddedFontExport AcquireEmbeddedFontExport() => new(EmbeddedFonts);

    internal sealed class EmbeddedFontExport : IDisposable
    {
        private readonly DocumentEmbeddedFontScope? _scope;
        private readonly IDisposable? _lease;
        internal EmbeddedFontExport(DocumentEmbeddedFontScope? scope)
        {
            _scope = scope;
            _lease = scope?.Retain();
        }
        internal IReadOnlyList<string> Diagnostics => _scope?.Diagnostics ?? [];
        internal Stream? Open(string? family, PdfFontFace face) =>
            _scope?.Open(family, face) ?? FreeWAvaloniaPdfFontSource.Open(family, face);
        public void Dispose() => _lease?.Dispose();
    }
}
