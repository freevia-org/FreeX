using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHeaderFooterHyperlinkTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Selected_story_text_is_linked_and_undoable(bool footer, bool reverse)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, story) = Create(footer);
            Select(view, footer, reverse);
            view.InsertHyperlink("bcd", "https://example.test/");

            var paragraph = story.Paragraphs[0];
            Assert.Equal("abcdef", paragraph.PlainText);
            var linked = Assert.Single(paragraph.Runs, run => run.HyperlinkUrl == "https://example.test/");
            Assert.Equal("bcd", linked.Text);
            Assert.Equal("Strong", linked.StyleId);
            view.Undo();
            Assert.Equal("abcdef", story.Paragraphs[0].PlainText);
            Assert.DoesNotContain(story.Paragraphs[0].Runs, run => run.HyperlinkUrl is not null);
            view.Redo();
            Assert.Contains(story.Paragraphs[0].Runs, run => run.Text == "bcd" && run.HyperlinkUrl == "https://example.test/");
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Caret_inserts_link_and_changed_display_replaces_selection(bool footer)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, story) = Create(footer);
            view.PlaceCaretInHeaderFooter(footer, 0, 2);
            view.InsertHyperlink("X", "#Target");
            Assert.Equal("abXcdef", story.Paragraphs[0].PlainText);
            Assert.Contains(story.Paragraphs[0].Runs, run => run.Text == "X" && run.HyperlinkAnchor == "Target");
            view.Undo();
            Select(view, footer, false);
            view.InsertHyperlink("link", "https://example.test/");
            Assert.Equal("alinkef", story.Paragraphs[0].PlainText);
            Assert.Contains(story.Paragraphs[0].Runs, run => run.Text == "link" && run.HyperlinkUrl == "https://example.test/");
            view.Undo();
            Assert.Equal("abcdef", story.Paragraphs[0].PlainText);
        }));
    }

    [Fact]
    public async Task Protected_story_rejects_link_without_creating_an_undo_entry()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, story) = Create(false);
            view.SetProtection(ProtectionMode.ReadOnly);
            view.PlaceCaretInHeaderFooter(false, 0, 2);
            view.InsertHyperlink("X", "https://example.test/");
            Assert.Equal("abcdef", story.Paragraphs[0].PlainText);
            Assert.DoesNotContain(story.Paragraphs[0].Runs, run => run.HyperlinkUrl is not null);
        }));
    }

    private static void Select(DocumentView view, bool footer, bool reverse)
    {
        view.PlaceCaretInHeaderFooter(footer, 0, reverse ? 4 : 1);
        for (var i = 0; i < 3; i++)
            view.SimulateKeyForTest(reverse ? Key.Left : Key.Right, shift: true);
    }

    private static (DocumentView, HeaderFooter) Create(bool footer)
    {
        var story = new HeaderFooter();
        story.Paragraphs.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("abcdef") { StyleId = "Strong" });
        story.Paragraphs.Add(paragraph);
        var document = TextDocument.CreateEmpty();
        if (footer) document.FinalSectionHeadersFooters.Footer = story;
        else document.FinalSectionHeadersFooters.Header = story;
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(816, 4000));
        return (view, story);
    }
}
