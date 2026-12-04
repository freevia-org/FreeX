using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class NoteReferenceMarkDraftFindTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RepeatedFindResumesAfterTheSelectedLiteralBeyondTheLeadingMarker(bool endnote) => Session.Dispatch(() =>
    {
        const int id = 47;
        var document = DocumentEmbeddedFontTests.Document(); document.Blocks.Clear();
        var body = new Paragraph("BODY_OWNER");
        body.Runs.Add(endnote ? Run.EndnoteReference(id) : Run.FootnoteReference(id)); document.Blocks.Add(body);
        var options = endnote ? document.EndnoteNumbering : document.FootnoteNumbering;
        options.StartAt = 23; options.NumberFormat = NoteNumberFormat.Decimal;
        var rawMark = DocumentEmbeddedFontTests.Formatting() with
        { FontSizePt = 20, ColorHex = "#235F91", VerticalAlign = VerticalAlign.Baseline };
        var markerFormat = DocumentEmbeddedFontTests.Formatting(true) with
        { FontSizePt = 7, ColorHex = "#602B80", VerticalAlign = VerticalAlign.Superscript };
        var kind = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote;
        var marker = new Run(string.Empty, markerFormat)
        { NoteReferenceMark = kind, StyleId = "MarkerCharacter" };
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
            draft.IsVisible.Should().BeTrue(); draft.IsEnabled.Should().BeTrue(); draft.ShowRuler = false;
            TopLevel.GetTopLevel(draft).Should().BeSameAs(window);
            draft.Focus().Should().BeTrue(); Dispatcher.UIThread.RunJobs();
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(draft);
            draft.InsertText("AA"); AssertDraft("AA"); AssertAccepted();
            string.Concat(NoteReferenceMarkPaintingTests.Glyphs(draft.Render).Select(run => run.Text)).Should().Be("23AA");

            draft.FindNext("A").Should().BeTrue(); draft.SelectedText.Should().Be("A");
            Observe("first-find", draft);
            draft.FindNext("A").Should().BeTrue(); draft.SelectedText.Should().Be("A");
            Observe("second-find", draft);
            draft.InsertText("X"); Observe("replacement", draft);
            // Selecting the first A again would produce XA, even though both SelectedText values are A.
            AssertDraft("AX"); AssertAccepted();
            draft.Undo(); AssertDraft("AA"); AssertAccepted();
            draft.Redo(); AssertDraft("AX"); AssertAccepted();
            AssertParagraph(Content().Single(), "AX");
            owner.CanUndo.Should().BeTrue(); owner.Undo(); AssertParagraph(Content().Single(), "AA"); AssertAccepted();
            owner.Undo(); AssertParagraph(Content().Single(), string.Empty); AssertAccepted();
            owner.Redo(); AssertParagraph(Content().Single(), "AA"); AssertAccepted();
            owner.Redo(); AssertParagraph(Content().Single(), "AX"); AssertAccepted();
            document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(body);

            List<Paragraph> Content() => endnote ? document.Endnotes[id].Content : document.Footnotes[id].Content;
            void AssertAccepted()
            {
                Content().Should().BeEquivalentTo(draft.Document.Blocks.Cast<Paragraph>().ToArray(),
                    options => options.WithStrictOrdering(), "the live owner accepts every note edit immediately");
                Content().Should().OnlyContain(current => current.MarkFormatting == rawMark);
                foreach (var current in Content()) AssertParagraph(current, current.PlainText);
                body.PlainText.Should().Be(bodyPlainTextBefore);
                JsonSerializer.Serialize(new { body, footnote = document.Footnotes[900], endnote = document.Endnotes[901] })
                    .Should().Be(unrelatedBefore);
                document.Footnotes[900].PlainText.Should().Be("OTHER_FOOTNOTE");
                document.Endnotes[901].PlainText.Should().Be("OTHER_ENDNOTE");
                pane.GetVisualDescendants().OfType<Button>()
                    .Should().NotContain(button => button.IsVisible && Equals(button.Content, FreeWUiTextCatalog.NotesApply));
            }
            void AssertDraft(string text) => AssertParagraph(draft.Document.Blocks.OfType<Paragraph>().Single(), text);
            void AssertParagraph(Paragraph current, string text)
            {
                current.PlainText.Should().Be(text); current.MarkFormatting.Should().Be(rawMark);
                current.Runs[0].NoteReferenceMark.Should().Be(kind); current.Runs[0].Text.Should().BeEmpty();
                current.Runs.Should().ContainSingle(run => run.NoteReferenceMark != null).Which.Formatting.Should().Be(markerFormat);
                current.Runs[0].StyleId.Should().Be("MarkerCharacter");
                current.Runs.Where(run => run.Text.Length > 0).Should().OnlyContain(run => run.Formatting == rawMark
                    && run.StyleId == null && run.NoteReferenceMark == null);
            }
            void Observe(string stage, DocumentView editor)
            {
                if (Environment.GetEnvironmentVariable("FREEX_NOTE_MARKER_EVIDENCE") is not { Length: > 0 } directory) return;
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, (endnote ? "endnote" : "footnote") + "-repeat-find-" + stage + ".json"),
                    JsonSerializer.Serialize(new
                    {
                        endnote, editor.SelectedText,
                        paragraphs = editor.Document.Blocks.Cast<Paragraph>().Select(paragraph => new
                        {
                            paragraph.PlainText, paragraph.MarkFormatting,
                            runs = paragraph.Runs.Select(run => new { run.Text, run.Formatting, run.StyleId, run.NoteReferenceMark }),
                        }),
                    }, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        finally { window.Close(); }
    }, CancellationToken.None);
}
