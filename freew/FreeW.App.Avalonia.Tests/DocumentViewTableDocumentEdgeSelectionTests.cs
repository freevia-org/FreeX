using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewTableDocumentEdgeSelectionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Shift_paragraph_navigation_preserves_the_cell_anchor(bool end)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Before"));
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("Target");
            doc.Blocks.Add(table);
            doc.Blocks.Add(new Paragraph("After"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.PlaceCaretInCell(1, 0, 0, 0, 3);
            view.SimulateKeyForTest(end ? Key.End : Key.Home, control: true, shift: true);
            var original = view.SelectedText;
            view.SimulateKeyForTest(end ? Key.Up : Key.Down, control: true, shift: true);
            Assert.Equal(end ? "get\n" : "Tar", view.SelectedText);
            view.SimulateKeyForTest(end ? Key.Down : Key.Up, control: true, shift: true);
            Assert.Equal(original, view.SelectedText);
            var (_, ranges) = view.GetSelectionRichSnapshot();
            var target = Assert.Single(ranges, r => ReferenceEquals(r.Paragraph, table.Rows[0].Cells[0].Paragraphs[0]));
            Assert.Equal(end ? 3 : 0, target.StartOffset);
            Assert.Equal(end ? 6 : 3, target.EndOffset);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Shift_line_edge_continues_the_table_selection(bool end)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Before"));
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("Target");
            doc.Blocks.Add(table);
            doc.Blocks.Add(new Paragraph("After"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.PlaceCaretInCell(1, 0, 0, 0, 3);
            view.SimulateKeyForTest(end ? Key.End : Key.Home, control: true, shift: true);
            var original = view.SelectedText;
            view.SimulateKeyForTest(end ? Key.Home : Key.End, shift: true);
            Assert.Equal(end ? "get\n" : "\nTar", view.SelectedText);
            view.SimulateKeyForTest(end ? Key.End : Key.Home, shift: true);
            Assert.Equal(original, view.SelectedText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Shift_page_navigation_preserves_the_cell_anchor(bool end)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Before"));
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("Target");
            doc.Blocks.Add(table);
            doc.Blocks.Add(new Paragraph("After") { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            Assert.Equal(2, view.PageCount);
            view.PlaceCaretInCell(1, 0, 0, 0, 3);
            view.SimulateKeyForTest(end ? Key.End : Key.Home, control: true, shift: true);
            var original = view.SelectedText;
            view.SimulateKeyForTest(end ? Key.PageUp : Key.PageDown, shift: true);
            Assert.NotEqual(original, view.SelectedText);
            Assert.NotEmpty(view.SelectedText);
            var (_, ranges) = view.GetSelectionRichSnapshot();
            var target = Assert.Single(ranges, r => ReferenceEquals(r.Paragraph, table.Rows[0].Cells[0].Paragraphs[0]));
            // Page navigation crosses the anchor to the adjacent page's start.
            Assert.Equal(end ? 0 : 3, target.StartOffset);
            Assert.Equal(end ? 3 : 6, target.EndOffset);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Shift_vertical_retains_the_original_cell_anchor_and_horizontal_position(bool end)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Before"));
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("Target");
            doc.Blocks.Add(table);
            doc.Blocks.Add(new Paragraph("After"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInCell(1, 0, 0, 0, 3);
            view.SimulateKeyForTest(end ? Key.End : Key.Home, control: true, shift: true);
            var original = view.SelectedText;
            view.SimulateKeyForTest(end ? Key.Up : Key.Down, shift: true);
            Assert.NotEqual(original, view.SelectedText);
            Assert.NotEmpty(view.SelectedText);
            view.SimulateKeyForTest(end ? Key.Down : Key.Up, shift: true);
            Assert.Equal(original, view.SelectedText);
            var (_, ranges) = view.GetSelectionRichSnapshot();
            var target = Assert.Single(ranges, r => ReferenceEquals(r.Paragraph, table.Rows[0].Cells[0].Paragraphs[0]));
            Assert.Equal(end ? 3 : 0, target.StartOffset);
            Assert.Equal(end ? 6 : 3, target.EndOffset);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Shift_arrow_moves_the_active_end_without_losing_the_cell_anchor(bool end)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Before"));
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("Target");
            doc.Blocks.Add(table);
            doc.Blocks.Add(new Paragraph("After"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInCell(1, 0, 0, 0, 3);
            view.SimulateKeyForTest(end ? Key.End : Key.Home, control: true, shift: true);
            view.SimulateKeyForTest(end ? Key.Left : Key.Right, shift: true);
            Assert.Equal(end ? "get\nAfte" : "efore\nTar", view.SelectedText);
            var (_, ranges) = view.GetSelectionRichSnapshot();
            var target = Assert.Single(ranges, r => ReferenceEquals(r.Paragraph, table.Rows[0].Cells[0].Paragraphs[0]));
            Assert.Equal(end ? 3 : 0, target.StartOffset);
            Assert.Equal(end ? 6 : 3, target.EndOffset);
            view.SimulateKeyForTest(end ? Key.Right : Key.Left, shift: true);
            Assert.Equal(end ? "get\nAfter" : "Before\nTar", view.SelectedText);
            view.SimulateKeyForTest(end ? Key.Left : Key.Right, shift: true, control: true);
            Assert.Equal(end ? "get\n" : "Tar", view.SelectedText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true, "get\nAfter", "TarX", "Before")]
    [InlineData(false, "Before\nA\tB\nC\tTar", "Xget", null)]
    public async Task Document_edge_selection_copies_and_replaces_only_selected_cell_text(
        bool end, string expectedSelection, string expectedCell, string? before)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Before"));
            var table = Table.Create(2, 2);
            table.Rows[0].Cells[0] = new TableCell("A");
            table.Rows[0].Cells[1] = new TableCell("B");
            table.Rows[1].Cells[0] = new TableCell("C");
            table.Rows[1].Cells[1] = new TableCell("Target");
            doc.Blocks.Add(table);
            doc.Blocks.Add(new Paragraph("After"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInCell(1, 1, 1, 0, 3);
            view.SimulateKeyForTest(end ? Key.End : Key.Home, control: true, shift: true);
            Assert.Equal(expectedSelection, view.SelectedText);
            var (snapshot, ranges) = view.GetSelectionRichSnapshot();
            Assert.Same(doc, snapshot);
            var targetRange = Assert.Single(ranges, range =>
                ReferenceEquals(range.Paragraph, table.Rows[1].Cells[1].Paragraphs[0]));
            Assert.Equal(end ? 3 : 0, targetRange.StartOffset);
            Assert.Equal(end ? 6 : 3, targetRange.EndOffset);
            Assert.Null(targetRange.WholeTable);
            var native = FreeW.App.Presentation.Editing.FreeWClipboardApplicationWorkflow
                .BuildSelectionNativeDocument(snapshot, ranges);
            Assert.NotNull(native);
            Assert.DoesNotContain("Target", string.Join("\n", native!.Blocks.OfType<Paragraph>().Select(p => p.PlainText)));
            view.InsertText("X");
            var result = Assert.Single(doc.Blocks.OfType<Table>());
            Assert.Equal(expectedCell, result.Rows[1].Cells[1].Paragraphs[0].PlainText);
            Assert.Equal(end ? "A" : "", result.Rows[0].Cells[0].Paragraphs[0].PlainText);
            if (before is not null) Assert.Equal(before, Assert.IsType<Paragraph>(doc.Blocks[0]).PlainText);
            else Assert.DoesNotContain(doc.Blocks.OfType<Paragraph>(), p => p.PlainText == "Before");
            if (!end) Assert.Equal("After", Assert.IsType<Paragraph>(doc.Blocks[^1]).PlainText);
            view.Undo();
            Assert.Equal("Target", Assert.Single(doc.Blocks.OfType<Table>()).Rows[1].Cells[1].Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Nested_cell_selection_keeps_the_original_caret_when_reversing_edges(bool end)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("Nested");
            var outer = Table.Create(1, 1);
            var cell = outer.Rows[0].Cells[0] = new TableCell("Outer");
            cell.NestedTables.Add(inner);
            cell.NestedTableParagraphOffsets.Add(1);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Before"));
            doc.Blocks.Add(outer);
            doc.Blocks.Add(new Paragraph("After"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            var stop = view.NestedCaretStopsForTest.First(s => s.Text == "Nested" && s.Offset == 3);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            view.SimulateKeyForTest(end ? Key.End : Key.Home, control: true, shift: true);
            Assert.Equal(end ? "ted\nAfter" : "Before\nOuter\nNes", view.SelectedText);
            view.SimulateKeyForTest(end ? Key.Home : Key.End, control: true, shift: true);
            Assert.Equal(end ? "Before\nOuter\nNes" : "ted\nAfter", view.SelectedText);
            view.InsertText("X");
            var result = Assert.Single(doc.Blocks.OfType<Table>());
            var nested = Assert.Single(result.Rows[0].Cells[0].NestedTables);
            Assert.Equal(end ? "Xted" : "NesX", nested.Rows[0].Cells[0].Paragraphs[0].PlainText);
            Assert.Equal(end ? "" : "Outer", result.Rows[0].Cells[0].Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(Key.Left, 2)]
    [InlineData(Key.Right, -1)]
    public async Task Arrow_collapse_does_not_select_or_replace_the_whole_table(Key key, int expectedOffset)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var table = Table.Create(1, 1);
            table.Rows[0].Cells[0] = new TableCell("Target");
            doc.Blocks.Add(table);
            doc.Blocks.Add(new Paragraph("After"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            view.PlaceCaretInCell(0, 0, 0, 0, 2);
            view.SimulateKeyForTest(Key.End, control: true, shift: true);
            view.SimulateKeyForTest(key);
            Assert.Equal("", view.SelectedText);
            if (expectedOffset >= 0)
                Assert.Equal(expectedOffset, Assert.IsType<(int, int, int, int, int)>(view.CellCaretInfo).Item5);
            view.InsertText("!");
            Assert.Equal(key == Key.Left ? "Ta!rget" : "Target", table.Rows[0].Cells[0].Paragraphs[0].PlainText);
        });
        Assert.True(ran);
    }
}
