using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using Free.Shared.Xps;
using Free.Shared.AppServices.Printing;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.Core.IO;
using FreeW.Core.Model;
using DrawingGroup = Avalonia.Media.DrawingGroup;

[assembly: AvaloniaTestApplication(typeof(FreeW.App.Avalonia.Rendering.Tests.EmbeddedFontSkiaApp))]
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

namespace FreeW.App.Avalonia.Rendering.Tests;

// GlyphRun caches its rendering backend process-wide. Keep this real-Skia assembly separate
// from the ordinary dummy-headless tests. No OS window or installed font is required.
public sealed class EmbeddedFontSkiaApp : Application
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<EmbeddedFontSkiaApp>()
        .UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class DocumentEmbeddedFontTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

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
            glyphs.All(face => FontHash(face) == Hash(FontBytes(document, bold))).Should().BeTrue();
        }
        finally { view.LoadDocument(TextDocument.CreateEmpty()); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task PublicPdfSaveEmbedsBothDocumentFaces(bool selection) => Run(() =>
    {
        var document = Reopen(Document());
        var view = new DocumentView();
        try
        {
            view.LoadDocument(document);
            view.Measure(new Size(816, 1200));
            using var output = new MemoryStream();
            var report = selection ? FreeWAvaloniaPdfExport.Save(view, output, new PrintSelection())
                : FreeWAvaloniaPdfExport.Save(view, output);
            report.Backend.Should().Be(PdfExportBackend.Skia);
            SaveEvidence(selection ? "embedded-carlito-selection.pdf" : "embedded-carlito.pdf", output.ToArray());
            var pdf = Encoding.Latin1.GetString(output.ToArray());

            (pdf.Contains("Carlito-Regular") && pdf.Contains("Carlito-Bold")).Should().BeTrue();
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

    [Fact]
    public Task ExplicitXpsGlyphOverlaysSurviveUnchangedFontScopeReplacement() => Run(() =>
    {
        var document = Reopen(Document());
        document.Blocks.RemoveAt(1); // The caller supplies one genuine regular face for this control.
        using var view = new DocumentView();
        view.LoadDocument(document);
        var content = view.BuildPdfContent();
        var resource = new XpsFontResource("Resources/Fonts/Carlito-Regular.ttf", FontBytes(document, false));
        var options = new XpsWriterOptions
        {
            GlyphOverlays = content.Pages.SelectMany(page => Flatten(page.Ops)).OfType<PdfText>()
                .ToDictionary(text => text, _ => new XpsGlyphRun(resource) { IsTransparent = false }),
        };
        options.GlyphOverlays.Should().NotBeEmpty();
        view.Dispose(); // The same source bytes acquire a different view-local lookup URI.
        FreeWAvaloniaXpsExport.Analyze(view, options).IsExportable.Should().BeTrue();
        using var output = new MemoryStream();
        FreeWAvaloniaXpsExport.Save(view, output, options);
        SaveEvidence("embedded-carlito-explicit.xps", output.ToArray());
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        zip.Entries.Any(entry => entry.FullName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).Should().BeFalse();
        using var font = zip.GetEntry(resource.PackagePath)!.Open();
        Convert.ToHexStringLower(SHA256.HashData(font)).Should().Be(Hash(FontBytes(document, false)));
        using var page = new StreamReader(zip.Entries.Single(entry => entry.FullName.EndsWith(".fpage", StringComparison.OrdinalIgnoreCase)).Open());
        page.ReadToEnd().Contains("Glyphs", StringComparison.Ordinal).Should().BeTrue();
    });

    [Theory]
    [InlineData("body")]
    [InlineData("table")]
    [InlineData("header")]
    public Task MixedScalarTextRetainsEmbeddedLatinAroundSystemFallback(string surface) => Run(() =>
    {
        const string text = "A漢A";
        var document = Document();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run(text, Formatting()));
        if (surface == "body") document.Blocks.Add(paragraph);
        else if (surface == "table")
        {
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0].Paragraphs.Clear();
            table.Rows[0].Cells[0].Paragraphs.Add(paragraph);
            document.Blocks.Add(table);
        }
        else
        {
            document.Blocks.Add(new Paragraph());
            document.Header = new HeaderFooter();
            document.Header.Paragraphs.Add(paragraph);
        }
        using var view = new DocumentView();
        view.LoadDocument(Reopen(document));
        using var layout = (TextLayout)typeof(DocumentView)
            .GetMethod("BuildHeaderFooterLiteralLayout", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(view, [text, Formatting()])!;
        var runs = layout.TextLines.SelectMany(line => line.TextRuns).OfType<ShapedTextRun>().ToArray();
        var latin = runs.Where(run => run.Text.ToString().Contains('A')).ToArray();
        latin.Should().NotBeEmpty();
        latin.All(run => FontHash(run.ShapedBuffer.GlyphTypeface) == Hash(FontBytes(document, false)))
            .Should().BeTrue();
        var baseFace = Properties(view.Build("A", Formatting())).Typeface.GlyphTypeface;
        baseFace.CharacterToGlyphMap.TryGetGlyph('A', out var glyph).Should().BeTrue();
        baseFace.TryGetHorizontalGlyphAdvance(glyph, out var advance).Should().BeTrue();
        var expectedAdvanceDip = advance * 16d / baseFace.Metrics.DesignEmHeight;
        view.Build("A", Formatting()).WidthIncludingTrailingWhitespace.Should().BeApproximately(expectedAdvanceDip, 0.001);

        var content = view.BuildPdfContent();
        using var output = new MemoryStream();
        FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        SaveEvidence("mixed-" + surface + ".pdf", output.ToArray());
        SaveEvidence("mixed-" + surface + "-glyphs.json", Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new
        {
            surface,
            latinAdvancePt = expectedAdvanceDip * 72 / 96,
            glyphRuns = runs.Select(run => new
            {
                text = run.Text.ToString(), family = run.ShapedBuffer.GlyphTypeface.FamilyName,
                streamSHA256 = FontHash(run.ShapedBuffer.GlyphTypeface),
                glyphs = run.ShapedBuffer.Select(info => new { info.GlyphIndex, info.GlyphAdvance }).ToArray(),
            }).ToArray(),
            hanFallbackAvailable = runs.Where(run => run.Text.ToString().Contains('漢'))
                .SelectMany(run => run.ShapedBuffer).All(info => info.GlyphIndex != 0),
        })));

        // This Latin binding is mandatory even on lean Linux without a Han-capable fallback font.
        // The probe records missing Han glyphs honestly; it never skips the primary-face check.
        var pdf = Encoding.Latin1.GetString(output.ToArray());
        pdf.Contains("Carlito-Regular", StringComparison.Ordinal).Should().BeTrue();
        content.Pages.SelectMany(page => Flatten(page.Ops)).OfType<PdfText>()
            .Where(item => item.Text.Contains('A')).All(item => item.FontFamily?.StartsWith("fonts:", StringComparison.Ordinal) == true)
            .Should().BeTrue();
    });

    [Fact]
    public Task SimultaneousViewsUseDistinctQualifiedCollectionsEvenForTheSameModel() => Run(() =>
    {
        var document = Reopen(Document());
        using var first = new DocumentView();
        using var second = new DocumentView();
        first.LoadDocument(document);
        second.LoadDocument(document);
        var a = Properties(first.Build("one", Formatting())).Typeface;
        var b = Properties(second.Build("two", Formatting())).Typeface;

        a.FontFamily.Key!.Source.Scheme.Should().Be("fonts");
        b.FontFamily.Key!.Source.Should().NotBe(a.FontFamily.Key.Source);
        FontHash(a.GlyphTypeface).Should().Be(Hash(FontBytes(document, false)));
        FontHash(b.GlyphTypeface).Should().Be(Hash(FontBytes(document, false)));
        first.LoadDocument(TextDocument.CreateEmpty());
        FontHash(b.GlyphTypeface).Should().Be(Hash(FontBytes(document, false)));
    });

    [Fact]
    public Task ExportSourceTokensAreStableByteBoundAndRejectTheWrongFace() => Run(() =>
    {
        using var view = new DocumentView();
        view.LoadDocument(Document());
        var text = view.BuildPdfContent().Pages.SelectMany(page => Flatten(page.Ops)).OfType<PdfText>()
            .First(item => item.Face == PdfFontFace.Regular && item.FontFamily?.StartsWith("fonts:", StringComparison.Ordinal) == true);
        var token = text.FontFamily!;
        using var export = view.AcquireEmbeddedFontExport();
        using var regular = export.Open(token, PdfFontFace.Regular);
        using var wrongFace = export.Open(token, PdfFontFace.Bold);
        regular.Should().NotBeNull();
        Convert.ToHexStringLower(SHA256.HashData(regular!)).Should().Be(Hash(FontBytes(view.Document, false)));
        wrongFace.Should().BeNull();
        view.Dispose();
        var reloaded = view.BuildPdfContent().Pages.SelectMany(page => Flatten(page.Ops)).OfType<PdfText>()
            .First(item => item.Face == PdfFontFace.Regular && item.FontFamily?.StartsWith("fonts:", StringComparison.Ordinal) == true);
        reloaded.FontFamily.Should().Be(token);
    });

    [Fact]
    public Task LazyFormattedTextCanFirstResolveAfterDocumentReplacementAndDisposal() => Run(() =>
    {
        using var view = new DocumentView();
        var document = Reopen(Document());
        view.LoadDocument(document);
        var lazy = view.Build("Retained lazy text", Formatting());
        var family = Properties(lazy).Typeface.FontFamily;
        family.Key!.Source.Scheme.Should().Be("fonts");

        view.LoadDocument(TextDocument.CreateEmpty());
        view.Dispose();
        Collect();

        lazy.WidthIncludingTrailingWhitespace.Should().BeGreaterThan(0);
        FontHash(Properties(lazy).Typeface.GlyphTypeface).Should().Be(Hash(FontBytes(document, false)));
        Properties(view.Build("new", Formatting())).Typeface.FontFamily.Key.Should().BeNull();
    });

    [Fact]
    public Task RecordedDrawingReplaysAfterReplacementDisposalAndCollection() => Run(() =>
    {
        var (view, drawing, oldFamily) = RecordDocument();
        using var owner = view;
        var before = Draw(drawing); // Establish that the independently recorded snapshot is valid.
        using (var beforeImage = SkiaSharp.SKBitmap.Decode(before))
            beforeImage.Pixels.Any(pixel => pixel.Alpha > 0 && pixel.Red < 100 && pixel.Green < 100 && pixel.Blue < 100).Should().BeTrue();
        view.LoadDocument(TextDocument.CreateEmpty());
        view.Dispose();
        Collect();
        FontManager.Current.TryGetGlyphTypeface(new Typeface(new FontFamily(oldFamily)), out _).Should().BeFalse();
        var after = Draw(drawing);

        Hash(after).Should().Be(Hash(before));
        // The native renderer has actually painted the retained glyph runs, not merely inspected tags.
        using var image = SkiaSharp.SKBitmap.Decode(after);
        image.Pixels.Any(pixel => pixel.Alpha > 0 && pixel.Red < 100 && pixel.Green < 100 && pixel.Blue < 100).Should().BeTrue();
    });

    [Fact]
    public Task UnreachableViewsModelsScopesAndNativeFontsAreNotRootedByFontManager() => Run(() =>
    {
        var references = DiscardDocument();
        Collect();
        references.All(reference => !reference.IsAlive).Should().BeTrue();
    });

    [Fact]
    public Task MissingStyleFallsBackWithoutExportingRegularBytesAsBold() => Run(() =>
    {
        var document = Document();
        document.EmbeddedFonts[0] = document.EmbeddedFonts[0] with { Bold = null };
        using var view = new DocumentView();
        view.LoadDocument(Reopen(document));
        var regular = Properties(view.Build("regular", Formatting())).Typeface;
        var bold = Properties(view.Build("bold", Formatting(true))).Typeface;

        regular.FontFamily.Key!.Source.Scheme.Should().Be("fonts");
        bold.FontFamily.Key.Should().BeNull();
        using var export = view.AcquireEmbeddedFontExport();
        using var source = export.Open(regular.FontFamily.ToString(), PdfFontFace.Bold);
        source.Should().BeNull();
        view.EmbeddedFontDiagnostics.Any(message => message.Contains("no usable Bold", StringComparison.Ordinal)).Should().BeTrue();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task InvalidOrMislabeledEmbeddedFaceDeclinesWithoutPoisoningOtherFaces(bool mislabeled) => Run(() =>
    {
        var document = Document();
        document.EmbeddedFonts[0] = document.EmbeddedFonts[0] with
        {
            Regular = mislabeled ? document.EmbeddedFonts[0].Bold : [0, 1, 2, 3],
        };
        using var view = new DocumentView();
        view.LoadDocument(Reopen(document));

        Properties(view.Build("regular", Formatting())).Typeface.FontFamily.Key.Should().BeNull();
        var bold = Properties(view.Build("bold", Formatting(true))).Typeface;
        bold.FontFamily.Key!.Source.Scheme.Should().Be("fonts");
        FontHash(bold.GlyphTypeface).Should().Be(Hash(FontBytes(document, true)));
        view.EmbeddedFontDiagnostics.Any(message => message.Contains("was not used", StringComparison.Ordinal)).Should().BeTrue();
    });

    [Fact]
    public Task ExplicitRefreshReplacesFontSnapshotWhileAnExistingExportKeepsItsBytes() => Run(() =>
    {
        var document = Document();
        using var view = new DocumentView();
        view.LoadDocument(document);
        var old = Properties(view.Build("old", Formatting())).Typeface;
        var oldHash = Hash(FontBytes(document, false));
        using var export = view.AcquireEmbeddedFontExport();
        document.EmbeddedFonts[0].Regular![0] ^= 0xff;
        view.InvalidateAfterExternalMutation();

        using var source = export.Open(old.FontFamily.ToString(), PdfFontFace.Regular);
        source.Should().NotBeNull();
        Convert.ToHexStringLower(SHA256.HashData(source!)).Should().Be(oldHash);
        Properties(view.Build("new", Formatting())).Typeface.FontFamily.Key.Should().BeNull();
    });

    [Theory]
    [InlineData(DocumentViewMode.Draft)]
    [InlineData(DocumentViewMode.WebLayout)]
    public Task PrintProjectionExportsWithItsOriginalFontScope(DocumentViewMode mode) => Run(() =>
    {
        using var view = new DocumentView { ViewMode = mode };
        view.LoadDocument(Reopen(Document()));
        using var output = new MemoryStream();
        var report = FreeWAvaloniaPdfExport.Save(view, output);

        report.Backend.Should().Be(PdfExportBackend.Skia);
        report.FontDiagnostics.Should().BeEmpty();
        var pdf = Encoding.Latin1.GetString(output.ToArray());
        (pdf.Contains("Carlito-Regular") && pdf.Contains("Carlito-Bold")).Should().BeTrue();
    });

    [Fact]
    public Task DetachReleasesViewOwnershipAndAllowsExportAndReattach() => Run(() =>
    {
        using var view = new DocumentView();
        view.LoadDocument(Reopen(Document()));
        var window = new Window { Content = view, Width = 900, Height = 800 };
        try
        {
            window.Show();
            var old = Properties(view.Build("before", Formatting())).Typeface.FontFamily;
            window.Content = null;
            var current = Properties(view.Build("detached", Formatting())).Typeface.FontFamily;
            current.Key!.Source.Should().NotBe(old.Key!.Source);
            using var output = new MemoryStream();
            FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
            window.Content = view;
            FontHash(Properties(view.Build("reattached", Formatting())).Typeface.GlyphTypeface)
                .Should().Be(Hash(FontBytes(view.Document, false)));
        }
        finally { window.Close(); }
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] DiscardDocument()
    {
        var document = Document();
        var view = new DocumentView();
        view.LoadDocument(document);
        var text = view.Build("collectable", Formatting());
        var typeface = Properties(text).Typeface.GlyphTypeface;
        using var shaped = (TextLayout)typeof(DocumentView)
            .GetMethod("BuildHeaderFooterLiteralLayout", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(view, ["Shaped e\u0301 office", Formatting()])!;
        shaped.TextLines.SelectMany(line => line.TextRuns).OfType<ShapedTextRun>().Should().NotBeEmpty();
        var shaper = typeface.TextShaperTypeface;
        var hbFont = shaper.GetType().GetProperty("HBFont")!.GetValue(shaper)!;
        var hbFace = shaper.GetType().GetProperty("HBFace")!.GetValue(shaper)!;
        var scope = typeof(DocumentView).GetField("_embeddedFonts", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
        // Do not dispose here: abandoning an unattached model-only view must not root it forever.
        return [new(view), new(document), new(scope), new(typeface), new(typeface.PlatformTypeface), new(shaper), new(hbFont), new(hbFace)];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (DocumentView View, DrawingGroup Drawing, string Family) RecordDocument()
    {
        var view = new DocumentView();
        view.LoadDocument(Document());
        var group = new DrawingGroup();
        // Own the lazy formatted text independently of DocumentView's disposable layout cache.
        // A DrawingGroup stores mutable GlyphRun objects, whereas the compositor clones immutable
        // native references; recording the editor's pooled TextLayout is not a valid snapshot.
        var text = view.Build("Retained office e\u0301 AVATAR", Formatting());
        using (var context = group.Open()) context.DrawText(text, new Point(50, 60));
        return (view, group, Properties(text).Typeface.FontFamily.ToString());
    }

    private static byte[] Draw(Drawing drawing)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(816, 1056), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext()) drawing.Draw(context);
        using var output = new MemoryStream();
        bitmap.Save(output);
        return output.ToArray();
    }

    private static void Collect()
    {
        // Several waves account for finalizable ephemeron values and Skia's native owning wrappers.
        // Production uses reachability ownership, never a timer or an explicit collection request.
        for (var index = 0; index < 8; index++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        GC.Collect();
    }

    private static TextRunProperties Properties(FormattedText text) =>
        ((GenericTextParagraphProperties)typeof(FormattedText)
            .GetField("_defaultParaProps", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(text)!).DefaultTextRunProperties;

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            if (operation is PdfClipGroup clip)
                foreach (var child in Flatten(clip.Ops)) yield return child;
            else if (operation is PdfRotationGroup rotation)
                foreach (var child in Flatten(rotation.Ops)) yield return child;
            else if (operation is PdfOpacityGroup opacity)
                foreach (var child in Flatten(opacity.Ops)) yield return child;
            else yield return operation;
        }
    }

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
