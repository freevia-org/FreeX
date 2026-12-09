using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using ModelRun = FreeW.Core.Model.Run;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class HeaderFooterShapeCurrentRevisionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Date = "2026-01-02T03:04:05Z";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task CurrentRevisionInHeaderTextboxResolvesOnlyItsOwnFormattingChange(bool accept) => Session.Dispatch(() =>
    {
        // Pre-existing revisions are authored independently of the new HF font producer.
        var input = Save(Create()); AssertWire(input, hfPending: true);
        using var source = new MemoryStream(input);
        var document = DocxReader.Read(source);
        var body = document.Blocks.Should().ContainSingle().Which.Should().BeOfType<Paragraph>().Which;
        var bodyRun = body.Runs.Should().ContainSingle().Which;
        var story = document.FinalSectionHeadersFooters.Header; story.Should().NotBeNull();
        var anchor = story!.Paragraphs.Should().ContainSingle().Which;
        var drawing = anchor.Runs[1]; var shape = drawing.Shape; shape.Should().NotBeNull();
        var paragraph = shape!.TextParagraphs.Should().ContainSingle().Which;
        var hfRun = paragraph.Runs.Single(run => run.Text == "HFTAIL");
        AssertRevision(bodyRun, "BodyCurrent", "BodyPrior", "Body reviewer");
        AssertRevision(hfRun, "HfCurrent", "HfPrior", "Header reviewer");
        body.PlainText.Should().Be("BODY_TRAP"); paragraph.PlainText.Should().Be("LEFTHFTAILRIGHT");
        var bodyRevision = bodyRun.FormatRevision; var hfRevision = hfRun.FormatRevision!;
        var current = hfRun.Formatting; var previous = hfRevision.PreviousFormatting;
        var before = Snapshot(document); var bodyBefore = JsonSerializer.Serialize(body);
        var styles = document.Styles.ToArray(); var catalog = JsonSerializer.Serialize(styles);
        var anchorPrefix = anchor.Runs[0]; var prefixBefore = JsonSerializer.Serialize(anchorPrefix);
        var left = paragraph.Runs[0]; var right = paragraph.Runs[2];
        using var owner = new OpenDocumentEditingSession(document);
        using var view = new DocumentView(); view.AttachDocument(owner);
        var window = new Window { Content = view, Width = 900, Height = 800 };
        try
        {
            window.Show(); Layout(view); view.Focus().Should().BeTrue();
            view.FindNext("BODY_TRAP").Should().BeTrue(); view.SelectedText.Should().Be("BODY_TRAP");
            var instance = view.HeaderFooterShapeRenderInstances.Single(item => ReferenceEquals(item.SourceTarget.Shape, shape));
            instance.SourceTarget.IsCurrent.Should().BeTrue();
            view.PlaceCaretInHeaderFooterShape(instance.SourceTarget, 0, 0, 4).Should().BeTrue();
            for (var index = 0; index < 6; index++)
            {
                var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right, KeyModifiers = KeyModifiers.Shift };
                view.RaiseEvent(key); key.Handled.Should().BeTrue();
            }
            Layout(view); AssertSelection();
            view.Revisions.Should().HaveCount(2);
            view.Revisions.Should().OnlyContain(entry => entry.Kind == RevisionEntryKind.Formatting);
            view.Revisions.Should().ContainSingle(entry => ReferenceEquals(entry.Run, bodyRun));
            view.Revisions.Should().ContainSingle(entry => ReferenceEquals(entry.Run, hfRun));
            view.CanResolveRevisions.Should().BeTrue();
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeFalse();
            Snapshot(document).Should().Be(before);
            var initial = owner.GetCommittedState(); var transitions = new List<DocumentCommittedTransition>();
            var faults = new List<DocumentCommittedObserverFault>();
            using var observe = owner.ObserveCommittedTransitions(transitions.Add, faults.Add);

            (accept ? view.AcceptCurrentRevision() : view.RejectCurrentRevision()).Should().BeTrue(); Layout(view);
            // Fail at the active HF capability, before crediting history/export tails on a BODY edit.
            hfRun.FormatRevision.Should().BeNull("Current must resolve the active header textbox, not the dormant BODY revision");
            AssertAccepted(); AssertSelection(); AssertUnrelated();
            view.Revisions.Should().ContainSingle().Which.Run.Should().BeSameAs(bodyRun);
            transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit);
            var accepted = owner.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity);
            view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse();
            var after = Snapshot(document); AssertFresh(Save(document), hfPending: false);

            view.Undo(); Layout(view); Snapshot(document).Should().Be(before); AssertSelection(); AssertUnrelated();
            hfRun.FormatRevision.Should().BeSameAs(hfRevision); hfRun.Formatting.Should().BeSameAs(current);
            hfRun.StyleId.Should().Be("HfCurrent"); view.Revisions.Should().HaveCount(2);
            owner.GetCommittedState().Identity.Should().Be(initial.Identity);
            view.CanUndo.Should().BeFalse(); view.CanRedo.Should().BeTrue(); AssertFresh(Save(document), hfPending: true);
            view.Redo(); Layout(view); Snapshot(document).Should().Be(after); AssertAccepted(); AssertSelection(); AssertUnrelated();
            owner.GetCommittedState().Identity.Should().Be(accepted.Identity);
            view.CanUndo.Should().BeTrue(); view.CanRedo.Should().BeFalse(); AssertFresh(Save(document), hfPending: false);
            transitions.Select(change => change.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
                DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
            faults.Should().BeEmpty();

            void AssertAccepted()
            {
                hfRun.FormatRevision.Should().BeNull();
                hfRun.StyleId.Should().Be(accept ? "HfCurrent" : "HfPrior");
                hfRun.Formatting.Should().Be(accept ? current : previous);
                paragraph.Runs.Single(run => run.Text == "HFTAIL").Should().BeSameAs(hfRun);
            }
            void AssertSelection()
            {
                var caret = view.HeaderFooterShapeCaretInfo; caret.Should().NotBeNull();
                caret!.Value.SourceTarget.Shape.Should().BeSameAs(shape); caret.Value.SourceTarget.IsCurrent.Should().BeTrue();
                caret.Value.SourceTarget.AnchorParagraph.Should().BeSameAs(anchor); caret.Value.SourceTarget.AnchorRun.Should().BeSameAs(drawing);
                caret.Value.Slot.Should().Be(StoryHeaderFooterSlot.Header); caret.Value.ParagraphIndex.Should().Be(0);
                caret.Value.ParagraphOffset.Should().Be(10); view.SelectedText.Should().Be("HFTAIL");
                var rich = view.GetSelectionRichSnapshot(); rich.Document.Should().BeSameAs(document);
                var range = rich.Ranges.Should().ContainSingle().Which;
                range.Paragraph.Should().BeSameAs(paragraph); range.StartOffset.Should().Be(4); range.EndOffset.Should().Be(10);
                range.IncludesParagraphMark.Should().BeFalse(); view.ShapeTextCaretInfo.Should().BeNull();
            }
            void AssertUnrelated()
            {
                document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(body);
                body.Runs.Should().ContainSingle().Which.Should().BeSameAs(bodyRun); bodyRun.FormatRevision.Should().BeSameAs(bodyRevision);
                JsonSerializer.Serialize(body).Should().Be(bodyBefore);
                document.FinalSectionHeadersFooters.Header.Should().BeSameAs(story);
                story.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(anchor);
                anchor.Runs[0].Should().BeSameAs(anchorPrefix); anchor.Runs[1].Should().BeSameAs(drawing);
                JsonSerializer.Serialize(anchorPrefix).Should().Be(prefixBefore);
                shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
                paragraph.Runs[0].Should().BeSameAs(left); paragraph.Runs[2].Should().BeSameAs(right);
                document.Styles.Should().HaveCount(styles.Length);
                foreach (var style in styles) document.Styles[style.Key].Should().BeSameAs(style.Value);
                JsonSerializer.Serialize(document.Styles.ToArray()).Should().Be(catalog);
            }
            void AssertFresh(byte[] bytes, bool hfPending)
            {
                AssertWire(bytes, hfPending);
                using var freshStream = new MemoryStream(bytes); var fresh = DocxReader.Read(freshStream);
                var freshBody = ((Paragraph)fresh.Blocks.Single()).Runs.Single();
                AssertRevision(freshBody, "BodyCurrent", "BodyPrior", "Body reviewer"); freshBody.Text.Should().Be("BODY_TRAP");
                var freshHf = fresh.FinalSectionHeadersFooters.Header!.Paragraphs.Single().Runs[1].Shape!.TextParagraphs.Single();
                freshHf.PlainText.Should().Be("LEFTHFTAILRIGHT"); var selected = freshHf.Runs.Single(run => run.Text == "HFTAIL");
                if (hfPending) AssertRevision(selected, "HfCurrent", "HfPrior", "Header reviewer");
                else
                {
                    selected.FormatRevision.Should().BeNull(); selected.StyleId.Should().Be(accept ? "HfCurrent" : "HfPrior");
                    selected.Formatting.Should().Be(accept ? current : previous);
                }
            }
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    private static TextDocument Create()
    {
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear(); document.Properties.Clear(); document.Styles.Clear();
        var basis = DocumentEmbeddedFontTests.Formatting() with { LanguageTag = "en-US" };
        document.DefaultRun = basis; document.DefaultParagraph = ParagraphFormatting.Default;
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", Type = StyleType.Paragraph, IsDefault = true, Run = basis };
        foreach (var id in new[] { "BodyCurrent", "BodyPrior", "HfCurrent", "HfPrior" })
            document.Styles[id] = new DocumentStyle { Id = id, Name = id, Type = StyleType.Character, Run = RunFormatting.Default };
        ModelRun Changed(string text, string currentStyle, string previousStyle, string author) =>
            new(text, basis with { Bold = true, FontSizePt = 14, ColorHex = "#602B80" })
            {
                StyleId = currentStyle,
                FormatRevision = new(basis with { Italic = true, FontSizePt = 11, ColorHex = "#235F91" }, author, Date)
                    { PreviousStyleId = previousStyle }
            };
        document.Blocks.Add(new Paragraph { StyleId = "Normal", Runs = { Changed("BODY_TRAP", "BodyCurrent", "BodyPrior", "Body reviewer") } });
        var target = new Paragraph { StyleId = "Normal", MarkFormatting = basis,
            Runs = { new ModelRun("LEFT", basis), Changed("HFTAIL", "HfCurrent", "HfPrior", "Header reviewer"), new ModelRun("RIGHT", basis) } };
        var shape = new Shape(ShapeKind.TextBox, 220, 90, "#FFFFFF"); shape.TextParagraphs.Add(target);
        document.Header = new HeaderFooter { Paragraphs = { new Paragraph { StyleId = "Normal",
            Runs = { new ModelRun("ANCHOR", basis), ModelRun.FromShape(shape) } } } };
        return document;
    }

    private static void AssertRevision(ModelRun run, string currentStyle, string previousStyle, string author)
    {
        run.StyleId.Should().Be(currentStyle); run.Formatting.Bold.Should().BeTrue(); run.Formatting.FontSizePt.Should().Be(14);
        run.FormatRevision.Should().NotBeNull(); run.FormatRevision!.PreviousStyleId.Should().Be(previousStyle);
        run.FormatRevision.PreviousFormatting.Italic.Should().BeTrue(); run.FormatRevision.PreviousFormatting.FontSizePt.Should().Be(11);
        run.FormatRevision.Author.Should().Be(author); run.FormatRevision.DateXml.Should().Be(Date);
    }
    private static void AssertWire(byte[] bytes, bool hfPending)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var body = zip.GetEntry("word/document.xml")!.Open();
        XDocument.Load(body).Descendants(W + "rPrChange").Should().ContainSingle();
        var headers = zip.Entries.Where(entry => entry.FullName.StartsWith("word/header", StringComparison.Ordinal)
            && entry.FullName.EndsWith(".xml", StringComparison.Ordinal)).ToArray(); headers.Should().ContainSingle();
        using var header = headers[0].Open(); var xml = XDocument.Load(header);
        xml.Descendants(W + "rPrChange").Should().HaveCount(hfPending ? 1 : 0);
        if (hfPending)
        {
            var previous = xml.Descendants(W + "rPrChange").Single().Element(W + "rPr")!;
            previous.Element(W + "rStyle")!.Attribute(W + "val")!.Value.Should().Be("HfPrior");
        }
    }
    private static byte[] Save(TextDocument document)
    { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { Blocks = document.Blocks.Cast<object>().ToArray(), document.FinalSectionHeadersFooters, Styles = document.Styles.ToArray() });
    private static void Layout(DocumentView view) { view.Measure(new Size(900, 800)); view.Arrange(new Rect(0, 0, 900, 800)); }
}
