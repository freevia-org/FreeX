using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using FluentAssertions.Execution;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Documents;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Native blank-document/public-command component controls. No language/font/mark/kerning
// override on the default rows, no system-font installation requirement or Word metric claim.
public sealed class BodyDefaultAllCapsCommandTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Fact]
    public Task UntaggedBlankLiteralControlsEstablishWholePhysicalPaintAndPdfObservation() => Run(() =>
    {
        var lower = Literal("Hello abc", null);
        var upper = Literal("HELLO ABC", null);
        Identity(lower).Select(item => item.Outline).Should().NotEqual(Identity(upper).Select(item => item.Outline));
        lower.Text.Should().Be("Hello abc"); upper.Text.Should().Be("HELLO ABC");
    });

    [Theory]
    [InlineData("optional-client")]
    [InlineData("routed-input")]
    public Task DefaultBlankTypingThenPublicAllCapsToggleKeepsNullLanguageAndHistory(string route) =>
        Run(() => VerifyToggle(route, null, "Hello abc", "HELLO ABC"));

    [Theory]
    [InlineData("en-US", "HELLO I I")]
    [InlineData("tr-TR", "HELLO İ I")]
    public Task ExplicitDocumentLanguageRemainsAuthoritativeAtThePublicToggle(string language, string visible) =>
        Run(() => VerifyToggle("optional-client", language, "Hello i I", visible));

    [Theory]
    [InlineData("fr-FR")]
    [InlineData("")]
    [InlineData(" ")]
    public Task ExplicitUnsupportedOrEmptyLanguageKeepsItsRawValueAndBoundedFallback(string language) =>
        Run(() => VerifyToggle("optional-client", language, "Hello i I", "Hello i I"));

    [Theory]
    [InlineData("en-US", "HELLO I I")]
    [InlineData("tr-TR", "HELLO İ I")]
    public Task InheritedParagraphLanguageRemainsAuthoritativeAtThePublicToggle(string language, string visible) =>
        Run(() => VerifyToggle("optional-client", language, "Hello i I", visible, inheritedLanguage: true));

    [Fact]
    public Task NullLanguageNonAsciiKeepsTheWholeParagraphBoundedFallback() =>
        Run(() => VerifyToggle("optional-client", null, "Hello é", "Hello é"));

    [Fact]
    public Task LoadedUntaggedDocumentRetainsRawLanguageWhilePublicToggleChangesPhysicalCase() => Run(() =>
    {
        var expected = Literal("HELLO ABC", null);
        var source = FreeWNewBlankDocumentFactory.Create();
        source.Paragraphs.Single().Runs.Add(new Run("Hello abc", RunFormatting.Default));
        AssertSerialized(source, null, "Hello abc", caps: false);
        using var encoded = new MemoryStream(); DocxWriter.Write(source, encoded); encoded.Position = 0;
        var loaded = DocxReader.Read(encoded);
        loaded.DefaultRun.LanguageTag.Should().BeNull();
        using var fixture = new Fixture(null, loaded: loaded);
        fixture.Paragraph.Runs.Should().OnlyContain(run => run.Formatting.LanguageTag == null);
        var before = fixture.Owner.GetCommittedState();
        var raw = fixture.Paragraph.Runs.ToArray();
        var initialPaint = Capture(fixture.View, 9); initialPaint.Text.Should().Be("Hello abc");
        PdfOutlines(fixture.View, "loaded-before").Should().Equal(Identity(initialPaint).Select(item => item.Outline));
        fixture.View.SelectAll(); fixture.View.ToggleAllCaps(); Layout(fixture.View);
        var actual = Capture(fixture.View, 9); var saved = PdfOutlines(fixture.View, "loaded-caps");
        AssertSerialized(loaded, null, "Hello abc", caps: true);
        fixture.Paragraph.PlainText.Should().Be("Hello abc"); fixture.Paragraph.MarkFormatting.Should().BeNull();
        fixture.View.SelectedText.Should().Be("Hello abc"); fixture.Transitions.Should().ContainSingle();
        fixture.View.Undo(); Layout(fixture.View);
        fixture.Paragraph.Runs.Should().Equal(raw); fixture.Owner.GetCommittedState().Identity.Should().Be(before.Identity);
        Identity(Capture(fixture.View, 9)).Should().Equal(Identity(initialPaint));
        fixture.View.Redo(); Layout(fixture.View); fixture.Transitions.Should().HaveCount(3);
        fixture.AssertCatalogAndDefaults();
        using var scope = new AssertionScope();
        Identity(actual).Should().Equal(Identity(expected));
        saved.Should().Equal(Identity(expected).Select(item => item.Outline));
        Identity(Capture(fixture.View, 9)).Should().Equal(Identity(expected));
    });

    private static void VerifyToggle(string route, string? language, string text, string expectedText, bool inheritedLanguage = false)
    {
        // Independent source literals exercise the same actual factory and resolved physical face.
        var expected = Literal(expectedText, language, inheritedLanguage);
        using var fixture = new Fixture(language, inheritedLanguage);
        var initial = fixture.Owner.GetCommittedState();
        fixture.Type(route, text);
        fixture.Paragraph.PlainText.Should().Be(text); fixture.Transitions.Should().ContainSingle();
        var typed = fixture.Owner.GetCommittedState();
        var originalRuns = fixture.Paragraph.Runs.ToArray();
        var originalFormats = originalRuns.Select(run => run.Formatting).ToArray();
        var originalLanguageValues = originalFormats.Select(format => format.LanguageTag).ToArray();
        var original = Capture(fixture.View, text.Length);
        original.Text.Should().Be(text);
        PdfOutlines(fixture.View, route + "-before-" + (language ?? "omitted"))
            .Should().Equal(Identity(original).Select(item => item.Outline), "the recorder and public PDF must agree before the command");
        fixture.View.SelectAll(); fixture.View.SelectedText.Should().Be(text);
        var selected = fixture.View.GetSelectionRichSnapshot().Ranges.Should().ContainSingle().Which;
        selected.Paragraph.Should().BeSameAs(fixture.Paragraph); selected.StartOffset.Should().Be(0); selected.EndOffset.Should().Be(text.Length);
        fixture.View.ToggleAllCaps(); Layout(fixture.View);
        fixture.Transitions.Should().HaveCount(2);
        var accepted = fixture.Owner.GetCommittedState();
        AssertSourceAndLanguage(true);
        var actual = Capture(fixture.View, text.Length);
        var savedGlyphs = PdfOutlines(fixture.View, route + "-caps-" + (language ?? "omitted"));
        AssertSerialized(fixture.Document, language, text, caps: true, inheritedLanguage);

        // Run all command/history/source assertions before aggregating visual mismatches.
        fixture.View.Undo(); Layout(fixture.View);
        AssertSourceAndLanguage(false); fixture.Owner.GetCommittedState().Identity.Should().Be(typed.Identity);
        fixture.Paragraph.Runs.Should().Equal(originalRuns);
        for (var index = 0; index < originalRuns.Length; index++) originalRuns[index].Formatting.Should().BeSameAs(originalFormats[index]);
        Identity(Capture(fixture.View, text.Length)).Should().Equal(Identity(original));
        fixture.View.Redo(); Layout(fixture.View);
        AssertSourceAndLanguage(true); fixture.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
        var replay = Capture(fixture.View, text.Length);
        fixture.View.Undo(); fixture.View.Undo(); Layout(fixture.View);
        fixture.Paragraph.PlainText.Should().BeEmpty(); fixture.View.CanUndo.Should().BeFalse();
        fixture.Owner.GetCommittedState().Identity.Should().Be(initial.Identity);
        fixture.View.Redo(); fixture.View.Redo(); Layout(fixture.View);
        AssertSourceAndLanguage(true, selected: false); fixture.Owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
        fixture.View.SelectedText.Should().BeEmpty("typing replay restores its own collapsed insertion caret");
        fixture.View.SelectAll();
        fixture.Transitions.Should().HaveCount(8);
        var beforeRead = fixture.Owner.GetCommittedState();
        var current = Request(fixture.View).Client; current.Should().NotBeNull();
        current!.SurroundingText.Should().Be(text);
        double.IsFinite(current.CursorRectangle.X).Should().BeTrue(); current.CursorRectangle.Height.Should().BeGreaterThan(0);
        fixture.AssertCatalogAndDefaults(); fixture.Owner.GetCommittedState().Should().Be(beforeRead);
        Paint.SaveEvidence("default-caps-" + route + "-" + (language ?? "omitted") + ".json", JsonSerializer.SerializeToUtf8Bytes(new
        { source = text, expectedText, language, paintLabelsDiagnosticOnly = actual.Text, actual = Identity(actual), expected = Identity(expected), savedGlyphs }));
        using var scope = new AssertionScope();
        Identity(actual).Should().Equal(Identity(expected), "public AllCaps must paint the independent literal glyphs without changing stored case");
        savedGlyphs.Should().Equal(Identity(expected).Select(item => item.Outline), "public PDF glyphs must have the same literal case");
        Identity(replay).Should().Equal(Identity(expected), "Redo must restore accepted visual formatting");

        void AssertSourceAndLanguage(bool caps, bool selected = true)
        {
            fixture.Paragraph.PlainText.Should().Be(text);
            fixture.Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(fixture.Paragraph);
            fixture.Paragraph.MarkFormatting.Should().BeNull();
            fixture.Paragraph.Runs.Should().NotBeEmpty().And.OnlyContain(run => run.Formatting.AllCaps == caps);
            fixture.Paragraph.Runs.Select(run => run.Formatting.LanguageTag).Should().Equal(originalLanguageValues);
            fixture.Document.DefaultRun.LanguageTag.Should().Be(inheritedLanguage ? null : language);
            if (selected) fixture.View.SelectedText.Should().Be(text);
            fixture.AssertCatalogAndDefaults();
        }
    }

    private static Paint.PaintSnapshot Literal(string text, string? language, bool inheritedLanguage = false)
    {
        using var fixture = new Fixture(language, inheritedLanguage); fixture.Type("optional-client", text);
        var paint = Capture(fixture.View, text.Length); paint.Text.Should().Be(text);
        var typedShape = Paint.TypedDefaultReference(paint, text);
        Identity(paint).Should().Equal(Identity(typedShape), "the actual resolved face must render the independent literal source");
        PdfOutlines(fixture.View, "literal-" + text.Replace(' ', '-') + "-" + (language ?? "omitted"))
            .Should().Equal(Identity(paint).Select(item => item.Outline));
        fixture.Paragraph.PlainText.Should().Be(text); fixture.Paragraph.MarkFormatting.Should().BeNull();
        fixture.Paragraph.Runs.Should().OnlyContain(run => !run.Formatting.AllCaps);
        AssertSerialized(fixture.Document, language, text, caps: false, inheritedLanguage); fixture.AssertCatalogAndDefaults();
        return paint;
    }

    private static Paint.PaintSnapshot Capture(DocumentView view, int length)
    {
        var paint = Paint.Capture(view.Render, textColor: Colors.Black);
        paint.Text.Length.Should().Be(length, "the explicit black-glyph observer must see every factory source character");
        paint.Runs.SelectMany(run => run.Glyphs).Should().NotBeEmpty().And.OnlyContain(glyph => glyph.GlyphIndex != 0);
        paint.Runs.Should().OnlyContain(run => run.EmSizeDip == 12 * Paint.DipPerPoint);
        return paint;
    }
    private static (string Font, string Outline, double Size)[] Identity(Paint.PaintSnapshot paint) =>
        Paint.PhysicalGlyphs(paint).Select(glyph => (glyph.FontSHA256, glyph.OutlineSHA256, glyph.EmSizeDip)).ToArray();
    private static string[] PdfOutlines(DocumentView view, string name)
    {
        using var stream = new MemoryStream(); FreeWAvaloniaPdfExport.Save(view, stream).Backend.Should().Be(PdfExportBackend.Skia);
        var bytes = stream.ToArray(); Paint.SaveEvidence("default-caps-" + name + ".pdf", bytes);
        using var pdf = PdfDocument.Open(bytes); pdf.NumberOfPages.Should().Be(1);
        var glyphs = GeneratedPdfGlyphUse.Read(pdf, 1).SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
        glyphs.Should().NotBeEmpty();
        return glyphs.Select(item =>
        {
            item.Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
            using var data = SKData.CreateCopy(item.Font.EmbeddedTrueTypeProgram!); using var face = SKTypeface.FromData(data);
            face.Should().NotBeNull(); using var font = new SKFont(face, 16); using var path = font.GetGlyphPath(item.Gid);
            return path is null ? "no-outline" : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path.ToSvgPathData())));
        }).ToArray();
    }
    private static void AssertSerialized(TextDocument document, string? language, string text, bool caps, bool inheritedLanguage = false)
    {
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        using var bodyPart = zip.GetEntry("word/document.xml")!.Open(); var body = XDocument.Load(bodyPart);
        string.Concat(body.Descendants(W + "t").Select(node => node.Value)).Should().Be(text);
        body.Descendants(W + "pPr").Elements(W + "rPr").Should().BeEmpty("this single-paragraph selection does not author a paragraph mark");
        body.Descendants(W + "r").Select(run => run.Element(W + "rPr")?.Element(W + "caps") is not null).Should().OnlyContain(hasCaps => hasCaps == caps);
        using var stylesPart = zip.GetEntry("word/styles.xml")!.Open(); var styles = XDocument.Load(stylesPart);
        var defaultsTag = styles.Descendants(W + "rPrDefault").Elements(W + "rPr").Elements(W + "lang").SingleOrDefault();
        var tag = inheritedLanguage
            ? styles.Descendants(W + "style").Single(style => (string?)style.Attribute(W + "styleId") == "Normal").Element(W + "rPr")?.Element(W + "lang")
            : defaultsTag;
        if (inheritedLanguage) defaultsTag.Should().BeNull();
        // Existing writer omits an authored empty tag; the live raw empty value is asserted separately.
        if (string.IsNullOrEmpty(language)) tag.Should().BeNull();
        else ((string?)tag?.Attribute(W + "val")).Should().Be(language);
        if (language is null) body.Descendants(W + "lang").Should().BeEmpty();
        if (language is null || language is "en-US" or "tr-TR" or "fr-FR")
        {
            using var freshBytes = new MemoryStream(); DocxWriter.Write(document, freshBytes); freshBytes.Position = 0;
            var fresh = DocxReader.Read(freshBytes); fresh.PlainText.Should().Be(text);
            fresh.DefaultRun.LanguageTag.Should().Be(inheritedLanguage ? null : language);
            if (inheritedLanguage) fresh.Styles["Normal"].Run.LanguageTag.Should().Be(language);
            if (language is null) fresh.Paragraphs.Single().Runs.Should().OnlyContain(run => run.Formatting.LanguageTag == null);
        }
    }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
    private static void Layout(DocumentView view) { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }
    private static TextInputMethodClientRequestedEventArgs Request(DocumentView view)
    { var request = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent }; view.RaiseEvent(request); return request; }

    private sealed class Fixture : IDisposable
    {
        public TextDocument Document { get; }
        public Paragraph Paragraph { get; }
        public OpenDocumentEditingSession Owner { get; }
        public DocumentView View { get; }
        public Window Window { get; }
        public List<DocumentCommittedTransition> Transitions { get; } = [];
        private readonly IDisposable _observe;
        private readonly RunFormatting _default;
        private readonly string _catalog;
        public Fixture(string? explicitLanguage, bool inheritedLanguage = false, TextDocument? loaded = null)
        {
            Document = loaded ?? FreeWNewBlankDocumentFactory.Create();
            Document.DefaultRun.LanguageTag.Should().BeNull();
            Document.DefaultRun.FontFamily.Should().Be("Aptos"); Document.DefaultRun.FontSizePt.Should().Be(12);
            if (explicitLanguage is not null)
            {
                if (inheritedLanguage) Document.Styles["Normal"].Run = Document.Styles["Normal"].Run with { LanguageTag = explicitLanguage };
                else Document.DefaultRun = Document.DefaultRun with { LanguageTag = explicitLanguage };
            }
            _default = Document.DefaultRun; _catalog = JsonSerializer.Serialize(Document.Styles);
            Paragraph = Document.Paragraphs.Single(); Paragraph.MarkFormatting.Should().BeNull();
            if (loaded is null) Paragraph.Runs.Should().BeEmpty();
            Owner = new(Document); View = new DocumentView(); View.AttachDocument(Owner);
            Window = new Window { Content = View, Width = 900, Height = 800 }; Window.Show(); Layout(View); View.Focus().Should().BeTrue();
            _observe = Owner.ObserveCommittedTransitions(Transitions.Add, _ => { });
        }
        public void Type(string route, string text)
        {
            if (route == "optional-client")
            {
                var client = Request(View).Client; client.Should().BeAssignableTo<ITextCompositionClient>();
                var native = (ITextCompositionClient)client!; var snapshot = native.GetCompositionSnapshot();
                snapshot.Should().NotBeNull(); snapshot!.Text.Should().BeEmpty();
                var result = native.ApplyComposition(new(snapshot.LeaseId, snapshot.Revision, 1, TextCompositionOperation.Insert, text, null, null));
                result.Status.Should().Be(TextCompositionStatus.Handled); result.Effect.Should().Be(TextCompositionEffect.Committed);
            }
            else
            {
                route.Should().Be("routed-input"); var input = new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text };
                View.RaiseEvent(input); input.Handled.Should().BeTrue();
            }
            Layout(View); Paragraph.PlainText.Should().Be(text); Paragraph.MarkFormatting.Should().BeNull(); AssertCatalogAndDefaults();
        }
        public void AssertCatalogAndDefaults()
        { Document.DefaultRun.Should().BeSameAs(_default); JsonSerializer.Serialize(Document.Styles).Should().Be(_catalog); }
        public void Dispose() { try { Window.Close(); View.Dispose(); } finally { _observe.Dispose(); Owner.Dispose(); } }
    }
}
