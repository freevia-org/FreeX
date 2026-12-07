using System.IO.Compression;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

/// <summary>Real model-backed body acquisition and named-style admission, without a DOCX startup
/// roundtrip that would materialize a previously unknown legacy pStyle snapshot.</summary>
public sealed class NativeTrackedParagraphStyleAdmissionTests
{
    private const string Token = "NATIVE_STYLE_TARGET";
    private const string RequestedStyle = "Quote";
    private const string Reviewer = "Native reviewer";
    private const string EarlierDate = "2026-01-02T03:04:05Z";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData("new-tracked")]
    [InlineData("complete-tracked")]
    [InlineData("legacy-tracked")]
    [InlineData("legacy-untracked")]
    public Task NativeBodyAdmissionMatchesTheAcceptedParagraphRevisionPolicy(string scenario) => Session.Dispatch(() =>
    {
        var (document, paragraph) = Document(scenario);
        var originalRevision = paragraph.ParagraphFormatRevision;
        var originalFormatting = paragraph.Formatting;
        var originalRun = paragraph.Runs.Single();
        var originalRunFormatting = originalRun.Formatting;
        var originalFonts = document.EmbeddedFonts.SelectMany(font => new[] { font.Regular, font.Bold }
            .Where(bytes => bytes is not null).Select(bytes => DocumentEmbeddedFontTests.Hash(bytes!))).ToArray();
        var catalog = document.Styles.ToDictionary(pair => pair.Key, pair => pair.Value);
        using var owner = new OpenDocumentEditingSession(document);
        using var editor = new DocumentView { ShowRuler = false, RevisionAuthor = Reviewer };
        var application = global::Avalonia.Application.Current!;
        var theme = new FluentTheme(); application.Styles.Add(theme);
        var window = new Window { Width = 1000, Height = 1100, Content = editor };
        try
        {
            editor.AttachDocument(owner); window.Show(); Layout(window);
            editor.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(editor);
            editor.FindNext(Token).Should().BeTrue();
            editor.Document.Should().BeSameAs(document);
            owner.AttachedViewCount.Should().Be(1);
            editor.IsEditingLocked.Should().BeFalse(); editor.CanFormatParagraphSelection.Should().BeTrue();
            AssertLiteralAndSelection(); AssertPaint();
            editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
            document.Styles.Should().NotContainKey(RequestedStyle, "the real operation must lazily seed this built-in");
            var before = owner.GetCommittedState();
            var target = editor.CaptureNamedStyleTarget(); target.Should().NotBeNull();

            if (scenario == "legacy-tracked")
            {
                // This is the first behavior assertion for the expected admission RED. Later
                // refusal/atomicity oracles are not evidence unless this assertion is reached.
                editor.CanApplyNamedStyle(target!, RequestedStyle).Should().BeFalse(
                    "the Core command refuses a new tracked pStyle change without a captured prior style");
                string? result = null;
                Action apply = () => result = editor.ApplyNamedStyle(target!, RequestedStyle);
                apply.Should().NotThrow(); result.Should().BeNull();
                paragraph.StyleId.Should().Be("Normal");
                paragraph.ParagraphFormatRevision.Should().BeSameAs(originalRevision);
                paragraph.Formatting.Should().BeSameAs(originalFormatting);
                AssertCatalogUnchanged(); AssertLiteralAndSelection(); AssertPaint();
                owner.GetCommittedState().Should().Be(before);
                editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeFalse();
                return;
            }

            editor.CanApplyNamedStyle(target!, RequestedStyle).Should().BeTrue();
            AssertCatalogUnchanged(); owner.GetCommittedState().Should().Be(before);
            editor.ApplyNamedStyle(target!, RequestedStyle).Should().Be(RequestedStyle);
            Layout(window);
            paragraph.StyleId.Should().Be(RequestedStyle);
            document.Styles.Should().ContainKey(RequestedStyle);
            paragraph.Formatting.Should().BeSameAs(originalFormatting,
                "a style-link-only change must retain direct paragraph formatting");
            var accepted = paragraph.ParagraphFormatRevision;
            accepted.Should().NotBeNull();
            if (scenario == "new-tracked")
            {
                accepted!.PreviousStyle.Should().NotBeNull(); accepted.PreviousStyle!.StyleId.Should().Be("Normal");
                accepted.PreviousParagraphFormatting.Should().BeSameAs(originalFormatting);
                accepted.Author.Should().Be(Reviewer); accepted.DateXml.Should().NotBeNullOrWhiteSpace();
            }
            else
            {
                accepted.Should().BeSameAs(originalRevision, "the first accepted revision is retained rather than regenerated");
                accepted!.Author.Should().Be("Earlier reviewer"); accepted.DateXml.Should().Be(EarlierDate);
                if (scenario == "complete-tracked") accepted.PreviousStyle!.StyleId.Should().Be("PriorStyle");
                else accepted.PreviousStyle.Should().BeNull("untracked application preserves the legacy three-argument revision");
            }
            AssertLiteralAndSelection(); AssertPaint();
            AssertSavedRevision(document, accepted!, scenario == "complete-tracked" ? "PriorStyle"
                : scenario == "new-tracked" ? "Normal" : RequestedStyle);
            paragraph.ParagraphFormatRevision.Should().BeSameAs(accepted);
            editor.CanUndo.Should().BeTrue(); editor.CanRedo.Should().BeFalse();

            editor.Undo(); Layout(window);
            paragraph.StyleId.Should().Be("Normal");
            paragraph.ParagraphFormatRevision.Should().BeSameAs(originalRevision);
            paragraph.Formatting.Should().BeSameAs(originalFormatting);
            AssertCatalogUnchanged(); AssertLiteralAndSelection(); AssertPaint();
            editor.CanUndo.Should().BeFalse(); editor.CanRedo.Should().BeTrue();

            editor.Redo(); Layout(window);
            paragraph.StyleId.Should().Be(RequestedStyle);
            paragraph.ParagraphFormatRevision.Should().BeSameAs(accepted,
                "Redo must restore the accepted metadata object rather than sample later policy");
            document.Styles.Should().ContainKey(RequestedStyle);
            AssertLiteralAndSelection(); AssertPaint();
            editor.CanUndo.Should().BeTrue(); editor.CanRedo.Should().BeFalse();
        }
        finally
        {
            window.Close(); window.Content = null; editor.Dispose();
            application.Styles.Remove(theme); Dispatcher.UIThread.RunJobs();
        }

        void AssertCatalogUnchanged()
        {
            document.Styles.Keys.Should().BeEquivalentTo(catalog.Keys);
            foreach (var pair in catalog) document.Styles[pair.Key].Should().BeSameAs(pair.Value);
        }
        void AssertLiteralAndSelection()
        {
            paragraph.PlainText.Should().Be(Token); paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(originalRun);
            originalRun.StyleId.Should().Be("Emphasis"); originalRun.Formatting.Should().BeSameAs(originalRunFormatting);
            editor.SelectedText.Should().Be(Token);
            var snapshot = editor.GetSelectionRichSnapshot(); snapshot.Document.Should().BeSameAs(document);
            var range = snapshot.Ranges.Should().ContainSingle().Which;
            range.Paragraph.Should().BeSameAs(paragraph); range.StartOffset.Should().Be(0); range.EndOffset.Should().Be(Token.Length);
            document.EmbeddedFonts.SelectMany(font => new[] { font.Regular, font.Bold }
                .Where(bytes => bytes is not null).Select(bytes => DocumentEmbeddedFontTests.Hash(bytes!)))
                .Should().Equal(originalFonts);
        }
        void AssertPaint() => BodyTableGlyphPdfSaveTests.Capture(editor.Render, Color.Parse("#223344")).Text.Should().Contain(Token);
    }, CancellationToken.None);

    private static (TextDocument Document, Paragraph Paragraph) Document(string scenario)
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = DocumentEmbeddedFontTests.Formatting(); document.UseWordApplicationDefaultRunFormatting = false;
        document.TrackRevisions = scenario != "legacy-untracked"; document.DoNotTrackFormatting = false;
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", Run = DocumentEmbeddedFontTests.Formatting() };
        document.Styles["Emphasis"] = new DocumentStyle { Id = "Emphasis", Name = "Emphasis", Type = StyleType.Character,
            Run = DocumentEmbeddedFontTests.Formatting() with { Italic = true } };
        document.Styles["PriorStyle"] = new DocumentStyle { Id = "PriorStyle", Name = "Prior style",
            Run = DocumentEmbeddedFontTests.Formatting() };
        var direct = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true };
        var paragraph = new Paragraph { StyleId = "Normal", Formatting = direct };
        paragraph.Runs.Add(new global::FreeW.Core.Model.Run(Token,
            DocumentEmbeddedFontTests.Formatting() with { Italic = true, ColorHex = "#223344" }) { StyleId = "Emphasis" });
        if (scenario != "new-tracked")
        {
            var revision = new ParagraphFormatRevision(direct with { SpaceAfterPt = 2 }, "Earlier reviewer", EarlierDate);
            paragraph.ParagraphFormatRevision = scenario == "complete-tracked"
                ? revision with { PreviousStyle = new ParagraphStyleSnapshot("PriorStyle") } : revision;
        }
        document.Blocks.Add(paragraph); return (document, paragraph);
    }

    private static void AssertSavedRevision(TextDocument document, ParagraphFormatRevision accepted, string priorStyle)
    {
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        using var zip = new ZipArchive(bytes, ZipArchiveMode.Read);
        using var stream = zip.GetEntry("word/document.xml")!.Open();
        var xml = XDocument.Load(stream); var paragraph = xml.Root!.Element(W + "body")!.Elements(W + "p").Single();
        var properties = paragraph.Element(W + "pPr")!;
        properties.Element(W + "pStyle")!.Attribute(W + "val")!.Value.Should().Be(RequestedStyle);
        var change = properties.Element(W + "pPrChange"); change.Should().NotBeNull();
        change!.Attribute(W + "author")!.Value.Should().Be(accepted.Author);
        change.Element(W + "pPr")!.Element(W + "pStyle")!.Attribute(W + "val")!.Value.Should().Be(priorStyle);
        paragraph.Element(W + "r")!.Element(W + "rPr")!.Element(W + "rStyle")!.Attribute(W + "val")!.Value.Should().Be("Emphasis");
    }

    private static void Layout(Window window)
    { window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); }
}
