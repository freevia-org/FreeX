using System.Linq;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTablePageBreakTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Page_break_from_cell_is_after_the_root_table_and_undoable(bool nested)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (document, table, view) = CreateTableDocument(nested);
            PlaceInTable(view, nested);
            view.InsertPageBreak();

            Assert.Same(table, document.Blocks[1]);
            var pageBreak = Assert.IsType<Paragraph>(document.Blocks[2]);
            Assert.True(pageBreak.Formatting.PageBreakBefore);
            Assert.Equal("following", Assert.IsType<Paragraph>(document.Blocks[3]).PlainText);

            view.Undo();
            Assert.Equal(3, document.Blocks.Count);
            Assert.Same(table, document.Blocks[1]);
            Assert.Equal("following", Assert.IsType<Paragraph>(document.Blocks[2]).PlainText);
            view.Redo();
            Assert.True(Assert.IsType<Paragraph>(document.Blocks[2]).Formatting.PageBreakBefore);
            Assert.Same(table, document.Blocks[1]);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Page_break_from_cell_respects_read_only_protection()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (document, table, view) = CreateTableDocument(false);
            PlaceInTable(view, false);
            view.SetProtection(ProtectionMode.ReadOnly);
            view.InsertPageBreak();
            Assert.Equal(3, document.Blocks.Count);
            Assert.Same(table, document.Blocks[1]);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Page_break_from_table_is_rejected_when_tracking_is_enabled_or_forced(bool forced, bool nested)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (document, table, view) = CreateTableDocument(nested);
            PlaceInTable(view, nested);
            if (forced)
                view.SetProtection(ProtectionMode.TrackChangesOnly);
            else
                Assert.True(view.ToggleTrackChanges());

            view.InsertPageBreak();
            var inserted = Assert.IsType<Paragraph>(document.Blocks[2]);
            Assert.True(inserted.Formatting.PageBreakBefore);
            Assert.Equal(RevisionKind.Inserted, inserted.MarkRevision);
            Assert.Same(table, document.Blocks[1]);

            if (forced)
                view.SetProtection(ProtectionMode.None);
            Assert.True(view.RejectAllRevisions());
            Assert.Equal(3, document.Blocks.Count);
            Assert.Same(table, document.Blocks[1]);
            Assert.Equal("following", Assert.IsType<Paragraph>(document.Blocks[2]).PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Undo_restores_cell_caret_at_document_end_or_before_another_table(bool nested, bool adjacentTable)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (document, table, view) = CreateTableDocument(nested);
            document.Blocks.RemoveAt(2);
            if (adjacentTable)
                document.Blocks.Add(Table.Create(1, 1));
            PlaceInTable(view, nested);
            view.InsertPageBreak();
            var inserted = Assert.IsType<Paragraph>(document.Blocks[2]);
            view.Undo();
            Assert.Same(table, document.Blocks[1]);
            view.Redo();
            Assert.Same(inserted, document.Blocks[2]);
            view.Undo();
            view.InsertText("X");
            var cell = table.Rows[0].Cells[0];
            Assert.Equal("Xtarget",
                nested ? cell.NestedTables[0].Rows[0].Cells[0].Paragraphs[0].PlainText
                    : cell.Paragraphs[0].PlainText);
            if (adjacentTable)
                Assert.IsType<Table>(document.Blocks[2]);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Typing_after_redo_targets_the_body_break_not_the_table(bool nested)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (document, table, view) = CreateTableDocument(nested);
            PlaceInTable(view, nested);
            view.InsertPageBreak();
            var inserted = Assert.IsType<Paragraph>(document.Blocks[2]);
            view.Undo();
            view.Redo();
            view.InsertText("X");

            Assert.Equal("X", inserted.PlainText);
            var cell = table.Rows[0].Cells[0];
            Assert.Equal("target", nested ? cell.NestedTables[0].Rows[0].Cells[0].Paragraphs[0].PlainText
                : cell.Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task History_restores_table_selection_and_leaves_other_story(bool nested, bool footer)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (document, table, view) = CreateTableDocument(nested);
            if (nested)
            {
                var start = view.NestedCaretStopsForTest.First(stop => stop.Text == "target" && stop.Offset == 1);
                var end = view.NestedCaretStopsForTest.First(stop => stop.Text == "target" && stop.Offset == 4);
                Assert.True(view.PlaceNestedCaretForTest(start.Point));
                Assert.True(view.PlaceNestedCaretForTest(end.Point, extend: true));
            }
            else
                view.SetCellTextSelectionForTest(1, 0, 0, 0, 1, 0, 0, 0, 4);

            Assert.Equal("arg", view.SelectedText);
            view.InsertPageBreak();
            var inserted = Assert.IsType<Paragraph>(document.Blocks[2]);

            // History may be invoked after navigating to a different story.
            view.PlaceCaretInHeaderFooter(footer);
            Assert.NotNull(view.HeaderFooterCaretInfo);
            view.Undo();
            Assert.Null(view.HeaderFooterCaretInfo);
            Assert.Equal("arg", view.SelectedText);
            Assert.Same(table, document.Blocks[1]);

            view.PlaceCaretInHeaderFooter(!footer);
            Assert.NotNull(view.HeaderFooterCaretInfo);
            view.Redo();
            Assert.Null(view.HeaderFooterCaretInfo);
            view.InsertText("X");
            Assert.Equal("X", inserted.PlainText);
            var cell = table.Rows[0].Cells[0];
            Assert.Equal("target", nested ? cell.NestedTables[0].Rows[0].Cells[0].Paragraphs[0].PlainText
                : cell.Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }

    private static (TextDocument Document, Table Table, DocumentView View) CreateTableDocument(bool nested)
    {
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0] = new TableCell(nested ? "outer" : "target");
        if (nested)
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("target");
            table.Rows[0].Cells[0].NestedTables.Add(inner);
        }
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("preceding"));
        document.Blocks.Add(table);
        document.Blocks.Add(new Paragraph("following"));
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 4000));
        return (document, table, view);
    }

    private static void PlaceInTable(DocumentView view, bool nested)
    {
        if (nested)
        {
            var stop = view.NestedCaretStopsForTest.First(item => item.Text == "target" && item.Offset == 0);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
        }
        else
        {
            view.PlaceCaretInCell(1, 0, 0, 0, 0);
        }
    }
}
