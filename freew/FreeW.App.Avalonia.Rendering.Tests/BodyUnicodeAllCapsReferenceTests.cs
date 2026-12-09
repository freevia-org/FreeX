using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using FluentAssertions.Execution;
using Free.Shared.Pdf.Skia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Avalonia.Pdf;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Shell;
using FreeW.Core.IO;
using FreeW.Core.Model;
using SkiaSharp;
using UglyToad.PdfPig;
using Paint = FreeW.App.Avalonia.Rendering.Tests.BodyTableGlyphPdfSaveTests;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Finite direct-caps appearance controls from anonymous Word U032/U023 observations.
// Literal references express glyph case, not Word text normalization, font metrics or caret policy.
public sealed class BodyUnicodeAllCapsReferenceTests
{
    private const string FontSha = "f6418f708baede9789daef5d458c0f53d2a888af9820e8062934e504fedc6595";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("U032", "é e\u0301 A\u0301", "É E\u0301 A\u0301", 7, "e\u0301", 2, 4)]
    [InlineData("U023", "σ ς Σ ά α\u0301 ΐ ᾀ", "Σ Σ Σ Ά Α\u0301 Ϊ ᾀ", 14, "α\u0301", 8, 10)]
    public Task DirectAllCapsUsesTheWordObservedUnicodeGlyphCaseWithoutChangingLogicalSource(
        string referenceId, string source, string visible, int utf16Length, string selected, int start, int end) =>
        Session.Dispatch(() =>
        {
            source.Length.Should().Be(utf16Length);
            // Establish the physical font, full cluster coverage and public PDF recorder FIRST.
            // Neither literal invokes the model case planner or derives text with ToUpper.
            var plain = ObserveLiteral(source, referenceId + "-plain");
            var uppercase = ObserveLiteral(visible, referenceId + "-literal");
            Identity(plain.Paint).Select(glyph => glyph.Outline).Should()
                .NotEqual(Identity(uppercase.Paint).Select(glyph => glyph.Outline),
                    "the actual fixture face must distinguish these independent literal controls");

            using var fixture = new Fixture(source);
            var document = fixture.Document; var paragraph = fixture.Paragraph;
            var initial = fixture.File.Editing.GetCommittedState(); var saved = fixture.File.SavedIdentity;
            var originalRuns = paragraph.Runs.ToArray(); var originalFormats = originalRuns.Select(run => run.Formatting).ToArray();
            var defaultRun = document.DefaultRun; var mark = paragraph.MarkFormatting;
            var styles = document.Styles.ToDictionary(pair => pair.Key, pair => pair.Value);
            var font = DocumentEmbeddedFontTests.FontBytes(document, false); var fontBytes = font.ToArray();
            var before = Observe(fixture.View, referenceId + "-before");
            before.Paint.Text.Should().Be(source);
            Identity(before.Paint).Should().Equal(Identity(plain.Paint));
            before.PdfOutlines.Should().Equal(plain.PdfOutlines);
            AssertSerialized(document, source, caps: false);
            fixture.File.IsDirty.Should().BeFalse(); fixture.View.CanUndo.Should().BeFalse();

            fixture.View.SelectAll(); AssertSelection(0, utf16Length, source);
            fixture.View.ToggleAllCaps(); Layout(fixture.View);
            fixture.Transitions.Should().ContainSingle();
            var accepted = fixture.File.Editing.GetCommittedState();
            accepted.Identity.Should().NotBe(initial.Identity);
            fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeTrue();
            fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
            AssertSource(caps: true); AssertSelection(0, utf16Length, source);
            var actual = Observe(fixture.View, referenceId + "-caps");
            AssertSerialized(document, source, caps: true);

            // Source, metadata and command history precede aggregate target appearance assertions.
            fixture.View.Undo(); Layout(fixture.View);
            AssertSource(caps: false); AssertSelection(0, utf16Length, source);
            paragraph.Runs.Should().Equal(originalRuns);
            for (var index = 0; index < originalRuns.Length; index++)
                originalRuns[index].Formatting.Should().BeSameAs(originalFormats[index]);
            fixture.File.Editing.GetCommittedState().Identity.Should().Be(initial.Identity);
            fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeFalse();
            fixture.View.CanUndo.Should().BeFalse(); fixture.View.CanRedo.Should().BeTrue();
            var undone = Observe(fixture.View, referenceId + "-undo");
            Identity(undone.Paint).Should().Equal(Identity(plain.Paint));
            undone.PdfOutlines.Should().Equal(plain.PdfOutlines);
            fixture.View.Redo(); Layout(fixture.View);
            AssertSource(caps: true); AssertSelection(0, utf16Length, source);
            fixture.File.Editing.GetCommittedState().Identity.Should().Be(accepted.Identity);
            fixture.File.SavedIdentity.Should().Be(saved); fixture.File.IsDirty.Should().BeTrue();
            fixture.View.CanUndo.Should().BeTrue(); fixture.View.CanRedo.Should().BeFalse();
            fixture.Transitions.Should().HaveCount(3);
            var replay = Observe(fixture.View, referenceId + "-redo");
            AssertSerialized(document, source, caps: true);

            var beforeQuery = fixture.File.Editing.GetCommittedState();
            fixture.View.FindNext(selected).Should().BeTrue();
            AssertSelection(start, end, selected);
            var request = new TextInputMethodClientRequestedEventArgs
                { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
            fixture.View.RaiseEvent(request); request.Client.Should().NotBeNull();
            request.Client!.SurroundingText.Should().Be(source);
            request.Client.Selection.Start.Should().Be(start); request.Client.Selection.End.Should().Be(end);
            var caret = request.Client.CursorRectangle;
            double.IsFinite(caret.X).Should().BeTrue(); double.IsFinite(caret.Y).Should().BeTrue();
            double.IsFinite(caret.Width).Should().BeTrue(); double.IsFinite(caret.Height).Should().BeTrue();
            caret.Width.Should().BeGreaterThan(0); caret.Height.Should().BeGreaterThan(0);
            fixture.File.Editing.GetCommittedState().Should().Be(beforeQuery);
            fixture.Transitions.Should().HaveCount(3); AssertSource(caps: true);
            Paint.SaveEvidence("body-unicode-caps-" + referenceId + ".json", JsonSerializer.SerializeToUtf8Bytes(new
            {
                referenceId, source, visible, utf16Length, language = "en-US", fontSha = FontSha,
                paintLabelsDiagnosticOnly = actual.Paint.Text, actual = Identity(actual.Paint),
                literal = Identity(uppercase.Paint), actual.PdfOutlines, caret, start, end,
            }));
            using var scope = new AssertionScope();
            Identity(actual.Paint).Should().Equal(Identity(uppercase.Paint),
                "BODY AllCaps must paint the independent Word-observed literal letter case");
            actual.PdfOutlines.Should().Equal(uppercase.PdfOutlines,
                "public PDF must encode that physical case independently of Unicode labels");
            Identity(replay.Paint).Should().Equal(Identity(uppercase.Paint));
            replay.PdfOutlines.Should().Equal(uppercase.PdfOutlines);

            void AssertSource(bool caps)
            {
                document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
                paragraph.PlainText.Should().Be(source); paragraph.PlainText.Length.Should().Be(utf16Length);
                paragraph.Runs.Should().OnlyContain(run => run.Formatting.AllCaps == caps
                    && !run.Formatting.SmallCaps && run.Formatting.LanguageTag == "en-US");
                document.DefaultRun.Should().BeSameAs(defaultRun); paragraph.MarkFormatting.Should().BeSameAs(mark);
                foreach (var style in styles) document.Styles[style.Key].Should().BeSameAs(style.Value);
                document.Styles.Should().HaveCount(styles.Count);
                ReferenceEquals(DocumentEmbeddedFontTests.FontBytes(document, false), font).Should().BeTrue();
                font.Should().Equal(fontBytes); fixture.View.Document.Should().BeSameAs(document);
            }
            void AssertSelection(int lo, int hi, string text)
            {
                fixture.View.SelectedText.Should().Be(text);
                var selection = fixture.View.GetSelectionRichSnapshot(); selection.Document.Should().BeSameAs(document);
                var range = selection.Ranges.Should().ContainSingle().Which;
                range.Paragraph.Should().BeSameAs(paragraph); range.StartOffset.Should().Be(lo); range.EndOffset.Should().Be(hi);
                double.IsFinite(fixture.View.CaretLeft).Should().BeTrue(); double.IsFinite(fixture.View.CaretTop).Should().BeTrue();
            }
        }, CancellationToken.None);

    private static Observation ObserveLiteral(string text, string name)
    {
        using var fixture = new Fixture(text);
        var before = fixture.File.Editing.GetCommittedState();
        var result = Observe(fixture.View, name); result.Paint.Text.Should().Be(text);
        // Independent, explicit-language shaping verifies entire literal coverage, including
        // combining clusters. Glyph count is deliberately not equated with UTF-16 length.
        var first = result.Paint.Runs.First();
        FontFeature[] features = [Feature("kern"), Feature("liga"), Feature("clig"), Feature("hlig"), Feature("dlig"), Feature("calt")];
        using var shaped = TextShaper.Current.ShapeText(text.AsMemory(), new TextShaperOptions(
            first.Typeface, first.EmSizeDip, 0, CultureInfo.GetCultureInfo("en-US"), 0, 0, features));
        var glyphs = shaped.ToArray(); glyphs.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.GlyphIndex != 0);
        var reference = new Paint.PaintSnapshot(
            [new(text, glyphs, first.EmSizeDip, new Point(), first.FontBytes, first.Typeface)], null);
        Identity(result.Paint).Should().Equal(Identity(reference), "the literal recorder must cover the independently shaped source");
        result.PdfOutlines.Should().Equal(Identity(reference).Select(glyph => glyph.Outline),
            "the literal public PDF must cover the independently shaped source before testing AllCaps");
        fixture.Paragraph.PlainText.Should().Be(text); fixture.Paragraph.Runs.Should().OnlyContain(run => !run.Formatting.AllCaps);
        AssertSerialized(fixture.Document, text, caps: false);
        fixture.File.Editing.GetCommittedState().Should().Be(before); fixture.File.IsDirty.Should().BeFalse();
        fixture.View.CanUndo.Should().BeFalse(); fixture.Transitions.Should().BeEmpty();
        return result;

        static FontFeature Feature(string tag) => new() { Tag = tag, Value = 0, Start = 0, End = -1 };
    }

    private sealed record Observation(Paint.PaintSnapshot Paint, string[] PdfOutlines);
    private static Observation Observe(DocumentView view, string name)
    {
        var paint = Paint.Capture(view.Render);
        paint.Runs.Should().NotBeEmpty().And.OnlyContain(run => DocumentEmbeddedFontTests.Hash(run.FontBytes) == FontSha
            && run.EmSizeDip == 11 * Paint.DipPerPoint);
        paint.Runs.SelectMany(run => run.Glyphs).Should().NotBeEmpty().And.OnlyContain(glyph => glyph.GlyphIndex != 0);
        Paint.PhysicalGlyphs(paint).Should().OnlyContain(glyph => double.IsFinite(glyph.XDip)
            && double.IsFinite(glyph.YDip) && double.IsFinite(glyph.AdvanceDip));
        using var output = new MemoryStream(); FreeWAvaloniaPdfExport.Save(view, output).Backend.Should().Be(PdfExportBackend.Skia);
        var bytes = output.ToArray(); Paint.SaveEvidence("body-unicode-caps-" + name + ".pdf", bytes);
        using var pdf = PdfDocument.Open(bytes); pdf.NumberOfPages.Should().Be(1);
        var encoded = GeneratedPdfGlyphUse.Read(pdf, 1)
            .SelectMany(run => run.EmbeddedProgramGids.Select(gid => (run.Font, Gid: gid))).ToArray();
        encoded.Should().NotBeEmpty().And.OnlyContain(glyph => glyph.Gid != 0);
        var outlines = encoded.Select(glyph =>
        {
            glyph.Font.EmbeddedTrueTypeProgram.Should().NotBeNull();
            return Outline(glyph.Font.EmbeddedTrueTypeProgram!, glyph.Gid);
        }).ToArray();
        return new(paint, outlines);
    }
    private static (string Font, string Outline, double Em)[] Identity(Paint.PaintSnapshot paint) =>
        Paint.PhysicalGlyphs(paint).Select(glyph => (glyph.FontSHA256, glyph.OutlineSHA256, glyph.EmSizeDip)).ToArray();
    private static string Outline(byte[] bytes, ushort gid)
    {
        using var data = SKData.CreateCopy(bytes); using var face = SKTypeface.FromData(data); face.Should().NotBeNull();
        using var font = new SKFont(face, 16); using var path = font.GetGlyphPath(gid);
        return path is null ? "no-outline" : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToSvgPathData())));
    }
    private static void AssertSerialized(TextDocument document, string source, bool caps)
    {
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var part = zip.GetEntry("word/document.xml")!.Open(); var xml = XDocument.Load(part);
            string.Concat(xml.Descendants(W + "t").Select(node => node.Value)).Should().Be(source);
            var runs = xml.Descendants(W + "p").Elements(W + "r").ToArray(); runs.Should().NotBeEmpty();
            runs.Select(run => run.Element(W + "rPr")?.Element(W + "caps") is not null).Should().OnlyContain(value => value == caps);
            runs.Select(run => (string?)run.Element(W + "rPr")?.Element(W + "lang")?.Attribute(W + "val"))
                .Should().OnlyContain(value => value == "en-US");
        }
        bytes.Position = 0; var fresh = DocxReader.Read(bytes); var paragraph = fresh.Paragraphs.Should().ContainSingle().Which;
        paragraph.PlainText.Should().Be(source); paragraph.PlainText.Length.Should().Be(source.Length);
        fresh.DefaultRun.LanguageTag.Should().Be("en-US");
        paragraph.Runs.Should().OnlyContain(run => run.Formatting.LanguageTag == "en-US" && run.Formatting.AllCaps == caps);
        DocumentEmbeddedFontTests.FontBytes(fresh, false).Should().Equal(DocumentEmbeddedFontTests.FontBytes(document, false));
    }
    private static void Layout(DocumentView view) { view.Measure(new Size(816, 1200)); view.Arrange(new Rect(0, 0, 816, 1200)); }
    private sealed class Fixture : IDisposable
    {
        public TextDocument Document { get; }
        public Paragraph Paragraph { get; }
        public OpenDocumentFileSession File { get; }
        public DocumentView View { get; }
        public Window Window { get; }
        public List<DocumentCommittedTransition> Transitions { get; } = [];
        private readonly IDisposable _observe;
        public Fixture(string text)
        {
            Document = DocumentEmbeddedFontTests.Document(); Document.Blocks.Clear(); Document.Properties.Clear(); Document.Styles.Clear();
            var format = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 11, ColorHex = "#602B80", LanguageTag = "en-US" };
            Document.DefaultRun = format;
            Document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", IsDefault = true, Run = format };
            Paragraph = new Paragraph { StyleId = "Normal", MarkFormatting = format, Runs = { new Run(text, format) } };
            Document.Blocks.Add(Paragraph); DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(Document, false)).Should().Be(FontSha);
            File = new(new OpenDocumentEditingSession(Document), new DocumentPersistenceWorkflow());
            View = new DocumentView(); View.AttachDocument(File.Editing);
            Window = new Window { Content = View, Width = 900, Height = 800 };
            Window.Show(); Layout(View); View.Focus().Should().BeTrue();
            _observe = File.Editing.ObserveCommittedTransitions(Transitions.Add, _ => { });
        }
        public void Dispose() { try { Window.Close(); View.Dispose(); } finally { _observe.Dispose(); File.Dispose(); } }
    }
}
