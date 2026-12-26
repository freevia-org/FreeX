using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewPageNavigationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Print_layout_moves_to_adjacent_page_starts_and_document_edges(bool extend)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("First"));
            doc.Blocks.Add(new Paragraph("Second") { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
            doc.Blocks.Add(new Paragraph("Third") { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            Assert.Equal(3, view.PageCount);
            view.SetBodySelectionForTest(0, 2, 0, 2);
            view.SimulateKeyForTest(Key.PageDown, shift: extend);
            Assert.Equal(1, view.CaretPageIndex);
            if (extend) Assert.Contains("rst", view.SelectedText);
            else Assert.Empty(view.SelectedText);
            view.SimulateKeyForTest(Key.PageDown, shift: extend);
            Assert.Equal(2, view.CaretPageIndex);
            view.SimulateKeyForTest(Key.PageDown, shift: extend);
            if (extend)
                Assert.EndsWith("Third", view.SelectedText);
            else
            {
                view.InsertText("!");
                Assert.Equal("Third!", ((Paragraph)doc.Blocks[2]).PlainText);
            }
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Page_up_reaches_previous_page_start_and_preserves_shift_anchor()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("First"));
            doc.Blocks.Add(new Paragraph("Second") { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.SetBodySelectionForTest(1, 3, 1, 3);
            view.SimulateKeyForTest(Key.PageUp, shift: true);
            Assert.Equal(0, view.CaretPageIndex);
            Assert.Contains("First", view.SelectedText);
            Assert.EndsWith("Sec", view.SelectedText);
            view.InsertText("!");
            Assert.Equal("!ond", ((Paragraph)doc.Blocks[0]).PlainText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Shift_page_down_into_a_table_keeps_a_body_selection()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("First"));
            var table = Table.Create(100, 1);
            foreach (var row in table.Rows)
                row.Cells[0] = new TableCell("row text");
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            Assert.True(view.PageCount > 1);
            view.SetBodySelectionForTest(0, 2, 0, 2);
            view.SimulateKeyForTest(Key.PageDown, shift: true);
            Assert.Null(view.CellCaretInfo);
            Assert.Contains("rst", view.SelectedText);
            view.InsertText("!");
            Assert.All(table.Rows, row => Assert.Equal("row text", row.Cells[0].Paragraphs[0].PlainText));
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(DocumentViewMode.Draft)]
    [InlineData(DocumentViewMode.WebLayout)]
    public async Task Continuous_layout_moves_by_a_page_without_selecting_the_entire_document(DocumentViewMode mode)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph(string.Concat(Enumerable.Repeat("a line of words ", 2000))));
            var view = new DocumentView { ViewMode = mode };
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.SetBodySelectionForTest(0, 0, 0, 0);
            var start = view.CaretTop;
            view.SimulateKeyForTest(Key.PageDown, shift: true);
            Assert.True(view.CaretTop > start + 100);
            Assert.NotEmpty(view.SelectedText);
            Assert.True(view.SelectedText.Length < ((Paragraph)doc.Blocks[0]).PlainText.Length);
        });
        Assert.True(ran);
    }
}
