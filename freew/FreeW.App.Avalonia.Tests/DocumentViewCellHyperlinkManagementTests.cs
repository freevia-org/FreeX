using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewCellHyperlinkManagementTests
{
    [Fact]
    public async Task Edit_tip_remove_and_undo_target_the_complete_cell_link()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, table) = Create();
            view.PlaceCaretInCell(0, 0, 0, 0, 2);
            Assert.Equal("https://old.example/", view.HyperlinkTargetAtCaret());
            Assert.Equal("Acme", view.HyperlinkDisplayTextAtCaret());
            Assert.Equal("old tip", view.HyperlinkTooltipAtCaret());
            view.EditHyperlink("#Target");
            Assert.Equal("#Target", view.HyperlinkTargetAtCaret());
            Assert.Equal("old tip", view.HyperlinkTooltipAtCaret());
            view.SetHyperlinkTooltip(" new tip ");
            Assert.Equal("new tip", view.HyperlinkTooltipAtCaret());
            view.RemoveHyperlink();
            Assert.Null(view.HyperlinkTargetAtCaret());
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            Assert.Equal("Acme tail", paragraph.PlainText);
            Assert.DoesNotContain(paragraph.Runs, run => run.HyperlinkAnchor is not null || run.HyperlinkUrl is not null);
            Assert.Equal("body", ((Paragraph)document.Blocks[1]).PlainText);
            view.Undo();
            view.PlaceCaretInCell(0, 0, 0, 0, 2);
            Assert.Equal("#Target", view.HyperlinkTargetAtCaret());
            Assert.Equal("new tip", view.HyperlinkTooltipAtCaret());
            view.Redo();
            view.PlaceCaretInCell(0, 0, 0, 0, 2);
            Assert.Null(view.HyperlinkTargetAtCaret());
        }));
    }

    [Fact]
    public async Task Display_edit_replaces_only_the_link_and_is_undoable()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, _, table) = Create();
            view.SetCellTextSelectionForTest(0, 0, 0, 0, 3, 0, 0, 0, 1);
            Assert.Equal("Acme", view.HyperlinkDisplayTextAtCaret());
            view.EditHyperlink("https://new.example/", "New");
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            Assert.Equal("New tail", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => run.Text == "New" && run.HyperlinkUrl == "https://new.example/"
                && run.HyperlinkTooltip == "old tip");
            view.Undo();
            Assert.Equal("Acme tail", table.Rows[0].Cells[0].PlainText);
            view.Redo();
            Assert.Equal("New tail", table.Rows[0].Cells[0].PlainText);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cross_cell_and_readonly_operations_do_not_edit_any_story(bool locked)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, table) = Create();
            if (locked)
            {
                view.SetProtection(ProtectionMode.ReadOnly);
                view.PlaceCaretInCell(0, 0, 0, 0, 2);
            }
            else
                view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 1, 2);
            view.EditHyperlink("https://new.example/");
            view.SetHyperlinkTooltip("new");
            view.RemoveHyperlink();
            Assert.Equal("body", ((Paragraph)document.Blocks[1]).PlainText);
            Assert.Contains(table.Rows[0].Cells[0].Paragraphs[0].Runs,
                run => run.HyperlinkUrl == "https://old.example/" && run.HyperlinkTooltip == "old tip");
            Assert.Equal("other", table.Rows[0].Cells[1].PlainText);
        }));
    }

    [Fact]
    public async Task Display_edit_preserves_revision_provenance_by_refusing_replacement()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, _, table) = Create();
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs[0].Revision = RevisionKind.Inserted;
            paragraph.Runs[0].RevisionAuthor = "Reviewer";
            view.PlaceCaretInCell(0, 0, 0, 0, 1);
            view.EditHyperlink("https://new.example/", "Replacement");
            Assert.Equal("Acme tail", paragraph.PlainText);
            Assert.Equal(RevisionKind.Inserted, paragraph.Runs[0].Revision);
            Assert.Equal("Reviewer", paragraph.Runs[0].RevisionAuthor);
            Assert.Equal("https://old.example/", paragraph.Runs[0].HyperlinkUrl);
        }));
    }

    [Fact]
    public async Task Link_edits_preserve_linked_and_adjacent_character_styles_through_history()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, _, table) = Create();
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs[0].StyleId = "LinkFirst";
            paragraph.Runs[1].StyleId = "LinkSecond";
            paragraph.Runs[2].StyleId = "Adjacent";
            view.PlaceCaretInCell(0, 0, 0, 0, 1);
            view.EditHyperlink("https://new.example/");
            void AssertStyles()
            {
                Assert.Contains(paragraph.Runs, run => run.Text == "Ac" && run.StyleId == "LinkFirst");
                Assert.Contains(paragraph.Runs, run => run.Text == "me" && run.StyleId == "LinkSecond");
                Assert.Contains(paragraph.Runs, run => run.Text == " tail" && run.StyleId == "Adjacent");
            }
            AssertStyles();
            view.Undo();
            AssertStyles();
            view.Redo();
            AssertStyles();
        }));
    }

    [Fact]
    public async Task Tracked_display_replacement_is_refused_without_an_undo_entry()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, table) = Create();
            view.MoveCaretToBlockForTest(1, 4);
            view.InsertText("X");
            view.ToggleTrackChanges();
            view.PlaceCaretInCell(0, 0, 0, 0, 1);
            view.EditHyperlink("https://new.example/", "Replacement");
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            Assert.Equal("Acme tail", paragraph.PlainText);
            Assert.Contains(paragraph.Runs, run => run.HyperlinkUrl == "https://old.example/");
            view.Undo();
            Assert.Equal("body", ((Paragraph)document.Blocks[1]).PlainText);
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unrelated_nested_or_move_revision_prevents_lossy_link_edit(bool move)
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var (view, document, table) = Create();
            var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
            var adjacent = paragraph.Runs[2];
            if (move)
                adjacent.MoveRevisionId = 42;
            else
                adjacent.NestedRevision = new NestedRevisionInfo(RevisionKind.Inserted, "Reviewer", null);
            view.MoveCaretToBlockForTest(1, 4);
            view.InsertText("X");
            view.PlaceCaretInCell(0, 0, 0, 0, 1);
            view.EditHyperlink("https://new.example/");
            view.SetHyperlinkTooltip("new");
            view.RemoveHyperlink();
            Assert.Contains(paragraph.Runs, run => run.HyperlinkUrl == "https://old.example/");
            Assert.Same(adjacent, paragraph.Runs[2]);
            view.Undo();
            Assert.Equal("body", ((Paragraph)document.Blocks[1]).PlainText);
            Assert.Equal(move ? 42 : null, adjacent.MoveRevisionId);
            Assert.Equal(move ? null : "Reviewer", adjacent.NestedRevision?.Author);
        }));
    }

    private static (DocumentView, TextDocument, Table) Create()
    {
        var table = Table.Create(1, 2);
        var paragraph = table.Rows[0].Cells[0].Paragraphs[0];
        paragraph.Runs.Clear();
        paragraph.Runs.Add(new Run("Ac") { HyperlinkUrl = "https://old.example/", HyperlinkTooltip = "old tip" });
        paragraph.Runs.Add(new Run("me") { HyperlinkUrl = "https://old.example/", HyperlinkTooltip = "old tip" });
        paragraph.Runs.Add(new Run(" tail"));
        table.Rows[0].Cells[1] = new TableCell("other");
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(table);
        document.Blocks.Add(new Paragraph("body"));
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(800, 2000));
        return (view, document, table);
    }
}
