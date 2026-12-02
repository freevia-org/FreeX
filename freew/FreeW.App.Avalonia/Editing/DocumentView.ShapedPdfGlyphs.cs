using System.Security.Cryptography;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    /// <summary>One PDF Save owns exact font snapshots; ordinary content/XPS carriers do not use it.</summary>
    internal sealed class ShapedPdfExportSource(PdfFontSourceResolver legacySource) : IDisposable
    {
        private sealed record Binding(string Key, string Hash);
        private readonly Dictionary<(GlyphTypeface, PdfFontFace), Binding?> _bindings = [];
        private readonly Dictionary<(string, PdfFontFace), byte[]> _sources = [];
        private readonly List<string> _diagnostics = [];
        private bool _disposed;
        internal IReadOnlyList<string> Diagnostics => _diagnostics;

        internal bool TryCapture(ShapedTextRun run, PdfFontFace face, out string? key, out PdfShapedText? shaping)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var glyphRun = run.GlyphRun;
            var typeface = glyphRun.GlyphTypeface;
            if (glyphRun.Characters.IsEmpty || glyphRun.GlyphInfos.Count == 0)
            {
                key = null;
                shaping = null;
                return false;
            }
            if (!run.ShapedBuffer.IsLeftToRight)
            {
                key = null;
                shaping = null;
                _diagnostics.Add($"PDF used text fallback for '{typeface.FamilyName}'; this text may look different.");
                return false;
            }
            var lookup = (typeface, face);
            if (!_bindings.TryGetValue(lookup, out var binding))
            {
                binding = CaptureFont(typeface, face);
                _bindings.Add(lookup, binding);
                if (binding is null)
                    _diagnostics.Add($"PDF used text fallback for '{typeface.FamilyName}'; this text may look different.");
            }
            key = binding?.Key;
            shaping = null;
            if (binding is null) return false;
            var em = glyphRun.FontRenderingEmSize;
            if (!double.IsFinite(em) || em <= 0) throw new InvalidDataException("A measured glyph run has no valid em size.");
            var first = glyphRun.Metrics.FirstCluster;
            shaping = new PdfShapedText(binding.Hash, glyphRun.GlyphInfos.Select(glyph => new PdfShapedGlyph(
                glyph.GlyphIndex, glyph.GlyphCluster - first, glyph.GlyphAdvance / em,
                glyph.GlyphOffset.X / em, -glyph.GlyphOffset.Y / em)));
            _ = shaping.GetUtf8Clusters(glyphRun.Characters.Span.ToString());
            return true;
        }

        private Binding? CaptureFont(GlyphTypeface typeface, PdfFontFace face)
        {
            var bold = face is PdfFontFace.Bold or PdfFontFace.BoldItalic;
            var italic = face is PdfFontFace.Italic or PdfFontFace.BoldItalic;
            if (typeface.FontSimulations != FontSimulations.None || typeface.Stretch != FontStretch.Normal
                || typeface.Weight != (bold ? FontWeight.Bold : FontWeight.Normal)
                || typeface.Style != (italic ? FontStyle.Italic : FontStyle.Normal)
                || !typeface.PlatformTypeface.TryGetStream(out var stream)) return null;
            using (stream)
            using (var buffer = new MemoryStream())
            {
                stream.CopyTo(buffer);
                var bytes = buffer.ToArray();
                if (!PdfShapedText.IsStaticTrueTypeFont(bytes)) return null;
                var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                var key = "fonts:freew-shaped-" + hash + "-" + face;
                _sources.TryAdd((key, face), bytes);
                return new Binding(key, hash);
            }
        }

        internal Stream? Open(string? family, PdfFontFace face)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return family is not null && _sources.TryGetValue((family, face), out var bytes)
                ? new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: false)
                : legacySource(family, face);
        }

        public void Dispose()
        {
            _disposed = true;
            _sources.Clear();
            _bindings.Clear();
        }
    }
}
