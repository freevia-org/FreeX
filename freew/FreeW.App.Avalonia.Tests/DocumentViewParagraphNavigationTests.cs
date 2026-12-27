using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewParagraphNavigationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Body_navigation_uses_paragraphs_and_preserves_shift_anchor(bool extend)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("First paragraph"));
            doc.Blocks.Add(new Paragraph("Second paragraph"));
            doc.Blocks.Add(new Paragraph("Third paragraph"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.SetBodySelectionForTest(1, 4, 1, 4);
            view.SimulateKeyForTest(Key.Up, control: true, shift: extend);
            if (extend) Assert.Equal("Seco", view.SelectedText);
            view.SimulateKeyForTest(Key.Up, control: true, shift: extend);
            if (extend) Assert.Contains("First paragraph", view.SelectedText);
            view.SimulateKeyForTest(Key.Down, control: true, shift: extend);
            if (extend) Assert.Equal("Seco", view.SelectedText);
            else Assert.Empty(view.SelectedText);
            view.InsertText("!");
            Assert.Equal(extend ? "!nd paragraph" : "!Second paragraph", ((Paragraph)doc.Blocks[1]).PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cell_navigation_uses_paragraphs_without_editing_other_cells(bool extend)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(1, 2);
            var cell = new TableCell("First");
            cell.Paragraphs.Add(new Paragraph("Second"));
            table.Rows[0].Cells[0] = cell;
            table.Rows[0].Cells[1] = new TableCell("Other");
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.PlaceCaretInCell(0, 0, 0, 1, 3);
            view.SimulateKeyForTest(Key.Up, control: true, shift: extend);
            Assert.Equal(0, view.CellCaretInfo!.Value.Offset);
            if (extend) Assert.Equal("Sec", view.SelectedText);
            view.SimulateKeyForTest(Key.Up, control: true, shift: extend);
            Assert.Equal(0, view.CellCaretInfo!.Value.ParaIdx);
            view.SimulateKeyForTest(Key.Down, control: true, shift: extend);
            Assert.Equal(1, view.CellCaretInfo!.Value.ParaIdx);
            if (extend) Assert.Equal("Sec", view.SelectedText);
            Assert.Equal("Other", table.Rows[0].Cells[1].Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nested_cell_navigation_uses_paragraphs_and_keeps_selection(bool extend)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var outer = Table.Create(1, 1);
            var nested = Table.Create(1, 1);
            var cell = new TableCell("First");
            cell.Paragraphs.Add(new Paragraph("Second"));
            nested.Rows[0].Cells[0] = cell;
            outer.Rows[0].Cells[0].NestedTables.Add(nested);
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            var start = view.NestedCaretStopsForTest.First(stop => stop.Text == "Second" && stop.Offset == 3);
            Assert.True(view.PlaceNestedCaretForTest(start.Point));
            view.SimulateKeyForTest(Key.Up, control: true, shift: extend);
            Assert.Equal("Second", view.NestedCaretTextForTest);
            Assert.Equal(0, view.NestedCaretOffsetForTest);
            if (extend) Assert.Equal("Sec", view.SelectedText);
            view.SimulateKeyForTest(Key.Up, control: true, shift: extend);
            Assert.Equal("First", view.NestedCaretTextForTest);
            view.SimulateKeyForTest(Key.Down, control: true, shift: extend);
            Assert.Equal("Second", view.NestedCaretTextForTest);
            if (extend) Assert.Equal("Sec", view.SelectedText);
        });
        Assert.True(ran);
    }
    [Fact]
    public async Task Shift_navigation_across_cells_can_reverse_to_original_text_anchor()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(1, 3);
            table.Rows[0].Cells[0] = new TableCell("First");
            table.Rows[0].Cells[1] = new TableCell("Second");
            table.Rows[0].Cells[2] = new TableCell("Third");
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.PlaceCaretInCell(0, 0, 0, 0, 2);
            view.SimulateKeyForTest(Key.Down, control: true, shift: true);
            Assert.Equal(1, view.SelectedCellRange!.Value.MaxCol);
            view.SimulateKeyForTest(Key.Down, control: true, shift: true);
            Assert.Equal(2, view.SelectedCellRange!.Value.MaxCol);
            view.SimulateKeyForTest(Key.Up, control: true, shift: true);
            Assert.Equal(1, view.SelectedCellRange!.Value.MaxCol);
            view.SimulateKeyForTest(Key.Up, control: true, shift: true);
            Assert.Null(view.SelectedCellRange);
            Assert.Equal(0, view.CellCaretInfo!.Value.Col);
            Assert.Equal("Fi", view.SelectedText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Shift_navigation_treats_body_table_boundaries_as_a_unit()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Before"));
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("Cell");
            doc.Blocks.Add(table);
            doc.Blocks.Add(new Paragraph("After"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.SetBodySelectionForTest(0, 2, 0, 2);
            view.SimulateKeyForTest(Key.Down, control: true, shift: true);
            view.SimulateKeyForTest(Key.Down, control: true, shift: true);
            view.SimulateKeyForTest(Key.Down, control: true, shift: true);
            Assert.Contains("After", ((Paragraph)doc.Blocks[2]).PlainText);
            view.SimulateKeyForTest(Key.Up, control: true, shift: true);
            view.SimulateKeyForTest(Key.Up, control: true, shift: true);
            view.SimulateKeyForTest(Key.Up, control: true, shift: true);
            Assert.Equal("Be", view.SelectedText);
            Assert.Equal("Cell", table.Rows[0].Cells[0].Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Nested_cell_shift_navigation_restores_original_anchor_after_crossing_cells()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var outer = Table.Create(1, 1);
            var nested = Table.Create(1, 2);
            nested.Rows[0].Cells[0] = new TableCell("First");
            nested.Rows[0].Cells[0].Paragraphs.Add(new Paragraph("Middle"));
            nested.Rows[0].Cells[1] = new TableCell("Last");
            outer.Rows[0].Cells[0].NestedTables.Add(nested);
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            var start = view.NestedCaretStopsForTest.First(stop => stop.Text == "First" && stop.Offset == 2);
            Assert.True(view.PlaceNestedCaretForTest(start.Point));
            view.SimulateKeyForTest(Key.Down, control: true, shift: true);
            Assert.Equal("Middle", view.NestedCaretTextForTest);
            view.SimulateKeyForTest(Key.Down, control: true, shift: true);
            Assert.Equal("Last", view.NestedCaretTextForTest);
            view.SimulateKeyForTest(Key.Up, control: true, shift: true);
            Assert.Equal("Middle", view.NestedCaretTextForTest);
            view.SimulateKeyForTest(Key.Up, control: true, shift: true);
            Assert.Equal("First", view.NestedCaretTextForTest);
            Assert.Equal("Fi", view.SelectedText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Table_only_document_keeps_caret_at_editable_edges()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("Cell");
            doc.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.PlaceCaretInCell(0, 0, 0, 0, 0);
            view.SimulateKeyForTest(Key.Up, control: true);
            Assert.Equal(0, view.CellCaretInfo!.Value.Offset);
            view.SimulateKeyForTest(Key.Down, control: true);
            Assert.Equal(4, view.CellCaretInfo!.Value.Offset);
        });
        Assert.True(ran);
    }

}
