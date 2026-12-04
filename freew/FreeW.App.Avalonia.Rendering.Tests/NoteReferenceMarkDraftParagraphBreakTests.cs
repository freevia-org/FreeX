using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteReferenceMarkDraftParagraphBreakTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ActualNotePaneEnterSplitsTextWithoutDuplicatingOrLosingTheTypedMarker(bool endnote) => Session.Dispatch(() =>
    {
        const int id = 47;
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var body = new Paragraph("BODY_OWNER");
        body.Runs.Add(endnote ? Run.EndnoteReference(id) : Run.FootnoteReference(id)); document.Blocks.Add(body);
        var rawMark = DocumentEmbeddedFontTests.Formatting() with
        { FontSizePt = 20, ColorHex = "#235F91", VerticalAlign = VerticalAlign.Baseline };
        var markerFormat = DocumentEmbeddedFontTests.Formatting(true) with
        { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
        var marker = new Run(string.Empty, markerFormat)
        {
            NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote,
            StyleId = "MarkerCharacter",
        };
        var kind = marker.NoteReferenceMark;
        document.Styles["MarkerCharacter"] = new DocumentStyle
        { Id = "MarkerCharacter", Name = "Marker character", Type = StyleType.Character, Run = markerFormat };
        var note = new Paragraph { MarkFormatting = rawMark }; note.Runs.Add(marker);
        if (endnote) document.Endnotes.Add(id, new Endnote(id) { Content = { note } });
        else document.Footnotes.Add(id, new Footnote(id) { Content = { note } });
        document.Footnotes[900] = new Footnote(900, "OTHER_FOOTNOTE");
        document.Endnotes[901] = new Endnote(901, "OTHER_ENDNOTE");
        var bodyPlainTextBefore = body.PlainText;
        var unrelatedBefore = JsonSerializer.Serialize(new { body, footnote = document.Footnotes[900], endnote = document.Endnotes[901] });
        using var owner = new DocumentView { Height = 350 }; owner.LoadDocument(document);
        var pane = new NotesPane(owner);
        var window = new Window
        {
            Width = 900, Height = 750, WindowState = WindowState.Normal, ShowActivated = false,
            Content = new StackPanel { Orientation = Orientation.Vertical, Children = { owner, pane } },
        };
        window.Styles.Add(new FluentTheme());
        try
        {
            window.Show(); pane.ShowAndSelect(!endnote, id); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
            var draft = pane.GetVisualDescendants().OfType<DocumentView>().Single();
            draft.IsVisible.Should().BeTrue(); draft.IsEnabled.Should().BeTrue();
            draft.ShowRuler = false;
            AssertMarker(draft.Document.Blocks.Cast<Paragraph>()); AssertAccepted();
            draft.InsertText("X");
            var initial = draft.Document.Blocks.OfType<Paragraph>().Single();
            initial.PlainText.Should().Be("X"); initial.MarkFormatting.Should().Be(rawMark);
            initial.Runs.Single(run => run.Text == "X").Formatting.Should().Be(rawMark);
            AssertMarker([initial]); AssertAccepted();
            draft.FindNext("X").Should().BeTrue(); draft.SelectedText.Should().Be("X");
            Send(Key.End); draft.SelectedText.Should().BeEmpty();
            TopLevel.GetTopLevel(draft).Should().BeSameAs(window);
            draft.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(draft);

            // Public routed input in the actual attached draft. This is no physical-key claim.
            var enter = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter };
            draft.RaiseEvent(enter); Dispatcher.UIThread.RunJobs();
            Observe("after-enter", new { endnote, enter.Handled, paragraphs = State(draft) });
            enter.Handled.Should().BeTrue(); AssertAccepted();
            draft.Document.Blocks.Should().HaveCount(2, "Enter in an editable note must not silently do nothing");
            AssertSplit();
            draft.Undo();
            draft.Document.Blocks.Should().ContainSingle();
            draft.Document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("X");
            AssertMarker(draft.Document.Blocks.Cast<Paragraph>()); AssertAccepted();
            draft.Redo(); AssertSplit();
            draft.InsertText("Y");
            Observe("after-second-input", new { endnote, paragraphs = State(draft) });
            var completed = draft.Document.Blocks.Cast<Paragraph>().ToArray();
            completed.Select(paragraph => paragraph.PlainText).Should().Equal("X", "Y");
            completed[1].Runs.Single(run => run.Text == "Y").Formatting.Should().Be(rawMark);
            AssertMarker(completed); AssertAccepted();
            var accepted = Content();
            accepted.Select(paragraph => paragraph.PlainText).Should().Equal("X", "Y");
            AssertMarker(accepted); accepted.Should().OnlyContain(paragraph => paragraph.MarkFormatting == rawMark);
            owner.CanUndo.Should().BeTrue(); owner.Undo();
            Content().Select(paragraph => paragraph.PlainText).Should().Equal("X", ""); AssertMarker(Content()); AssertAccepted();
            owner.Undo(); Content().Should().ContainSingle(); Content()[0].PlainText.Should().Be("X"); AssertAccepted();
            owner.Undo(); Content()[0].PlainText.Should().BeEmpty(); AssertAccepted();
            owner.Redo(); Content()[0].PlainText.Should().Be("X"); AssertAccepted();
            owner.Redo(); Content().Select(paragraph => paragraph.PlainText).Should().Equal("X", ""); AssertAccepted();
            owner.Redo(); Content().Select(paragraph => paragraph.PlainText).Should().Equal("X", "Y");
            AssertMarker(Content()); AssertAccepted(); document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(body);

            List<Paragraph> Content() => endnote ? document.Endnotes[id].Content : document.Footnotes[id].Content;
            void AssertAccepted()
            {
                Content().Should().BeEquivalentTo(draft.Document.Blocks.Cast<Paragraph>().ToArray(),
                    options => options.WithStrictOrdering(), "the live owner accepts every note edit immediately");
                Content().Should().OnlyContain(current => current.MarkFormatting == rawMark);
                AssertMarker(Content());
                body.PlainText.Should().Be(bodyPlainTextBefore);
                JsonSerializer.Serialize(new { body, footnote = document.Footnotes[900], endnote = document.Endnotes[901] })
                    .Should().Be(unrelatedBefore);
                document.Footnotes[900].PlainText.Should().Be("OTHER_FOOTNOTE");
                document.Endnotes[901].PlainText.Should().Be("OTHER_ENDNOTE");
                pane.GetVisualDescendants().OfType<Button>()
                    .Should().NotContain(button => button.IsVisible && Equals(button.Content, FreeWUiTextCatalog.NotesApply));
            }
            void AssertSplit()
            {
                draft.Document.Blocks.Should().HaveCount(2);
                var paragraphs = draft.Document.Blocks.Cast<Paragraph>().ToArray();
                paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("X", "");
                paragraphs.Should().OnlyContain(paragraph => paragraph.MarkFormatting == rawMark);
                AssertMarker(paragraphs);
            }
            void AssertMarker(IEnumerable<Paragraph> paragraphs)
            {
                var actual = paragraphs.SelectMany(paragraph => paragraph.Runs)
                    .Should().ContainSingle(run => run.NoteReferenceMark != null).Which;
                actual.NoteReferenceMark.Should().Be(kind);
                actual.Text.Should().BeEmpty(); actual.Formatting.Should().Be(markerFormat);
                actual.StyleId.Should().Be("MarkerCharacter");
            }
            void Send(Key key)
            {
                var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
                draft.RaiseEvent(args); args.Handled.Should().BeTrue();
            }
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    private static object[] State(DocumentView editor) => editor.Document.Blocks.Cast<Paragraph>().Select(paragraph => (object)new
    {
        paragraph.PlainText, paragraph.MarkFormatting,
        runs = paragraph.Runs.Select(run => new { run.Text, run.Formatting, run.StyleId, run.NoteReferenceMark }).ToArray(),
    }).ToArray();

    private static void Observe(string stage, object data)
    {
        if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        var endnote = JsonSerializer.SerializeToElement(data).GetProperty("endnote").GetBoolean();
        File.WriteAllText(Path.Combine(directory, (endnote ? "endnote" : "footnote") + "-enter-" + stage + ".json"),
            JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
    }
}
