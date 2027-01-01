using System.Linq;
using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTableColumnBreakTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Column_break_from_cell_round_trips_and_restores_caret_on_history(bool nested)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (document, table, view) = CreateTableDocument(nested);
            PlaceInTable(view, nested);
            view.InsertColumnBreak();

            Assert.Same(table, document.Blocks[1]);
            var columnBreak = Assert.IsType<Paragraph>(document.Blocks[2]);
            Assert.True(Assert.Single(columnBreak.Runs).IsColumnBreak);
            Assert.Equal("following", Assert.IsType<Paragraph>(document.Blocks[3]).PlainText);

            using var stream = new System.IO.MemoryStream();
            DocxWriter.Write(document, stream);
            stream.Position = 0;
            var reopened = DocxReader.Read(stream);
            Assert.True(Assert.Single(Assert.IsType<Paragraph>(reopened.Blocks[2]).Runs,
                run => run.IsColumnBreak).IsColumnBreak);

            view.Undo();
            Assert.Equal(3, document.Blocks.Count);
            view.InsertText("X");
            var cell = table.Rows[0].Cells[0];
            Assert.Equal("Xtarget", nested ? cell.NestedTables[0].Rows[0].Cells[0].Paragraphs[0].PlainText
                : cell.Paragraphs[0].PlainText);
            var (redoDocument, redoTable, redoView) = CreateTableDocument(nested);
            PlaceInTable(redoView, nested);
            redoView.InsertColumnBreak();
            var redoBreak = Assert.IsType<Paragraph>(redoDocument.Blocks[2]);
            redoView.Undo();
            redoView.Redo();
            redoView.InsertText("Y");
            Assert.Equal("Y", redoBreak.PlainText);
            var redoCell = redoTable.Rows[0].Cells[0];
            Assert.Equal("target", nested ? redoCell.NestedTables[0].Rows[0].Cells[0].Paragraphs[0].PlainText
                : redoCell.Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Column_break_respects_protection_and_tracking(bool nested)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var (document, table, view) = CreateTableDocument(nested);
            PlaceInTable(view, nested);
            view.SetProtection(ProtectionMode.ReadOnly);
            view.InsertColumnBreak();
            Assert.Equal(3, document.Blocks.Count);
            view.SetProtection(ProtectionMode.TrackChangesOnly);
            view.InsertColumnBreak();
            var inserted = Assert.IsType<Paragraph>(document.Blocks[2]);
            Assert.True(Assert.Single(inserted.Runs).IsColumnBreak);
            Assert.Equal(RevisionKind.Inserted, inserted.MarkRevision);
            view.SetProtection(ProtectionMode.None);
            Assert.True(view.RejectAllRevisions());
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
            view.PlaceCaretInCell(1, 0, 0, 0, 0);
    }
}
