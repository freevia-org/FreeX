using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class HeaderFooterNamedStyleTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Paragraph_style_preview_cancel_commit_and_history_target_only_the_story(bool footer)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (doc, story, view) = Create(footer);
            var first = story.Paragraphs[0];
            var second = story.Paragraphs[1];
            first.StyleId = "Normal";
            view.PlaceCaretInHeaderFooter(footer, 0, 0);
            view.SimulateKeyForTest(Key.A, control: true);
            var selection = view.SelectedText;
            view.PreviewParagraphStyle("Heading1");
            Assert.Equal("Heading1", first.StyleId);
            Assert.Equal("Heading1", second.StyleId);
            Assert.Null(((Paragraph)doc.Blocks[0]).StyleId);
            view.PreviewParagraphStyle("Heading2");
            view.CancelParagraphStylePreview();
            Assert.Equal("Normal", first.StyleId);
            Assert.Null(second.StyleId);
            Assert.Equal(selection, view.SelectedText);

            view.PreviewParagraphStyle("Heading1");
            view.CommitParagraphStylePreview("Heading2");
            Assert.Equal("Heading2", first.StyleId);
            Assert.Equal("Heading2", second.StyleId);
            Assert.Equal(selection, view.SelectedText);
            view.Undo();
            Assert.Equal("Normal", first.StyleId);
            Assert.Null(second.StyleId);
            view.Redo();
            Assert.Equal("Heading2", first.StyleId);
            Assert.Equal("Heading2", second.StyleId);
            Assert.Null(((Paragraph)doc.Blocks[0]).StyleId);
        }));
    }

    [Fact]
    public async Task Editing_during_preview_restores_baseline_and_clear_is_undoable()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (doc, story, view) = Create(false);
            story.Paragraphs[0].StyleId = "Normal";
            view.PlaceCaretInHeaderFooter(false, 0, 0);
            view.PreviewParagraphStyle("Heading1");
            Assert.Equal("Heading1", story.Paragraphs[0].StyleId);
            view.InsertText("X");
            Assert.Equal("Normal", story.Paragraphs[0].StyleId);
            view.ClearParagraphStyle();
            Assert.Null(story.Paragraphs[0].StyleId);
            view.Undo();
            Assert.Equal("Normal", story.Paragraphs[0].StyleId);
            Assert.Null(((Paragraph)doc.Blocks[0]).StyleId);
        }));
    }

    [Fact]
    public async Task Locked_story_paragraph_is_not_previewed_or_changed()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (doc, story, view) = Create(false);
            story.Paragraphs[1].Runs.Clear();
            var locked = Run.PlainTextControl("locked");
            locked.Control = locked.Control! with { LockMode = ContentControlLockMode.ContentLocked };
            story.Paragraphs[1].Runs.Add(locked);
            view.PlaceCaretInHeaderFooter(false, 0, 0);
            view.SimulateKeyForTest(Key.A, control: true);
            view.PreviewParagraphStyle("Heading1");
            Assert.Equal("Heading1", story.Paragraphs[0].StyleId);
            Assert.Null(story.Paragraphs[1].StyleId);
            view.CommitParagraphStylePreview("Heading1");
            Assert.Equal("Heading1", story.Paragraphs[0].StyleId);
            Assert.Null(story.Paragraphs[1].StyleId);
            view.Undo();
            Assert.Null(story.Paragraphs[0].StyleId);
            Assert.Null(((Paragraph)doc.Blocks[0]).StyleId);
        }));
    }

    [Fact]
    public async Task Linked_style_on_selected_text_formats_only_the_selected_story()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (doc, story, view) = Create(true);
            doc.Styles["Linked"] = new DocumentStyle { Id = "Linked", Name = "Linked", LinkedStyleId = "LinkedChar" };
            doc.Styles["LinkedChar"] = new DocumentStyle
            {
                Id = "LinkedChar", Name = "Linked Char", Type = StyleType.Character,
                Run = new RunFormatting { Bold = true }
            };
            view.PlaceCaretInHeaderFooter(true, 0, 0);
            view.SimulateKeyForTest(Key.A, control: true);
            Assert.Equal("Linked", view.ApplyNamedStyle("Linked"));
            Assert.Null(story.Paragraphs[0].StyleId);
            Assert.All(story.Paragraphs.SelectMany(p => p.Runs), r => Assert.Equal("LinkedChar", r.StyleId));
            Assert.All(story.Paragraphs.SelectMany(p => p.Runs), r => Assert.True(r.Formatting.Bold));
            view.Undo();
            Assert.All(story.Paragraphs.SelectMany(p => p.Runs), r => Assert.Null(r.StyleId));
            Assert.Null(((Paragraph)doc.Blocks[0]).StyleId);
        }));
    }

    private static (TextDocument Document, HeaderFooter Story, DocumentView View) Create(bool footer)
    {
        var doc = TextDocument.CreateEmpty();
        var story = new HeaderFooter();
        story.Paragraphs.Clear();
        story.Paragraphs.Add(new Paragraph("first"));
        story.Paragraphs.Add(new Paragraph("second"));
        if (footer) doc.FinalSectionHeadersFooters.Footer = story;
        else doc.FinalSectionHeadersFooters.Header = story;
        var view = new DocumentView();
        view.LoadDocument(doc);
        view.Measure(new Size(816, 4000));
        return (doc, story, view);
    }
}
