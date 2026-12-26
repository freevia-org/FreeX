using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Input;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewManualLineBreakTests
{
    [Fact]
    public async Task Body_manual_breaks_create_lines_without_creating_paragraphs()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("First\nSecond\n"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            var text = view.BuildPdfContent().Pages.SelectMany(page => page.Ops).OfType<PdfText>().ToArray();
            Assert.True(text.Single(op => op.Text == "First").Y > text.Single(op => op.Text == "Second").Y);
            view.MoveCaretToBlockForTest(0, 5);
            view.SimulateKeyForTest(Key.Enter, shift: true);
            Assert.Single(doc.Blocks);
            Assert.Equal("First\n\nSecond\n", ((Paragraph)doc.Blocks[0]).PlainText);
            view.Undo();
            Assert.Equal("First\nSecond\n", ((Paragraph)doc.Blocks[0]).PlainText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Nested_cell_manual_breaks_remain_editable()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var outer = Table.Create(1, 1);
            var nested = Table.Create(1, 1);
            nested.Rows[0].Cells[0] = new TableCell("First\nSecond");
            outer.Rows[0].Cells[0].NestedTables.Add(nested);
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            var stop = view.NestedCaretStopsForTest.First(item => item.Text == "First\nSecond" && item.Offset == 2);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            view.SimulateKeyForTest(Key.Enter, shift: true);
            Assert.Equal("Fi\nrst\nSecond", nested.Rows[0].Cells[0].Paragraphs[0].PlainText);
            view.Undo();
            Assert.Equal("First\nSecond", nested.Rows[0].Cells[0].Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }
}
