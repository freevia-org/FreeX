using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using FluentAssertions.Execution;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Word controls M004/M005/M019/M020 establish ASCII appearance, not Carlito/Calibri width parity.
// Glyph IDs/outlines establish appearance independently of GlyphRun.Characters and PDF Unicode.
public sealed class BodyAllCapsRenderingTests
{
    private const string SourceText = "Hello World abc XYZ 09 ()";
    private const string UppercaseText = "HELLO WORLD ABC XYZ 09 ()";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("plain", "Hello World abc XYZ 09 ()", false)]
    [InlineData("direct", "HELLO WORLD ABC XYZ 09 ()", true)]
    [InlineData("inherited", "HELLO WORLD ABC XYZ 09 ()", true)]
    [InlineData("direct-off", "Hello World abc XYZ 09 ()", false)]
    public Task BodyCaseAppearancePreservesLogicalSourceAndPublicPdfGlyphs(
        string kind, string visibleText, bool effectiveCaps) => Session.Dispatch(() =>
    {
        var input = Write(Source(kind));
        AssertPackage(input, kind);
        var document = Read(input);
        var paragraph = document.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
        var run = paragraph.Runs.Should().ContainSingle().Which;
        paragraph.PlainText.Should().Be(SourceText);
        DocumentRunFormattingResolver.Resolve(document, paragraph, run).AllCaps.Should().Be(effectiveCaps);
        DocumentRunFormattingResolver.Resolve(document, paragraph, run).SmallCaps.Should().BeFalse();
        var originalFormatting = run.Formatting;
        var originalFont = DocumentEmbeddedFontTests.FontBytes(document, false);
        var originalFontBytes = originalFont.ToArray();
        var originalStyles = document.Styles.ToDictionary(pair => pair.Key, pair => pair.Value);
        var originalModel = Raw(document);
        using var owner = new OpenDocumentEditingSession(document);
        var saved = owner.GetCommittedState();
        var transitions = new List<DocumentCommittedTransition>();
        using var observe = owner.ObserveCommittedTransitions(transitions.Add, _ => { });
        using var view = new DocumentView();
        view.AttachDocument(owner);
        var window = new Window { Content = view, Width = 900, Height = 800 };
        try
        {
            window.Show();
            Layout(view);
            view.Focus().Should().BeTrue();
            view.FindNext("abc").Should().BeTrue();
            AssertLogicalSelection();
            var painted = Paint.Capture(view.Render);
            painted.Paper.Should().NotBeNull();
            painted.Text.Length.Should().Be(SourceText.Length, "the recorder must cover the entire anonymous source");
            painted.Runs.Should().OnlyContain(item =>
                DocumentEmbeddedFontTests.Hash(item.FontBytes) == DocumentEmbeddedFontTests.Hash(originalFontBytes));
            painted.Runs.SelectMany(item => item.Glyphs).Should().NotBeEmpty()
                .And.OnlyContain(glyph => glyph.GlyphIndex != 0);
            var actual = Paint.PhysicalGlyphs(painted);
            actual.Should().OnlyContain(glyph => glyph.EmSizeDip == 11 * Paint.DipPerPoint
                && double.IsFinite(glyph.XDip) && double.IsFinite(glyph.YDip));
            // These literals are independent of the model toggle and the production case planner.
            var expected = Paint.PhysicalGlyphs(Paint.TypedDefaultReference(painted, visibleText));
            var mixed = Paint.PhysicalGlyphs(Paint.TypedDefaultReference(painted, SourceText));
            var upper = Paint.PhysicalGlyphs(Paint.TypedDefaultReference(painted, UppercaseText));
            mixed.Select(glyph => glyph.OutlineSHA256).Should().NotEqual(upper.Select(glyph => glyph.OutlineSHA256),
                "the embedded physical font must distinguish the two literal case controls");

            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            var pdfBytes = output.ToArray();
            Paint.SaveEvidence("body-allcaps-" + kind + ".pdf", pdfBytes);
            using var pdf = PdfDocument.Open(pdfBytes);
            pdf.NumberOfPages.Should().Be(1);
            var encoded = GeneratedPdfGlyphUse.Read(pdf, 1)
                .SelectMany(item => item.EmbeddedProgramGids.Select(gid => (item.Font, Gid: gid))).ToArray();
            encoded.Should().NotBeEmpty();
            var savedOutlines = encoded.Select(item =>
            {
                item.Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
                return Outline(item.Font.EmbeddedTrueTypeProgram!, item.Gid);
            }).ToArray();
            // Unicode labels are recorded separately; ActualText may legitimately retain logical case.
            Paint.SaveEvidence("body-allcaps-" + kind + ".json", JsonSerializer.SerializeToUtf8Bytes(new
            {
                sourceText = SourceText, expectedVisibleText = visibleText, paintCharacterLabels = painted.Text,
                fontSHA256 = DocumentEmbeddedFontTests.Hash(originalFontBytes), actual, expected, savedOutlines,
                pdfLetters = pdf.GetPage(1).Letters.Select(letter => new
                    { letter.Value, letter.FontName, letter.StartBaseLine.X, letter.StartBaseLine.Y }).ToArray(),
            }));
            pdf.GetPage(1).Letters.Should().NotBeEmpty();
            AssertLogicalSelection();
            AssertUnchanged();
            var freshBytes = Write(document);
            AssertPackage(freshBytes, kind);
            var fresh = Read(freshBytes);
            var freshParagraph = fresh.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
            freshParagraph.PlainText.Should().Be(SourceText);
            DocumentRunFormattingResolver.Resolve(fresh, freshParagraph, freshParagraph.Runs.Single())
                .AllCaps.Should().Be(effectiveCaps);
            AssertUnchanged();
            // Aggregate the two independent visual transports after source/setup assertions have passed.
            using var scope = new AssertionScope();
            actual.Select(glyph => (glyph.FontSHA256, glyph.OutlineSHA256, glyph.EmSizeDip)).Should()
                .Equal(expected.Select(glyph => (glyph.FontSHA256, glyph.OutlineSHA256, glyph.EmSizeDip)),
                    "BODY paint must have the literal Word-observed case even if its character labels stay logical");
            savedOutlines.Should().Equal(expected.Select(glyph => glyph.OutlineSHA256),
                "the public PDF must encode the physical literal-case glyphs, independently of paint labels");
        }
        finally { window.Close(); }

        void AssertLogicalSelection()
        {
            view.SelectedText.Should().Be("abc");
            var selection = view.GetSelectionRichSnapshot();
            selection.Document.Should().BeSameAs(document);
            var range = selection.Ranges.Should().ContainSingle().Which;
            range.Paragraph.Should().BeSameAs(paragraph);
            range.StartOffset.Should().Be(12); range.EndOffset.Should().Be(15);
            double.IsFinite(view.CaretLeft).Should().BeTrue(); double.IsFinite(view.CaretTop).Should().BeTrue();
        }
        void AssertUnchanged()
        {
            document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
            paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
            run.Formatting.Should().BeSameAs(originalFormatting);
            paragraph.PlainText.Should().Be(SourceText); Raw(document).Should().Be(originalModel);
            foreach (var pair in originalStyles) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
            ReferenceEquals(DocumentEmbeddedFontTests.FontBytes(document, false), originalFont).Should().BeTrue();
            DocumentEmbeddedFontTests.FontBytes(document, false).Should().Equal(originalFontBytes);
            owner.GetCommittedState().Should().Be(saved); transitions.Should().BeEmpty();
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
        }
    }, CancellationToken.None);

    private static TextDocument Source(string kind)
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear(); document.Properties.Clear(); document.Styles.Clear();
        var format = DocumentEmbeddedFontTests.Formatting() with
            { FontSizePt = 11, ColorHex = "#602B80", LanguageTag = "en-US" };
        document.DefaultRun = format;
        document.Styles["Normal"] = new DocumentStyle
            { Id = "Normal", Name = "Normal", IsDefault = true, Run = format };
        document.Styles["CaseCaps"] = new DocumentStyle
            { Id = "CaseCaps", Name = "CaseCaps", Type = StyleType.Character, Run = new RunFormatting { AllCaps = true } };
        var paragraph = new Paragraph { StyleId = "Normal" };
        var direct = kind == "direct" ? format with { AllCaps = true }
            : kind == "direct-off" ? format with { ExplicitlyOff = RunToggleOverrides.AllCaps } : format;
        paragraph.Runs.Add(new Run(SourceText, direct)
            { StyleId = kind is "inherited" or "direct-off" ? "CaseCaps" : null });
        document.Blocks.Add(paragraph);
        return document;
    }
    private static void AssertPackage(byte[] bytes, string kind)
    {
        using var stream = new MemoryStream(bytes); using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var body = Xml("word/document.xml").Root!.Element(W + "body")!;
        var paragraph = body.Elements(W + "p").Should().ContainSingle().Which;
        string.Concat(paragraph.Descendants(W + "t").Select(node => node.Value)).Should().Be(SourceText);
        var properties = paragraph.Elements(W + "r").Should().ContainSingle().Which.Element(W + "rPr")!;
        ((string?)properties.Element(W + "rStyle")?.Attribute(W + "val"))
            .Should().Be(kind is "inherited" or "direct-off" ? "CaseCaps" : null);
        var caps = properties.Element(W + "caps");
        if (kind == "direct")
        {
            caps.Should().NotBeNull();
            ((string?)caps!.Attribute(W + "val") ?? "1").Should().BeOneOf("1", "true", "on");
        }
        else if (kind == "direct-off")
        {
            caps.Should().NotBeNull();
            ((string?)caps!.Attribute(W + "val")).Should().BeOneOf("0", "false", "off");
        }
        else caps.Should().BeNull();
        var style = Xml("word/styles.xml").Root!.Elements(W + "style")
            .Single(node => (string?)node.Attribute(W + "styleId") == "CaseCaps");
        ((string?)style.Attribute(W + "type")).Should().Be("character");
        style.Element(W + "rPr")!.Element(W + "caps").Should().NotBeNull();
        XDocument Xml(string path) { using var part = zip.GetEntry(path)!.Open(); return XDocument.Load(part); }
    }
    private static byte[] Write(TextDocument document)
    { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static TextDocument Read(byte[] bytes)
    { using var stream = new MemoryStream(bytes); return DocxReader.Read(stream); }
    private static string Raw(TextDocument document) => JsonSerializer.Serialize(new
        { document.Blocks, document.Styles, document.DefaultRun, document.DefaultParagraph });
    private static void Layout(DocumentView view)
    { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }
    private static string Outline(byte[] bytes, ushort gid)
    {
        using var data = SKData.CreateCopy(bytes); using var face = SKTypeface.FromData(data);
        face.Should().NotBeNull(); using var font = new SKFont(face, 16); using var path = font.GetGlyphPath(gid);
        return path is null ? "no-outline" : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToSvgPathData())));
    }
}
