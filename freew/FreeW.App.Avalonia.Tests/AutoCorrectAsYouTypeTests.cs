using System.Threading;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class AutoCorrectAsYouTypeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutoCorrect_and_undo_work_in_header_and_footer(bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var story = new HeaderFooter("I teh");
            if (footer) doc.FinalSectionHeadersFooters.Footer = story;
            else doc.FinalSectionHeadersFooters.Header = story;
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new global::Avalonia.Size(816, 4000));
            view.PlaceCaretInHeaderFooter(footer, 0, 5);
            view.SimulateTextInputForTest(" ");
            string Text() => (footer ? doc.FinalSectionHeadersFooters.Footer : doc.FinalSectionHeadersFooters.Header)!.PlainText;
            Assert.Equal("I the ", Text());
            Assert.Equal(6, view.HeaderFooterCaretInfo!.Value.Offset);
            view.Undo();
            Assert.Equal("I teh", Text());
        });
        Assert.True(ran);
    }

    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task AutoCorrect_and_undo_work_inside_a_table_cell()
    {
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var table = Table.Create(1, 2);
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.PlaceCaretInCell(0, 0, 0, 0, 0);
            view.SimulateTextInputForTest("I teh ");
            table.Rows[0].Cells[0].PlainText.Should().Be("I the ");
            table.Rows[0].Cells[1].PlainText.Should().BeEmpty();
            view.Undo();
            table.Rows[0].Cells[0].PlainText.Should().Be("I teh");
            view.Redo();
            table.Rows[0].Cells[0].PlainText.Should().Be("I the ");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AutoFormat_list_and_link_are_applied_to_the_target_cell()
    {
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var table = Table.Create(1, 2);
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.AutoCorrectOptions = AutoCorrectOptions.AllOff;
            view.PlaceCaretInCell(0, 0, 0, 0, 0);
            view.SimulateTextInputForTest("* ");
            table.Rows[0].Cells[0].Paragraphs[0].Formatting.ListKind.Should().Be(ListKind.Bullet);
            view.Undo();
            table.Rows[0].Cells[0].Paragraphs[0].Formatting.ListKind.Should().Be(ListKind.None);
            table.Rows[0].Cells[0].PlainText.Should().Be("*");
            view.PlaceCaretInCell(0, 0, 1, 0, 0);
            view.SimulateTextInputForTest("see http://example.com ");
            table.Rows[0].Cells[1].Paragraphs[0].Runs
                .Should().Contain(r => r.HyperlinkUrl != null && r.Text == "http://example.com");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AutoLink_preserves_punctuation_outside_the_link_in_a_cell()
    {
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var table = Table.Create(1, 1);
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.AutoCorrectOptions = AutoCorrectOptions.AllOff;
            view.PlaceCaretInCell(0, 0, 0, 0, 0);
            view.SimulateTextInputForTest("see https://example.com. ");
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.PlainText.Should().Be("See https://example.com. ");
            paragraph.Runs.Where(r => r.HyperlinkUrl is not null)
                .Select(r => r.Text).Should().Equal("https://example.com");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Cell_autocorrection_tracks_only_the_new_text()
    {
        await Session.Dispatch(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("Hello ");
            document.Blocks.Add(table);
            var view = new DocumentView { RevisionAuthor = "Reviewer" };
            view.LoadDocument(document);
            view.PlaceCaretInCell(0, 0, 0, 0, 6);
            view.ToggleTrackChanges();
            view.SimulateTextInputForTest("\"");
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.PlainText.Should().Be("Hello “");
            paragraph.Runs.Where(r => r.Revision == RevisionKind.Inserted)
                .Select(r => r.Text).Should().Equal("“");
            view.RejectAllRevisions();
            paragraph.PlainText.Should().Be("Hello ");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task AutoCorrect_replaces_typo_through_live_text_input()
    {
        string? text = null;
        await Session.Dispatch(() =>
        {
            var view = NewEditor();
            view.SimulateTextInputForTest("I teh ");
            text = view.Document.PlainText;
        }, CancellationToken.None);

        text.Should().Be("I the ");
    }

    [Fact]
    public async Task AutoFormat_converts_ordinal_suffix_to_superscript()
    {
        Run? superscript = null;
        await Session.Dispatch(() =>
        {
            var view = NewEditor();
            view.AutoCorrectOptions = AutoCorrectOptions.AllOff;
            view.SimulateTextInputForTest("1st ");
            superscript = view.Document.Blocks
                .OfType<Paragraph>()
                .SelectMany(paragraph => paragraph.Runs)
                .FirstOrDefault(run => run.Formatting.VerticalAlign == VerticalAlign.Superscript);
        }, CancellationToken.None);

        superscript.Should().NotBeNull();
        superscript!.Text.Should().Be("st");
    }

    [Fact]
    public async Task AutoFormat_text_outcomes_match_the_shared_Wpf_contract()
    {
        string? text = null;
        (string? Url, string? LinkedText)? link = null;
        await Session.Dispatch(() =>
        {
            var view = NewEditor();
            view.AutoCorrectOptions = AutoCorrectOptions.AllOff;
            view.SimulateTextInputForTest("\"hi\" 1/2 ");
            text = view.Document.PlainText;

            view = NewEditor();
            view.AutoCorrectOptions = AutoCorrectOptions.AllOff;
            view.SimulateTextInputForTest("see http://example.com ");
            var linkedRun = view.Document.Blocks
                .OfType<Paragraph>()
                .SelectMany(paragraph => paragraph.Runs)
                .FirstOrDefault(run => run.HyperlinkUrl is not null);
            if (linkedRun is not null)
                link = (linkedRun.HyperlinkUrl, linkedRun.Text);
        }, CancellationToken.None);

        text.Should().Be("“hi” ½ ");
        link.Should().NotBeNull();
        link!.Value.Url.Should().StartWith("http://example.com");
        link.Value.LinkedText.Should().Be("http://example.com");
    }

    [Fact]
    public async Task AutoFormat_marker_is_one_undo_unit_and_following_typing_is_separate()
    {
        (ListKind Kind, string Text)? result = null;
        await Session.Dispatch(() =>
        {
            var view = NewEditor();
            view.AutoCorrectOptions = AutoCorrectOptions.AllOff;
            view.SimulateTextInputForTest("* ");
            var paragraph = view.Document.Blocks.OfType<Paragraph>().Single();
            result = (paragraph.Formatting.ListKind, paragraph.PlainText);

            view.Undo();
            paragraph.Formatting.ListKind.Should().Be(ListKind.None);
            paragraph.PlainText.Should().Be("*");
            view.Redo();
            paragraph.Formatting.ListKind.Should().Be(ListKind.Bullet);
            paragraph.PlainText.Should().BeEmpty();

            view.SimulateTextInputForTest("item");
            view.Undo();
            paragraph.Formatting.ListKind.Should().Be(ListKind.Bullet);
            paragraph.PlainText.Should().BeEmpty();
            view.Undo();
            paragraph.Formatting.ListKind.Should().Be(ListKind.None);
            paragraph.PlainText.Should().Be("*");
        }, CancellationToken.None);

        result.Should().Be((ListKind.Bullet, string.Empty));
    }

    private static DocumentView NewEditor()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph());
        var view = new DocumentView();
        view.LoadDocument(document);
        return view;
    }
}
