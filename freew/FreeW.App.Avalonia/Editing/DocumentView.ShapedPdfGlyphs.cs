using System.Security.Cryptography;
using Avalonia;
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
            if (!run.ShapedBuffer.IsLeftToRight)
            {
                key = null;
                shaping = null;
                ReportFallback(run.GlyphRun.GlyphTypeface.FamilyName);
                return false;
            }
            return TryCapture(run.GlyphRun, face, out key, out shaping);
        }

        internal bool TryCapture(GlyphRun glyphRun, PdfFontFace face, out string? key, out PdfShapedText? shaping)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var typeface = glyphRun.GlyphTypeface;
            if (glyphRun.Characters.IsEmpty || glyphRun.GlyphInfos.Count == 0)
            {
                key = null;
                shaping = null;
                return false;
            }
            if (!glyphRun.IsLeftToRight)
            {
                key = null;
                shaping = null;
                ReportFallback(typeface.FamilyName);
                return false;
            }
            var lookup = (typeface, face);
            if (!_bindings.TryGetValue(lookup, out var binding))
            {
                binding = CaptureFont(typeface, face);
                _bindings.Add(lookup, binding);
                if (binding is null)
                    ReportFallback(typeface.FamilyName);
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

        internal void ReportFallback(string readableFamily) =>
            _diagnostics.Add($"PDF used text fallback for '{readableFamily}'; this text may look different.");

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
    // Record the same public text drawing operation used by the normal painter. Copy before its
    // owning layout is disposed; no DrawingGroup/GlyphRun/platform object escapes into the PDF.
    internal bool TryRecordPdfGlyphText(Action<DrawingContext> draw, int pageIndex, double pageHeightPt,
        ShapedPdfExportSource fonts, out IReadOnlyList<PdfDrawOp> operations, bool allowControlShading = false)
    {
        var recording = new DrawingGroup();
        using (var context = recording.Open()) draw(context);
        var result = new List<PdfDrawOp>();
        var glyphCount = 0;
        if (!Append(recording, Matrix.Identity, result) || glyphCount == 0)
        {
            fonts.ReportFallback("header/footer text");
            operations = [];
            return false;
        }
        operations = result;
        return true;

        bool Append(DrawingGroup group, Matrix parent, List<PdfDrawOp> target)
        {
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            if (transform.M11 != 1 || transform.M22 != 1 || transform.M12 != 0 || transform.M21 != 0
                || group.OpacityMask is not null || group.Effect is not null) return false;
            var children = new List<PdfDrawOp>();
            foreach (var drawing in group.Children)
            {
                if (drawing is DrawingGroup nested)
                {
                    if (!Append(nested, transform, children)) return false;
                }
                else if (drawing is GlyphRunDrawing { GlyphRun: { } glyphRun, Foreground: ISolidColorBrush brush })
                {
                    if (glyphRun.Characters.IsEmpty || glyphRun.GlyphInfos.Count == 0) continue;
                    var face = DocumentEmbeddedFontScope.Face(glyphRun.GlyphTypeface.Weight == FontWeight.Bold,
                        glyphRun.GlyphTypeface.Style == FontStyle.Italic);
                    if (!fonts.TryCapture(glyphRun, face, out var key, out var shaping)) return false;
                    glyphCount++;
                    var baseline = glyphRun.BaselineOrigin.Transform(transform);
                    var color = brush.Color;
                    PdfDrawOp text = new PdfText(
                        (baseline.X - _surfacePlan.RenderedPageLeftDip(pageIndex)) / PxPerPoint,
                        pageHeightPt - (baseline.Y - _surfacePlan.PageTopDip(pageIndex)) / PxPerPoint,
                        glyphRun.FontRenderingEmSize / PxPerPoint, face,
                        new PdfColor(color.R, color.G, color.B), glyphRun.Characters.Span.ToString(), key)
                        { Shaping = shaping };
                    var opacity = brush.Opacity * color.A / 255d;
                    children.Add(opacity == 1 ? text : new PdfOpacityGroup(opacity, [text]));
                }
                else if (drawing is GeometryDrawing geometry)
                {
                    // Preserve the exact editor-control shade omission; authored backgrounds
                    // and decorations must pass the explicit geometry adapter below.
                    if (allowControlShading && geometry.Pen is null
                        && ReferenceEquals(geometry.Brush, ContentControlShadeBrush)) continue;
                    if (!AppendGeometry(geometry, transform, children)) return false;
                }
                else return false;
            }
            IReadOnlyList<PdfDrawOp> grouped = children;
            if (group.ClipGeometry is { } clip)
            {
                if (clip is not RectangleGeometry
                    || clip.Transform is { } clipTransform &&
                    (clipTransform.Value.M11 != 1 || clipTransform.Value.M22 != 1
                        || clipTransform.Value.M12 != 0 || clipTransform.Value.M21 != 0)) return false;
                var bounds = clip.Bounds.TransformToAABB(transform);
                grouped = [new PdfClipGroup(
                    (bounds.X - _surfacePlan.RenderedPageLeftDip(pageIndex)) / PxPerPoint,
                    pageHeightPt - (bounds.Bottom - _surfacePlan.PageTopDip(pageIndex)) / PxPerPoint,
                    bounds.Width / PxPerPoint, bounds.Height / PxPerPoint, grouped)];
            }
            if (group.Opacity != 1) grouped = [new PdfOpacityGroup(group.Opacity, grouped)];
            target.AddRange(grouped);
            return true;
        }

        bool AppendGeometry(GeometryDrawing drawing, Matrix parent, List<PdfDrawOp> target)
        {
            if (drawing.Geometry is not { } geometry) return false;
            var geometryTransform = geometry.Transform?.Value ?? Matrix.Identity;
            if (!Translation(geometryTransform)) return false;
            var transform = geometryTransform * parent;
            if (!Translation(transform)) return false;
            if (geometry is LineGeometry line)
            {
                if (drawing.Brush is not null || drawing.Pen is not { } pen || !SupportedPen(pen)) return false;
                var start = line.StartPoint.Transform(transform);
                var end = line.EndPoint.Transform(transform);
                if (!Finite(start) || !Finite(end)) return false;
                // A zero-length flat-cap line is a native no-op. Validate its pen and
                // transform first, so unsupported dot/cap paint is never silently lost.
                if (start == end) return true;
                Paint(new PdfLine(PdfX(start.X), PdfY(start.Y), PdfX(end.X), PdfY(end.Y),
                    Color(pen.Brush!), pen.Thickness / PxPerPoint), pen.Brush!, target);
                return true;
            }
            if (geometry is not RectangleGeometry { RadiusX: 0, RadiusY: 0 } rectangle) return false;
            var rect = rectangle.Rect;
            if (!double.IsFinite(rect.Width) || !double.IsFinite(rect.Height) || rect.Width <= 0 || rect.Height <= 0
                || drawing.Brush is null && drawing.Pen is null
                || drawing.Brush is not null && !Solid(drawing.Brush)
                || drawing.Pen is { } stroke && (!SupportedPen(stroke) || stroke.LineJoin != PenLineJoin.Miter
                    || !double.IsFinite(stroke.MiterLimit) || stroke.MiterLimit < 2)) return false;
            var topLeft = rect.TopLeft.Transform(transform);
            var bottomRight = rect.BottomRight.Transform(transform);
            if (!Finite(topLeft) || !Finite(bottomRight)) return false;
            // Orthogonal corners retain their full miter with either backend's default
            // when the source limit is at least 2. Other join/limit policies are not represented.
            if (drawing.Brush is { } fill)
                Paint(new PdfFillRect(PdfX(topLeft.X), PdfY(bottomRight.Y), rect.Width / PxPerPoint,
                    rect.Height / PxPerPoint, Color(fill)), fill, target);
            if (drawing.Pen is { } outline)
                Paint(new PdfStrokeRect(PdfX(topLeft.X), PdfY(bottomRight.Y), rect.Width / PxPerPoint,
                    rect.Height / PxPerPoint, Color(outline.Brush!), outline.Thickness / PxPerPoint), outline.Brush!, target);
            return true;
        }

        double PdfX(double x) => (x - _surfacePlan.RenderedPageLeftDip(pageIndex)) / PxPerPoint;
        double PdfY(double y) => pageHeightPt - (y - _surfacePlan.PageTopDip(pageIndex)) / PxPerPoint;
        static bool Translation(Matrix matrix) => matrix.M11 == 1 && matrix.M22 == 1
            && matrix.M12 == 0 && matrix.M21 == 0 && matrix.M13 == 0 && matrix.M23 == 0 && matrix.M33 == 1
            && double.IsFinite(matrix.M31) && double.IsFinite(matrix.M32);
        static bool Finite(Point point) => double.IsFinite(point.X) && double.IsFinite(point.Y);
        static bool Solid(IBrush? brush) => brush is ISolidColorBrush solid
            && double.IsFinite(solid.Opacity) && solid.Opacity is >= 0 and <= 1;
        static bool SupportedPen(IPen pen) => Solid(pen.Brush) && pen.LineCap == PenLineCap.Flat
            && double.IsFinite(pen.Thickness) && pen.Thickness > 0
            && (pen.DashStyle?.Dashes?.Count ?? 0) == 0 && (pen.DashStyle?.Offset ?? 0) == 0;
        static PdfColor Color(IBrush brush)
        {
            var color = ((ISolidColorBrush)brush).Color;
            return new PdfColor(color.R, color.G, color.B);
        }
        static void Paint(PdfDrawOp operation, IBrush brush, List<PdfDrawOp> target)
        {
            var solid = (ISolidColorBrush)brush;
            var opacity = solid.Opacity * solid.Color.A / 255d;
            target.Add(opacity == 1 ? operation : new PdfOpacityGroup(opacity, [operation]));
        }
    }

}
