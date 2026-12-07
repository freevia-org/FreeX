using System.Text;
using Avalonia.Media;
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
        ClearCellTextLayouts();
        ClearHeaderFooterTableLayout();
        ClearNoteTextLayouts();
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
    public void Dispose()
    {
        RetireNativeDocumentBinding();
        ReleaseEmbeddedFonts();
    }

    private string? PdfFamilyForSelectedGlyphs(string? authored, GlyphTypeface selected,
        bool retainUnembeddedName = false)
    {
        var scope = EmbeddedFonts;
        return scope?.PdfFamily(authored, selected)
            ?? (retainUnembeddedName && scope?.ContainsFamily(authored) != true ? authored
                : DocumentFontFamilyResolver.PdfFamilyForSelectedGlyphs(authored, selected.FamilyName));
    }

    private string? PdfFontFamilyForFormatting(string text, RunFormatting formatting)
    {
        var scope = EmbeddedFonts;
        if (scope is null || !scope.ContainsFamily(formatting.FontFamily))
            return formatting.FontFamily;
        var embedded = scope.Resolve(formatting.FontFamily,
            DocumentEmbeddedFontScope.Face(formatting.Bold, formatting.Italic));
        if (embedded is null) return formatting.FontFamily;
        var selected = new Typeface(embedded, formatting.Italic ? FontStyle.Italic : FontStyle.Normal,
            formatting.Bold ? FontWeight.Bold : FontWeight.Normal).GlyphTypeface;
        // Keep the embedded BASE face around missing glyphs. The shared Skia writer has its own
        // per-codepoint fallback; declining the whole source would also replace the supported Latin
        // glyphs and their advances. Already-shaped body spans bind their actual per-run face instead.
        if (text.EnumerateRunes().Any(rune => !selected.CharacterToGlyphMap.TryGetGlyph(rune.Value, out var glyph) || glyph == 0))
            scope.Diagnostic($"Embedded font '{formatting.FontFamily}' needs platform glyph fallback; unavailable glyphs may remain missing.");
        return scope.PdfFamily(formatting.FontFamily, selected) ?? formatting.FontFamily;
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
