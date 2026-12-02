using System.IO;
using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class ShapedGlyphPdfSaveTests
{
    private const double DipPerPoint = 4d / 3;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task PublicPdfSavePreservesPaintedCombiningClusterAndOriginalUnicode() =>
        Session.Dispatch(() =>
        {
            const string text = "e\u0301";
            var source = DocumentEmbeddedFontTests.Document();
            source.Blocks.Clear();
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run(text, DocumentEmbeddedFontTests.Formatting()));
            source.Blocks.Add(paragraph);
            var document = DocumentEmbeddedFontTests.Reopen(source);
            var importedParagraph = document.Blocks.OfType<Paragraph>().Should().ContainSingle().Which;
            var sourceFont = DocumentEmbeddedFontTests.FontBytes(document, false).ToArray();

            using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
            view.LoadDocument(document);
            view.BodyUsesShapedLiteralText(importedParagraph).Should().BeTrue();
            view.Measure(new Size(816, 1200));
            view.Arrange(new Rect(0, 0, 816, 1200));
            var drawing = new DrawingGroup();
            using (var context = drawing.Open()) view.Render(context);
            var paper = PaintedPaper(drawing, Matrix.Identity).Should().ContainSingle(rectangle =>
                Math.Abs(rectangle.Width - document.Page.WidthPt * DipPerPoint) < 0.001
                && Math.Abs(rectangle.Height - document.Page.HeightPt * DipPerPoint) < 0.001).Which;
            var pageOrigin = paper.Position;
            var painted = PaintedClusters(drawing, Matrix.Identity)
                .Should().ContainSingle(cluster => cluster.Text == text).Which;
            DocumentEmbeddedFontTests.FontHash(painted.Typeface)
                .Should().Be(DocumentEmbeddedFontTests.Hash(sourceFont));
            painted.Glyphs.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.GlyphIndex != 0);
            painted.Glyphs.Select(glyph => glyph.GlyphCluster).Distinct().Should().ContainSingle();

            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            var bytes = output.ToArray();
            SaveEvidence(bytes);
            using var pdf = PdfDocument.Open(bytes);
            var page = pdf.GetPage(1);
            var letters = page.Letters.ToArray();

            // Compare saved glyphs with what the shipping view actually painted, rather than
            // re-shaping the input or assuming a particular composed glyph ID or font subset ID.
            letters.Should().HaveCount(painted.Glyphs.Length);
            letters.Should().OnlyContain(letter => letter.FontName.ToString().Contains("Carlito-Regular", StringComparison.Ordinal));
            using var fontData = SKData.CreateCopy(sourceFont);
            using var typeface = SKTypeface.FromData(fontData);
            typeface.Should().NotBeNull();
            using var font = new SKFont(typeface, (float)painted.EmSize);
            var advance = 0d;
            for (var index = 0; index < painted.Glyphs.Length; index++)
            {
                var glyph = painted.Glyphs[index];
                var point = (painted.Baseline + new Vector(advance + glyph.GlyphOffset.X, glyph.GlyphOffset.Y))
                    .Transform(painted.Transform);
                letters[index].StartBaseLine.X.Should().BeApproximately((point.X - pageOrigin.X) / DipPerPoint, 0.02);
                letters[index].StartBaseLine.Y.Should().BeApproximately(
                    document.Page.HeightPt - (point.Y - pageOrigin.Y) / DipPerPoint, 0.02);
                letters[index].Width.Should().BeApproximately(glyph.GlyphAdvance / DipPerPoint, 0.02);
                using var outline = font.GetGlyphPath(glyph.GlyphIndex);
                outline.Should().NotBeNull();
                var bounds = outline!.Bounds;
                var topLeft = (painted.Baseline + new Vector(advance + glyph.GlyphOffset.X + bounds.Left,
                    glyph.GlyphOffset.Y + bounds.Top)).Transform(painted.Transform);
                var bottomRight = (painted.Baseline + new Vector(advance + glyph.GlyphOffset.X + bounds.Right,
                    glyph.GlyphOffset.Y + bounds.Bottom)).Transform(painted.Transform);
                // This distinguishes the painted accented glyph from an unaccented glyph that
                // happens to share its font and advance; PDF subsetting may renumber the GID.
                letters[index].GlyphRectangle.Left.Should().BeApproximately((topLeft.X - pageOrigin.X) / DipPerPoint, 0.1);
                letters[index].GlyphRectangle.Right.Should().BeApproximately((bottomRight.X - pageOrigin.X) / DipPerPoint, 0.1);
                letters[index].GlyphRectangle.Top.Should().BeApproximately(
                    document.Page.HeightPt - (topLeft.Y - pageOrigin.Y) / DipPerPoint, 0.1);
                letters[index].GlyphRectangle.Bottom.Should().BeApproximately(
                    document.Page.HeightPt - (bottomRight.Y - pageOrigin.Y) / DipPerPoint, 0.1);
                advance += glyph.GlyphAdvance;
            }

            // A correct ToUnicode mapping is sufficient. When a cluster uses ActualText, use its
            // replacement string; do not require one preferred PDF encoding or normalize to NFC.
            var replacements = OutermostReplacements(page.GetMarkedContents()).ToArray();
            foreach (var replacement in replacements) replacement.Letters.Should().NotBeEmpty();
            var selectableText = replacements.Length == 0
                ? page.Text
                : string.Concat(replacements.Select(replacement => replacement.ActualText));
            selectableText.Should().Be(text);
            importedParagraph.PlainText.Should().Be(text);
            DocumentEmbeddedFontTests.FontBytes(document, false).Should().Equal(sourceFont);
            var serialized = Encoding.Latin1.GetString(bytes);
            serialized.Should().Contain("/FontFile2").And.Contain("/ToUnicode").And.NotContain("/Subtype /Image");
        }, CancellationToken.None);

    private sealed record PaintedCluster(
        string Text, GlyphTypeface Typeface, GlyphInfo[] Glyphs, double EmSize, Point Baseline, Matrix Transform);

    private static IEnumerable<PaintedCluster> PaintedClusters(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var drawing in group.Children)
            if (drawing is DrawingGroup nested)
                foreach (var cluster in PaintedClusters(nested, transform)) yield return cluster;
            else if (drawing is GlyphRunDrawing { GlyphRun: { } glyph })
                yield return new(glyph.Characters.Span.ToString(), glyph.GlyphTypeface,
                    glyph.GlyphInfos.ToArray(), glyph.FontRenderingEmSize, glyph.BaselineOrigin, transform);
    }

    private static IEnumerable<Rect> PaintedPaper(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var drawing in group.Children)
            if (drawing is DrawingGroup nested)
                foreach (var rectangle in PaintedPaper(nested, transform)) yield return rectangle;
            else if (drawing is GeometryDrawing { Brush: ISolidColorBrush brush, Geometry: RectangleGeometry rectangle }
                && brush.Color == Colors.White)
                yield return rectangle.Rect.TransformToAABB((rectangle.Transform?.Value ?? Matrix.Identity) * transform);
    }

    private static IEnumerable<MarkedContentElement> OutermostReplacements(IEnumerable<MarkedContentElement> elements)
    {
        foreach (var element in elements)
            if (element.ActualText is not null) yield return element;
            else
                foreach (var child in OutermostReplacements(element.Children)) yield return child;
    }

    private static void SaveEvidence(byte[] pdf)
    {
        if (Environment.GetEnvironmentVariable("FREEX_SHAPED_GLYPH_PDF_EVIDENCE") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, "combining-cluster-shipping.pdf"), pdf);
    }
}
