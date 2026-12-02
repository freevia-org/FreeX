using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

// The ordinary test application deliberately uses dummy headless fonts. These cases need the
// actual production Skia font manager and shaper, without creating an OS window or installing fonts.
public sealed class EmbeddedFontSkiaApp : Application
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<EmbeddedFontSkiaApp>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class DocumentEmbeddedFontTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.StartNew(typeof(EmbeddedFontSkiaApp));

    [Theory]
    [InlineData(false, "f6418f708baede9789daef5d458c0f53d2a888af9820e8062934e504fedc6595")]
    [InlineData(true, "bb5d20f79b82599ec72983597437373a80f2d2085fa91fc144fd74e876a594db")]
    public Task ScalarMeasurementUsesTheRecoveredFontAndKeepsAuthoredNames(bool bold, string hash) => Run(() =>
    {
        var document = Reopen(Document());
        var view = new DocumentView();
        try
        {
            view.LoadDocument(document);
            var text = view.Build("AVATAR office 012345", Formatting(bold));
            var properties = (GenericTextParagraphProperties)typeof(FormattedText)
                .GetField("_defaultParaProps", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(text)!;
            var selected = properties.DefaultTextRunProperties.Typeface.GlyphTypeface;

            FontHash(selected).Should().Be(hash);
            selected.FamilyName.Should().Be("Carlito");
            text.WidthIncludingTrailingWhitespace.Should().BeGreaterThan(0);
            document.Paragraphs.SelectMany(p => p.Runs).Should()
                .OnlyContain(run => run.Formatting.FontFamily == "Carlito");
            FontBytes(Reopen(document), bold).Should().Equal(FontBytes(document, bold));
        }
        finally { view.LoadDocument(TextDocument.CreateEmpty()); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SharedShapingUsesTheActualEmbeddedFace(bool bold) => Run(() =>
    {
        var document = Reopen(Document());
        var view = new DocumentView();
        try
        {
            view.LoadDocument(document);
            using var layout = (TextLayout)typeof(DocumentView)
                .GetMethod("BuildHeaderFooterLiteralLayout", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(view, ["office e\u0301 AVATAR", Formatting(bold)])!;
            var glyphs = layout.TextLines.SelectMany(line => line.TextRuns).OfType<ShapedTextRun>()
                .Select(run => run.ShapedBuffer.GlyphTypeface).ToArray();

            glyphs.Should().NotBeEmpty();
            glyphs.Should().OnlyContain(face => FontHash(face) == Hash(FontBytes(document, bold)));
        }
        finally { view.LoadDocument(TextDocument.CreateEmpty()); }
    });

    [Fact]
    public Task PublicPdfSaveEmbedsBothDocumentFaces() => Run(() =>
    {
        var document = Reopen(Document());
        var view = new DocumentView();
        try
        {
            view.LoadDocument(document);
            view.Measure(new Size(816, 1200));
            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            SaveEvidence("embedded-carlito.pdf", output.ToArray());
            var pdf = Encoding.Latin1.GetString(output.ToArray());

            pdf.Should().Contain("Carlito-Regular").And.Contain("Carlito-Bold");
            pdf.Should().Contain("/FontFile2").And.Contain("/ToUnicode");
            pdf.Should().NotContain("/Subtype /Image");
        }
        finally { view.LoadDocument(TextDocument.CreateEmpty()); }
    });

    [Fact]
    public Task PublicXpsRasterFallbackPaintsWithTheSameDocumentFontBytes() => Run(() =>
    {
        var document = Reopen(Document());
        var view = new DocumentView();
        try
        {
            view.LoadDocument(document);
            var content = view.BuildPdfContent();
            // Independent explicit source oracle: actual unmodified OFL faces, not a document
            // resolver hook. The comparison exercises the public XPS adapter's font plumbing.
            var expected = SkiaPdfWriter.RenderPagesToPng(content, 96, (_, face) =>
                new MemoryStream(FontBytes(document, face == PdfFontFace.Bold), writable: false));
            using var output = new MemoryStream();
            FreeWAvaloniaXpsExport.Save(view, output);
            SaveEvidence("embedded-carlito.xps", output.ToArray());
            output.Position = 0;
            using var zip = new ZipArchive(output, ZipArchiveMode.Read);
            var images = zip.Entries.Where(entry => entry.FullName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).ToArray();

            images.Should().HaveCount(expected.Count);
            for (var index = 0; index < images.Length; index++)
            {
                using var image = images[index].Open();
                using var bytes = new MemoryStream();
                image.CopyTo(bytes);
                bytes.ToArray().Should().Equal(expected[index]);
            }
        }
        finally { view.LoadDocument(TextDocument.CreateEmpty()); }
    });

    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
    internal static RunFormatting Formatting(bool bold = false) =>
        RunFormatting.Default with { FontFamily = "Carlito", FontSizePt = 12, Bold = bold };

    internal static TextDocument Document()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        foreach (var bold in new[] { false, true })
        {
            var paragraph = new Paragraph();
            paragraph.Runs.Add(new Run("AVATAR office 012345 e\u0301", Formatting(bold)));
            document.Blocks.Add(paragraph);
        }
        document.EmbeddedFonts.Add(new EmbeddedFont("Carlito", Asset("Regular"), Asset("Bold")));
        return document;
    }

    private static byte[] Asset(string face)
    {
        using var source = AssetLoader.Open(new Uri($"avares://FreeW/Assets/Fonts/Carlito/Carlito-{face}.ttf"));
        using var output = new MemoryStream();
        source.CopyTo(output);
        return output.ToArray();
    }

    internal static TextDocument Reopen(TextDocument document)
    {
        using var bytes = new MemoryStream();
        DocxWriter.Write(document, bytes);
        bytes.Position = 0;
        return DocxReader.Read(bytes);
    }

    internal static byte[] FontBytes(TextDocument document, bool bold) =>
        (bold ? document.EmbeddedFonts.Single().Bold : document.EmbeddedFonts.Single().Regular)!;

    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal static string FontHash(GlyphTypeface face)
    {
        face.PlatformTypeface.TryGetStream(out var source).Should().BeTrue();
        using (source) return Convert.ToHexStringLower(SHA256.HashData(source!));
    }

    private static void SaveEvidence(string name, byte[] bytes)
    {
        if (Environment.GetEnvironmentVariable("FREEX_EMBEDDED_FONT_EVIDENCE") is { Length: > 0 } directory)
            File.WriteAllBytes(Path.Combine(directory, name), bytes);
    }
}
