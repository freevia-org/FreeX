using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewDocumentEdgeTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Control_home_and_end_reach_the_outer_table_edges(bool end)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(2, 1);
            table.Rows[0].Cells[0] = new TableCell("first")
                { VerticalMerge = VerticalMergeState.Restart };
            table.Rows[1].Cells[0] = new TableCell("hidden")
                { VerticalMerge = VerticalMergeState.Continue };
            doc.Blocks.Add(table);
            doc.Blocks.Add(new Paragraph("body"));
            if (end)
            {
                doc.Blocks.Reverse();
            }
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetBodySelectionForTest(end ? 0 : 1, 2, end ? 0 : 1, 2);
            view.SimulateKeyForTest(end ? Key.End : Key.Home, control: true);
            var caret = Assert.IsType<(int, int, int, int, int)>(view.CellCaretInfo);
            Assert.Equal(0, caret.Item2);
            Assert.Equal(end ? 5 : 0, caret.Item5);
            view.InsertText("!");
            Assert.Equal(end ? "first!" : "!first", table.Rows[0].Cells[0].Paragraphs[0].PlainText);
            Assert.Equal("hidden", table.Rows[1].Cells[0].Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Control_home_and_end_follow_nested_table_order(bool end)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var nested = Table.Create(1, 1);
            nested.Rows[0].Cells[0] = new TableCell("nested");
            var outer = Table.Create(1, 1);
            var cell = outer.Rows[0].Cells[0] = new TableCell("outer");
            cell.NestedTables.Add(nested);
            cell.NestedTableParagraphOffsets.Add(end ? 1 : 0);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInCell(0, 0, 0, 0, 2);
            view.SimulateKeyForTest(end ? Key.End : Key.Home, control: true);
            Assert.Equal(end ? 6 : 0, view.NestedCaretOffsetForTest);
            view.SimulateKeyForTest(end ? Key.Home : Key.End, control: true);
            Assert.Null(view.NestedCaretOffsetForTest);
            Assert.Equal(end ? 0 : 5, Assert.IsType<(int, int, int, int, int)>(view.CellCaretInfo).Item5);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Line_edge_in_wrapped_body_stays_on_the_visual_line(bool toStart)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var text = string.Concat(Enumerable.Repeat("word ", 150));
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph(text);
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetBodySelectionForTest(0, 183, 0, 183);
            var y = view.CaretTop;
            Assert.True(y > 0);
            view.MoveToLineEdge(toStart, extend: false);
            Assert.Equal(y, view.CaretTop, precision: 1);
            view.InsertText("!");
            var insertion = paragraph.PlainText.IndexOf('!');
            Assert.True(toStart ? insertion > 0 && insertion < 183 : insertion > 183 && insertion < text.Length);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Extending_to_visual_line_start_keeps_the_body_anchor()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var text = string.Concat(Enumerable.Repeat("word ", 150));
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var paragraph = new Paragraph(text);
            doc.Blocks.Add(paragraph);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.SetBodySelectionForTest(0, 183, 0, 183);
            view.MoveToLineEdge(toStart: true, extend: true);
            view.InsertText("!");
            var insertion = paragraph.PlainText.IndexOf('!');
            Assert.InRange(insertion, 1, 182);
            Assert.Equal(text[..insertion] + "!" + text[183..], paragraph.PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Line_edge_in_wrapped_cell_stays_in_its_paragraph(bool toStart)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell(string.Concat(Enumerable.Repeat("word ", 100)));
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInCell(doc.Blocks.IndexOf(table), 0, 0, 0, 183);
            var y = view.CaretTop;
            view.MoveToLineEdge(toStart, extend: false);
            Assert.Equal(y, view.CaretTop, precision: 1);
            var offset = Assert.IsType<(int, int, int, int, int)>(view.CellCaretInfo).Item5;
            Assert.True(toStart ? offset > 0 && offset < 183 : offset > 183 && offset < 500);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false, "Xta")]
    [InlineData(true, "AlX")]
    public async Task Extending_to_document_edge_preserves_the_original_anchor(bool toEnd, string expected)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Alpha"));
            doc.Blocks.Add(new Paragraph("Beta"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            if (toEnd) view.SetBodySelectionForTest(0, 2, 0, 2);
            else view.SetBodySelectionForTest(1, 2, 1, 2);
            Assert.True(view.MoveCaretToDocumentEdge(toEnd, extendSelection: true));
            view.InsertText("X");
            Assert.Equal(expected, Assert.IsType<Paragraph>(Assert.Single(doc.Blocks)).PlainText);
        });
        Assert.True(ran);
    }
}
