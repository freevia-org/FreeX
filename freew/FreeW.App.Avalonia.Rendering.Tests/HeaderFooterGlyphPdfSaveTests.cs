using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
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

public sealed class HeaderFooterGlyphPdfSaveTests
{
    private const double DipPerPoint = 4d / 3;
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task HeaderTablePublicSavePreservesPaintedCombiningGlyphAndOriginalUnicode() => Session.Dispatch(() =>
    {
        const string text = "e\u0301";
        var source = DocumentEmbeddedFontTests.Document();
        source.Blocks.Clear();
        source.Blocks.Add(new Paragraph());
        var table = Table.Create(1, 1);
        table.AutoFit = AutoFitMode.Fixed;
        table.PreferredWidthPt = 120;
        var paragraph = table.Rows[0].Cells[0].Paragraphs.Single();
        paragraph.Runs.Clear();
        paragraph.Runs.Add(new Run(text, DocumentEmbeddedFontTests.Formatting() with { ColorHex = "#602B80" }));
        source.Header = HeaderFooter.FromOrderedBlocks([table]);
        var document = DocumentEmbeddedFontTests.Reopen(source);
        document.Header.Should().NotBeNull();
        var story = document.Header!;
        story.Table.Should().NotBeNull();
        var importedTable = story.Table!;
        var importedParagraph = importedTable.Rows[0].Cells[0].Paragraphs.Should().ContainSingle().Which;
        importedParagraph.PlainText.Should().Be(text);
        var originalFont = DocumentEmbeddedFontTests.FontBytes(document, false).ToArray();
        var originalRun = importedParagraph.Runs.Should().ContainSingle().Which;
        var originalWrapper = originalRun.Control;

        using var view = new DocumentView { ViewMode = DocumentViewMode.PrintLayout };
        view.LoadDocument(document);
        view.HeaderFooterUsesSharedLiteralLayout(importedParagraph).Should().BeTrue();
        view.Measure(new Size(816, 1200));
        view.Arrange(new Rect(0, 0, 816, 1200));
        var drawing = new DrawingGroup();
        using (var context = drawing.Open()) view.Render(context);
        var nodes = Drawings(drawing, Matrix.Identity).ToArray();
        var paper = nodes.Where(node => node.Drawing is GeometryDrawing
            { Brush: ISolidColorBrush { Color: var color }, Geometry: { } } && color == Colors.White)
            .Select(node => ((GeometryDrawing)node.Drawing).Geometry!.Bounds.TransformToAABB(node.Transform))
            .Should().ContainSingle(rectangle =>
                Math.Abs(rectangle.Width - document.Page.WidthPt * DipPerPoint) < 0.001
                && Math.Abs(rectangle.Height - document.Page.HeightPt * DipPerPoint) < 0.001).Which;
        var painted = nodes.Where(node => node.Drawing is GlyphRunDrawing { GlyphRun: { } glyph }
            && glyph.Characters.Span.ToString() == text).Should().ContainSingle().Which;
        var run = ((GlyphRunDrawing)painted.Drawing).GlyphRun!;
        var infos = run.GlyphInfos.ToArray();
        var selectedHash = DocumentEmbeddedFontTests.FontHash(run.GlyphTypeface);
        selectedHash.Should().Be(DocumentEmbeddedFontTests.Hash(originalFont));
        infos.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.GlyphIndex != 0);
        infos.Select(glyph => glyph.GlyphCluster).Distinct().Should().ContainSingle();
        var paintedBaseline = run.BaselineOrigin.Transform(painted.Transform);
        SavePaintedEvidence(drawing);
        SaveEvidence("painted-glyphs.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            text, selectedHash, emSizeDip = run.FontRenderingEmSize,
            baseline = new { paintedBaseline.X, paintedBaseline.Y },
            paperOrigin = new { paper.X, paper.Y },
            glyphs = infos.Select(glyph => new { glyph.GlyphIndex, glyph.GlyphCluster, glyph.GlyphAdvance, glyph.GlyphOffset }).ToArray(),
        }));

        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        var bytes = output.ToArray();
        SaveEvidence("header-table-shipping.pdf", bytes);
        using var pdf = PdfDocument.Open(bytes);
        pdf.NumberOfPages.Should().Be(1);
        var page = pdf.GetPage(1);
        SelectableText(page).Should().Be(text);
        importedParagraph.PlainText.Should().Be(text);
        importedParagraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(originalRun);
        originalRun.Control.Should().BeSameAs(originalWrapper);
        DocumentEmbeddedFontTests.FontBytes(document, false).Should().Equal(originalFont);

        // The Letter projection can hide a combining mark's secondary font. Its first baseline
        // remains useful for an origin check; physical identity comes from actual encoded CIDs.
        var firstLetter = page.Letters.Should().NotBeEmpty().And.Subject.First();
        firstLetter.StartBaseLine.X.Should().BeApproximately((paintedBaseline.X - paper.X) / DipPerPoint, 0.02);
        firstLetter.StartBaseLine.Y.Should().BeApproximately(
            document.Page.HeightPt - (paintedBaseline.Y - paper.Y) / DipPerPoint, 0.02);
        var encoded = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(item => item.EmbeddedProgramGids.Select(gid => (item.Font, Gid: gid))).ToArray();
        encoded.Should().NotBeEmpty();
        using var sourceData = SKData.CreateCopy(originalFont);
        using var sourceFace = SKTypeface.FromData(sourceData);
        using var sourceFont = new SKFont(sourceFace, (float)run.FontRenderingEmSize);
        var expectedOutlines = infos.Select(glyph => Outline(sourceFont, glyph.GlyphIndex)).ToArray();
        var actualOutlines = encoded.Select(item =>
        {
            item.Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
            using var data = SKData.CreateCopy(item.Font.EmbeddedTrueTypeProgram!);
            using var face = SKTypeface.FromData(data);
            using var font = new SKFont(face, (float)run.FontRenderingEmSize);
            return Outline(font, item.Gid);
        }).ToArray();
        SaveEvidence("saved-glyphs.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            expectedOutlines, actualOutlines,
            encoded = encoded.Select(item => new { item.Font.ResourceName, item.Font.BaseFont, item.Gid }).ToArray(),
        }));
        actualOutlines.Should().Equal(expectedOutlines,
            "every actually shown saved glyph must be the same source-font outline painted by the shipping header table");
    }, CancellationToken.None);

    private static string Outline(SKFont font, ushort glyph)
    {
        using var path = font.GetGlyphPath(glyph);
        path.Should().NotBeNull();
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path!.ToSvgPathData())));
    }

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

    private static IEnumerable<MarkedContentElement> OutermostReplacements(IEnumerable<MarkedContentElement> elements)
    {
        foreach (var element in elements)
            if (element.ActualText is not null) yield return element;
            else
                foreach (var child in OutermostReplacements(element.Children)) yield return child;
    }

    private static IEnumerable<(Drawing Drawing, Matrix Transform)> Drawings(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested)
                foreach (var item in Drawings(nested, transform)) yield return item;
            else yield return (child, transform);
    }

    private static void SaveEvidence(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("FREEX_HF_GLYPH_PDF_EVIDENCE") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, name), bytes);
    }

    private static void SavePaintedEvidence(Drawing drawing)
    {
        if (Environment.GetEnvironmentVariable("FREEX_HF_GLYPH_PDF_EVIDENCE") is not { Length: > 0 } directory) return;
        using var bitmap = new RenderTargetBitmap(new PixelSize(816, 1200), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext()) drawing.Draw(context);
        bitmap.Save(Path.Combine(directory, "header-table-painted.png"));
    }
}
