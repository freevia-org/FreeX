using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewCellDocumentEdgeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Control_home_and_end_from_cell_reach_body_edges_without_adding_undo(bool end)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var before = new Paragraph("Before");
            var after = new Paragraph("After");
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("Target");
            doc.Blocks.Add(before);
            doc.Blocks.Add(table);
            doc.Blocks.Add(after);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));

            view.SetBodySelectionForTest(0, 0, 0, 0);
            view.InsertText("!");
            view.PlaceCaretInCell(1, 0, 0, 0, 3);
            view.SimulateKeyForTest(end ? Key.End : Key.Home, control: true);
            Assert.Null(view.CellCaretInfo);
            Assert.Empty(view.SelectedText);
            Assert.Equal("!Before", Assert.IsType<Paragraph>(doc.Blocks[0]).PlainText);
            view.InsertText("X");
            Assert.Equal(end ? "AfterX" : "X!Before",
                Assert.IsType<Paragraph>(doc.Blocks[end ? 2 : 0]).PlainText);
            view.Undo();

            // Navigation must leave the preceding edit as the next undo entry.
            view.Undo();
            Assert.Equal("Before", Assert.IsType<Paragraph>(doc.Blocks[0]).PlainText);
            Assert.Equal("Target", Assert.IsType<Table>(doc.Blocks[1]).Rows[0].Cells[0].PlainText);
            Assert.Equal("After", Assert.IsType<Paragraph>(doc.Blocks[2]).PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Control_home_and_end_from_cell_reach_outer_table_edges(bool end)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(2, 1);
            table.Rows[0].Cells[0] = new TableCell("First");
            table.Rows[1].Cells[0] = new TableCell("Last");
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInCell(0, end ? 0 : 1, 0, 0, 2);
            view.SimulateKeyForTest(end ? Key.End : Key.Home, control: true);
            var caret = Assert.IsType<(int, int, int, int, int)>(view.CellCaretInfo);
            Assert.Equal(end ? 1 : 0, caret.Item2);
            Assert.Equal(end ? 4 : 0, caret.Item5);
        });
        Assert.True(ran);
    }
}
