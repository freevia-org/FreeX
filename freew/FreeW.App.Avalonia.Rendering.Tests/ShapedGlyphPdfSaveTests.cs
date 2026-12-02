using System.IO;
using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Free.Shared.Pdf;
using Free.Shared.AppServices.Printing;
using Free.Shared.Xps;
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

            SavePaintedEvidence("combining-cluster-painted.png", drawing, 1200);
            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            var bytes = output.ToArray();
            SaveEvidence(bytes);
            using var pdf = PdfDocument.Open(bytes);
            var page = pdf.GetPage(1);
            var letters = page.Letters.ToArray();

            // Read the serialized Unicode channel before the physical glyph oracle. Either a
            // correct ToUnicode mapping or a cluster replacement can preserve the original text.
            var replacements = OutermostReplacements(page.GetMarkedContents()).ToArray();
            foreach (var replacement in replacements) replacement.Letters.Should().NotBeEmpty();
            var selectableText = replacements.Length == 0
                ? page.Text
                : string.Concat(replacements.Select(replacement => replacement.ActualText));
            selectableText.Should().Be(text);
            importedParagraph.PlainText.Should().Be(text);
            DocumentEmbeddedFontTests.FontBytes(document, false).Should().Equal(sourceFont);

            // PdfPig's Letter projection can merge combining marks and hide their secondary font.
            // Inspect every actually shown CID and follow its embedded-program GID mapping instead.
            var encoded = GeneratedPdfGlyphUse.Read(pdf, 1)
                .SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
            encoded.Should().HaveCount(painted.Glyphs.Length);
            encoded.Should().OnlyContain(glyph => glyph.Font.BaseFont.Contains("Carlito-Regular", StringComparison.Ordinal));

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
                encoded[index].Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
                using var embeddedData = SKData.CreateCopy(encoded[index].Font.EmbeddedTrueTypeProgram!);
                using var embeddedFace = SKTypeface.FromData(embeddedData);
                using var embeddedFont = new SKFont(embeddedFace, (float)painted.EmSize);
                using var sourceOutline = font.GetGlyphPath(glyph.GlyphIndex);
                using var savedOutline = embeddedFont.GetGlyphPath(encoded[index].Gid);
                sourceOutline.Should().NotBeNull();
                savedOutline.Should().NotBeNull();
                savedOutline!.ToSvgPathData().Should().Be(sourceOutline!.ToSvgPathData(),
                    "the embedded subset glyph must paint the selected source glyph, even when its GID is renumbered");
                advance += glyph.GlyphAdvance;
            }
            var serialized = Encoding.Latin1.GetString(bytes);
            serialized.Should().Contain("/FontFile2").And.Contain("/ToUnicode").And.NotContain("/Subtype /Image");
        }, CancellationToken.None);

    [Theory]
    [InlineData("wrapped-tracking", false)]
    [InlineData("wrapped-tracking", true)]
    [InlineData("mixed-size-page2", false)]
    [InlineData("mixed-size-page2", true)]
    [InlineData("ligature", false)]
    [InlineData("ligature", true)]
    public Task PublicSavePreservesEveryPaintedRunAcrossLayoutBoundaries(string scenario, bool selection) =>
        Session.Dispatch(() =>
        {
            var document = DocumentEmbeddedFontTests.Document();
            document.Blocks.Clear();
            var paragraph = new Paragraph
            {
                Formatting = ParagraphFormatting.Default with { IndentLeftPt = 31, FirstLineIndentPt = 17 },
            };
            var format = DocumentEmbeddedFontTests.Formatting();
            if (scenario == "wrapped-tracking")
            {
                document.Page.MarginRightPt = 350;
                paragraph.Runs.Add(new Run(string.Concat(Enumerable.Repeat("e\u0301 AVATAR ", 18)),
                    format with { CharacterSpacingPt = 1.25 }));
            }
            else if (scenario == "ligature")
                paragraph.Runs.Add(new Run("office affine e\u0301", format with { Ligatures = LigatureMode.Standard }));
            else
            {
                paragraph.Runs.Add(new Run("e\u0301 LARGE ", format with { FontSizePt = 26 }));
                paragraph.Runs.Add(new Run("e\u0301 small", format with { FontSizePt = 11, Bold = true }));
            }
            document.Blocks.Add(paragraph);
            if (scenario == "mixed-size-page2")
            {
                var second = new Paragraph { Formatting = paragraph.Formatting with { PageBreakBefore = true } };
                second.Runs.Add(new Run("e\u0301 SECOND", format with { FontSizePt = 19 }));
                document.Blocks.Add(second);
            }
            document = DocumentEmbeddedFontTests.Reopen(document);
            using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
            view.LoadDocument(document);
            document.Paragraphs.Should().OnlyContain(paragraph => view.BodyUsesShapedLiteralText(paragraph));
            view.Measure(new Size(816, 4000));
            view.Arrange(new Rect(0, 0, 816, 4000));
            var drawing = new DrawingGroup();
            using (var context = drawing.Open()) view.Render(context);
            var expectedFaces = new[] { false, true }.Select(bold => DocumentEmbeddedFontTests.Hash(
                DocumentEmbeddedFontTests.FontBytes(document, bold))).ToArray();
            var painted = PaintedClusters(drawing, Matrix.Identity).Where(run => run.Text.Length > 0
                && expectedFaces.Contains(DocumentEmbeddedFontTests.FontHash(run.Typeface))
                && document.Paragraphs.Any(paragraph => paragraph.PlainText.Contains(run.Text, StringComparison.Ordinal))).ToArray();
            painted.Should().NotBeEmpty();
            var paper = PaintedPaper(drawing, Matrix.Identity).Where(rectangle =>
                Math.Abs(rectangle.Width - document.Page.WidthPt * DipPerPoint) < 0.001
                && Math.Abs(rectangle.Height - document.Page.HeightPt * DipPerPoint) < 0.001).ToArray();
            SavePaintedEvidence($"matrix-{scenario}-{selection}-painted.png", drawing, 2500);
            var original = view.BuildPdfContent();
            var overlays = Flatten(original.Pages[0].Ops).OfType<PdfText>()
                .ToDictionary(text => text, _ => new XpsGlyphRun(new XpsFontResource(
                    "Resources/Fonts/Carlito-Regular.ttf", DocumentEmbeddedFontTests.FontBytes(document, false))));
            using var fonts = view.AcquireEmbeddedFontExport();
            using var captured = new DocumentView.ShapedPdfExportSource(fonts.Open);
            var measured = view.BuildPdfContentForSave(captured);
            var spans = measured.Pages.SelectMany((page, index) => Flatten(page.Ops).OfType<PdfText>()
                .Where(text => text.Shaping is not null).Select(text => (Page: index, Text: text))).ToArray();
            spans.Should().HaveCount(painted.Length);
            if (scenario == "wrapped-tracking")
            {
                painted.Length.Should().BeGreaterThan(2);
                painted.Should().Contain(run => run.Glyphs.Min(glyph => glyph.GlyphCluster) > 0,
                    "wrapped TextLine runs must normalize a nonzero UTF-16 source origin");
            }
            if (scenario == "ligature")
                painted.Sum(run => run.Glyphs.Length).Should().BeLessThan(paragraph.PlainText.Length,
                    "the explicit standard ligature must actually have shaped before testing its PDF");
            if (scenario == "mixed-size-page2")
            {
                measured.Pages.Should().HaveCount(2);
                spans.Select(span => span.Text.FontSize).Distinct().Should().HaveCount(3);
            }
            for (var index = 0; index < spans.Length; index++)
            {
                var span = spans[index];
                var paint = painted[index];
                span.Text.Text.Should().Be(paint.Text);
                span.Text.Shaping!.Glyphs.Select(glyph => glyph.GlyphId)
                    .Should().Equal(paint.Glyphs.Select(glyph => glyph.GlyphIndex));
                span.Text.FontSize.Should().BeApproximately(paint.EmSize / DipPerPoint, 0.00001);
                var origin = paint.Baseline.Transform(paint.Transform);
                span.Text.X.Should().BeApproximately((origin.X - paper[span.Page].X) / DipPerPoint, 0.001);
                span.Text.Y.Should().BeApproximately(document.Page.HeightPt - (origin.Y - paper[span.Page].Y) / DipPerPoint, 0.001);
                for (var glyphIndex = 0; glyphIndex < paint.Glyphs.Length; glyphIndex++)
                {
                    var glyph = paint.Glyphs[glyphIndex];
                    var capturedGlyph = span.Text.Shaping.Glyphs[glyphIndex];
                    capturedGlyph.AdvanceEm.Should().BeApproximately(glyph.GlyphAdvance / paint.EmSize, 0.000001);
                    capturedGlyph.OffsetXEm.Should().BeApproximately(glyph.GlyphOffset.X / paint.EmSize, 0.000001);
                    capturedGlyph.OffsetYEm.Should().BeApproximately(-glyph.GlyphOffset.Y / paint.EmSize, 0.000001);
                }
            }
            using var output = new MemoryStream();
            var report = selection ? FreeWAvaloniaPdfExport.Save(view, output, new PrintSelection())
                : FreeWAvaloniaPdfExport.Save(view, output);
            report.Backend.Should().Be(PdfExportBackend.Skia);
            report.FontDiagnostics.Should().BeEmpty();
            var bytes = output.ToArray();
            SaveEvidence($"matrix-{scenario}-{selection}.pdf", bytes);
            using var pdf = PdfDocument.Open(bytes);
            var selectable = string.Concat(Enumerable.Range(1, pdf.NumberOfPages).Select(number => SelectableText(pdf.GetPage(number))));
            selectable.Should().Be(string.Concat(document.Paragraphs.Select(item => item.PlainText)));
            var encoded = Enumerable.Range(1, pdf.NumberOfPages).SelectMany(number => GeneratedPdfGlyphUse.Read(pdf, number))
                .SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
            var expectedGlyphs = painted.SelectMany(run => run.Glyphs.Select(glyph => (run.Typeface, Glyph: glyph.GlyphIndex))).ToArray();
            encoded.Should().HaveCount(expectedGlyphs.Length);
            for (var index = 0; index < encoded.Length; index++)
            {
                var expected = expectedGlyphs[index];
                expected.Typeface.PlatformTypeface.TryGetStream(out var source).Should().BeTrue();
                using (source)
                using (var sourceData = SKData.Create(source!))
                using (var sourceFace = SKTypeface.FromData(sourceData))
                using (var sourceFont = new SKFont(sourceFace, 16))
                using (var subsetData = SKData.CreateCopy(encoded[index].Font.EmbeddedTrueTypeProgram!))
                using (var subsetFace = SKTypeface.FromData(subsetData))
                using (var subsetFont = new SKFont(subsetFace, 16))
                using (var expectedPath = sourceFont.GetGlyphPath(expected.Glyph))
                using (var actualPath = subsetFont.GetGlyphPath(encoded[index].Gid))
                    actualPath?.ToSvgPathData().Should().Be(expectedPath?.ToSvgPathData());
            }
            // Save-only shaping must not alter ordinary/XPS record keys or caller overlays.
            var after = view.BuildPdfContent();
            after.Pages.SelectMany(page => Flatten(page.Ops)).Should().Equal(original.Pages.SelectMany(page => Flatten(page.Ops)));
            overlays.Keys.Should().OnlyContain(key => Flatten(after.Pages[0].Ops).Contains(key));
            Flatten(after.Pages[0].Ops).OfType<PdfText>().Should().OnlyContain(text => text.Shaping == null);
        }, CancellationToken.None);

    [Theory]
    [InlineData("😀A", false)]
    [InlineData("e\u0301", true)]
    public Task SavedPositionedClustersKeepOriginalUnicodeForSupplementaryAndRepeatedGlyphs(string text, bool repeated) => Session.Dispatch(() =>
    {
        var fontBytes = DocumentEmbeddedFontTests.FontBytes(DocumentEmbeddedFontTests.Document(), false);
        using var sourceData = SKData.CreateCopy(fontBytes);
        using var sourceFace = SKTypeface.FromData(sourceData);
        using var font = new SKFont(sourceFace, 16);
        var glyphs = font.GetGlyphs(repeated ? "éé" : "éA");
        var shaping = new PdfShapedText(DocumentEmbeddedFontTests.Hash(fontBytes),
            [new(glyphs[0], 0, 0.6), new(glyphs[1], repeated ? 0 : 2, 0.6, 0.1, 0.125)]);
        var textOp = new PdfText(30, 50, 16, PdfFontFace.Regular, new(0, 0, 0), text, "exact-font") { Shaping = shaping };
        var content = new PdfContentDocument([new(100, 100, [textOp])]);
        var bytes = SkiaPdfWriter.WriteToBytes(content, null, (_, _) => new MemoryStream(fontBytes, false));
        SaveEvidence(repeated ? "repeated-cluster.pdf" : "supplementary-cluster.pdf", bytes);
        using var pdf = PdfDocument.Open(bytes);
        SelectableText(pdf.GetPage(1)).Should().Be(text,
            "cluster UTF-8 byte offsets must preserve the original scalars without normalization or duplication");
        var encoded = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
        encoded.Should().HaveCount(2);
        for (var index = 0; index < glyphs.Length; index++)
        {
            using var embeddedData = SKData.CreateCopy(encoded[index].Font.EmbeddedTrueTypeProgram!);
            using var embeddedFace = SKTypeface.FromData(embeddedData);
            using var embeddedFont = new SKFont(embeddedFace, 16);
            using var expected = font.GetGlyphPath(glyphs[index]);
            using var actual = embeddedFont.GetGlyphPath(encoded[index].Gid);
            actual!.ToSvgPathData().Should().Be(expected!.ToSvgPathData());
        }
    }, CancellationToken.None);

    private static string SelectableText(Page page)
    {
        var replacements = new Dictionary<Letter, string>(ReferenceEqualityComparer.Instance);
        foreach (var marked in OutermostReplacements(page.GetMarkedContents()))
        {
            var letters = marked.Letters.ToArray();
            letters.Should().NotBeEmpty();
            for (var index = 0; index < letters.Length; index++)
                replacements[letters[index]] = index == 0 ? marked.ActualText! : "";
        }
        return string.Concat(page.Letters.Select(letter => replacements.GetValueOrDefault(letter, letter.Value)));
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> ops)
    {
        foreach (var op in ops)
        {
            if (op is PdfClipGroup clip)
                foreach (var child in Flatten(clip.Ops)) yield return child;
            else if (op is PdfOpacityGroup opacity)
                foreach (var child in Flatten(opacity.Ops)) yield return child;
            else if (op is PdfRotationGroup rotation)
                foreach (var child in Flatten(rotation.Ops)) yield return child;
            else yield return op;
        }
    }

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
            else if (drawing is GeometryDrawing { Brush: ISolidColorBrush brush, Geometry: { } geometry }
                && brush.Color == Colors.White)
                yield return geometry.Bounds.TransformToAABB(transform);
    }

    private static IEnumerable<MarkedContentElement> OutermostReplacements(IEnumerable<MarkedContentElement> elements)
    {
        foreach (var element in elements)
            if (element.ActualText is not null) yield return element;
            else
                foreach (var child in OutermostReplacements(element.Children)) yield return child;
    }

    private static void SavePaintedEvidence(string name, Drawing drawing, int height)
    {
        if (Environment.GetEnvironmentVariable("FREEX_SHAPED_GLYPH_PDF_EVIDENCE") is not { Length: > 0 } directory) return;
        using var bitmap = new RenderTargetBitmap(new PixelSize(816, height), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext()) drawing.Draw(context);
        bitmap.Save(Path.Combine(directory, name));
    }

    private static void SaveEvidence(byte[] pdf) => SaveEvidence("combining-cluster-shipping.pdf", pdf);

    private static void SaveEvidence(string name, byte[] pdf)
    {
        if (Environment.GetEnvironmentVariable("FREEX_SHAPED_GLYPH_PDF_EVIDENCE") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, name), pdf);
    }
}
