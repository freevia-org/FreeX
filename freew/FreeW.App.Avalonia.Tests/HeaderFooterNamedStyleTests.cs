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

    [Fact]
    public async Task Cancelled_preview_does_not_seed_the_document_catalog()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (doc, story, view) = Create(false);
            Assert.False(doc.Styles.ContainsKey("NoSpacing"));
            view.PlaceCaretInHeaderFooter(false, 0, 0);
            view.PreviewParagraphStyle("NoSpacing");
            Assert.Equal("NoSpacing", story.Paragraphs[0].StyleId);
            view.CancelParagraphStylePreview();
            Assert.Null(story.Paragraphs[0].StyleId);
            Assert.False(doc.Styles.ContainsKey("NoSpacing"));
        }));
    }

    [Fact]
    public async Task Linked_preview_formats_only_selected_text_and_restores_original_runs()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (doc, story, view) = Create(false);
            doc.Styles["Linked"] = new DocumentStyle { Id = "Linked", Name = "Linked", LinkedStyleId = "LinkedChar" };
            doc.Styles["LinkedChar"] = new DocumentStyle
            {
                Id = "LinkedChar", Name = "Linked Char", Type = StyleType.Character,
                Run = new RunFormatting { Bold = true }
            };
            var original = story.Paragraphs[0].Runs[0];
            view.PlaceCaretInHeaderFooter(false, 0, 0);
            view.SimulateKeyForTest(Key.Right, shift: true);
            view.SimulateKeyForTest(Key.Right, shift: true);
            Assert.Equal("fi", view.SelectedText);
            view.PreviewParagraphStyle("Linked");
            Assert.Null(story.Paragraphs[0].StyleId);
            Assert.Equal("fi", story.Paragraphs[0].Runs.Single(r => r.StyleId == "LinkedChar").Text);
            Assert.True(story.Paragraphs[0].Runs.Single(r => r.StyleId == "LinkedChar").Formatting.Bold);
            view.PreviewParagraphStyle("Normal");
            Assert.Equal("Normal", story.Paragraphs[0].StyleId);
            view.CancelParagraphStylePreview();
            Assert.Null(story.Paragraphs[0].StyleId);
            Assert.Same(original, story.Paragraphs[0].Runs[0]);
            Assert.Equal("fi", view.SelectedText);
        }));
    }

    [Fact]
    public async Task Tracked_linked_style_records_format_revision_and_undo_restores_it()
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
            view.ToggleTrackChanges();
            view.PlaceCaretInHeaderFooter(true, 0, 0);
            view.SimulateKeyForTest(Key.Right, shift: true);
            Assert.Equal("Linked", view.ApplyNamedStyle("Linked"));
            var styled = story.Paragraphs[0].Runs.Single(r => r.StyleId == "LinkedChar");
            Assert.NotNull(styled.FormatRevision);
            Assert.False(styled.FormatRevision!.PreviousFormatting.Bold);
            view.Undo();
            Assert.All(story.Paragraphs[0].Runs, run => Assert.Null(run.FormatRevision));
            view.Redo();
            Assert.NotNull(story.Paragraphs[0].Runs.Single(r => r.StyleId == "LinkedChar").FormatRevision);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tracked_style_identity_only_resolves_to_original_or_new_style(bool accept)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (doc, story, view) = Create(false);
            doc.Styles["Linked"] = new DocumentStyle { Id = "Linked", Name = "Linked", LinkedStyleId = "LinkedChar" };
            doc.Styles["LinkedChar"] = new DocumentStyle
            {
                Id = "LinkedChar", Name = "Linked Char", Type = StyleType.Character,
                Run = RunFormatting.Default
            };
            var paragraph = story.Paragraphs[0];
            paragraph.StyleId = "Normal";
            paragraph.Runs[0].StyleId = "OldChar";
            view.ToggleTrackChanges();
            view.PlaceCaretInHeaderFooter(false, 0, 0);
            view.SimulateKeyForTest(Key.Right, shift: true);
            Assert.Equal("Linked", view.ApplyNamedStyle("Linked"));
            var run = paragraph.Runs.Single(r => r.StyleId == "LinkedChar");
            Assert.True(run.FormatRevision!.HasPreviousStyleId);
            Assert.Equal("OldChar", run.FormatRevision.PreviousStyleId);
            var entry = RevisionList.Enumerate(doc).Single(e => ReferenceEquals(e.Run, run));
            Assert.True(accept ? RevisionList.Accept(doc, entry) : RevisionList.Reject(doc, entry));
            Assert.Equal(accept ? "LinkedChar" : "OldChar", run.StyleId);

            view.PlaceCaretInHeaderFooter(false, 0, 0);
            Assert.Equal("Heading1", view.ApplyNamedStyle("Heading1"));
            Assert.True(paragraph.ParagraphFormatRevision!.HasPreviousStyleId);
            Assert.Equal("Normal", paragraph.ParagraphFormatRevision.PreviousStyleId);
            var paragraphEntry = RevisionList.Enumerate(doc).Single(e =>
                ReferenceEquals(e.Paragraph, paragraph) && e.Run is null && e.Kind == RevisionEntryKind.Formatting);
            Assert.True(accept ? RevisionList.Accept(doc, paragraphEntry) : RevisionList.Reject(doc, paragraphEntry));
            Assert.Equal(accept ? "Heading1" : "Normal", paragraph.StyleId);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Typing_preserves_named_style_and_tracked_formatting_until_rejected(bool footer)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (doc, story, view) = Create(footer);
            doc.Styles["Linked"] = new DocumentStyle { Id = "Linked", Name = "Linked", LinkedStyleId = "LinkedChar" };
            doc.Styles["LinkedChar"] = new DocumentStyle
            {
                Id = "LinkedChar", Name = "Linked Char", Type = StyleType.Character,
                Run = new RunFormatting { Bold = true }
            };
            var paragraph = story.Paragraphs[0];
            paragraph.Runs[0].StyleId = "OldChar";
            view.ToggleTrackChanges();
            view.PlaceCaretInHeaderFooter(footer, 0, 0);
            view.SimulateKeyForTest(Key.Right, shift: true);
            Assert.Equal("Linked", view.ApplyNamedStyle("Linked"));
            view.PlaceCaretInHeaderFooter(footer, 0, 5);
            view.InsertText("X");

            Run Styled() => paragraph.Runs.Single(r => r.StyleId == "LinkedChar");
            Assert.NotNull(Styled().FormatRevision);
            view.Undo();
            Assert.NotNull(Styled().FormatRevision);
            view.Redo();
            var styled = Styled();
            Assert.NotNull(styled.FormatRevision);
            var entry = RevisionList.Enumerate(doc).Single(e => ReferenceEquals(e.Run, styled));
            Assert.True(RevisionList.Reject(doc, entry));
            Assert.Equal("OldChar", styled.StyleId);
            Assert.False(styled.Formatting.Bold);
            Assert.Contains("X", paragraph.PlainText);
        }));
    }

    [Fact]
    public async Task Typing_keeps_distinct_literal_run_style_and_hyperlink_metadata()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (_, story, view) = Create(false);
            var paragraph = story.Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("one") { StyleId = "First", HyperlinkUrl = "https://example.com/one", HyperlinkTooltip = "one" });
            paragraph.Runs.Add(new Run("two") { StyleId = "Second", HyperlinkUrl = "https://example.com/two", HyperlinkTooltip = "two" });
            view.PlaceCaretInHeaderFooter(false, 0, 6);
            view.InsertText("X");
            var first = paragraph.Runs.Single(r => r.StyleId == "First");
            var second = paragraph.Runs.Single(r => r.StyleId == "Second");
            Assert.Equal("one", first.Text);
            Assert.Equal("two", second.Text);
            Assert.Equal("https://example.com/one", first.HyperlinkUrl);
            Assert.Equal("https://example.com/two", second.HyperlinkUrl);
            Assert.Equal("one", first.HyperlinkTooltip);
            Assert.Equal("two", second.HyperlinkTooltip);
            view.Undo();
            Assert.Equal("onetwo", paragraph.PlainText);
            view.Redo();
            Assert.Equal("onetwoX", paragraph.PlainText);
            Assert.Equal(2, paragraph.Runs.Count(r => r.StyleId is "First" or "Second"));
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
