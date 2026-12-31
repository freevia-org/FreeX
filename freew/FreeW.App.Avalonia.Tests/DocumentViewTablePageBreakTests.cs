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
