using FreeW.App.Avalonia.Editing;
using FreeW.Core.IO;
using FreeW.Core.Model;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;
using Avalonia.Input;
using System.IO;

namespace FreeW.App.Avalonia.Tests;

public sealed class NestedTableEditingTests
{
    [Fact]
    public async Task AutoCorrect_and_undo_target_the_nested_cell()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("I teh");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var end = view.NestedCaretStopsForTest.Single(s => s.Text == "I teh" && s.Offset == 5).Point;
            view.PlaceNestedCaretForTest(end).Should().BeTrue();
            view.SimulateTextInputForTest(" ");
            inner.Rows[0].Cells[0].PlainText.Should().Be("I the ");
            view.Undo();
            inner.Rows[0].Cells[0].PlainText.Should().Be("I teh");
            view.Redo();
            inner.Rows[0].Cells[0].PlainText.Should().Be("I the ");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task AutoFormat_list_targets_the_nested_paragraph()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("*");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var end = view.NestedCaretStopsForTest.Single(s => s.Text == "*" && s.Offset == 1).Point;
            view.PlaceNestedCaretForTest(end).Should().BeTrue();
            view.SimulateTextInputForTest(" ");
            inner.Rows[0].Cells[0].Paragraphs[0].Formatting.ListKind.Should().Be(ListKind.Bullet);
            outer.Rows[0].Cells[0].Paragraphs[0].Formatting.ListKind.Should().Be(ListKind.None);
            view.Undo();
            inner.Rows[0].Cells[0].PlainText.Should().Be("*");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Top_level_cell_range_can_be_copied_and_cut()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var table = Table.Create(2, 3);
            for (var r = 0; r < 2; r++)
                for (var c = 0; c < 3; c++)
                    table.Rows[r].Cells[c] = new TableCell($"cell{r}{c}");
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(table);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            view.SetCellBlockSelection(0, 1, 1, 0, 0);
            view.SelectedText.Should().Be("cell00\tcell01\ncell10\tcell11");
            view.GetTableClipboardSelection()!.Rows[0].Cells.Should().HaveCount(2);
            view.TryDeleteSelection().Should().BeTrue();
            table.Rows[0].Cells[0].PlainText.Should().BeEmpty();
            table.Rows[1].Cells[1].PlainText.Should().BeEmpty();
            table.Rows[0].Cells[2].PlainText.Should().Be("cell02");
            view.Undo();
            table.Rows[0].Cells[0].PlainText.Should().Be("cell00");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Nested_cell_range_clipboard_retains_table_structure_and_pastes_back()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(2, 3);
            for (var r = 0; r < 2; r++)
                for (var c = 0; c < 3; c++)
                    inner.Rows[r].Cells[c] = new TableCell($"cell{r}{c}");
            inner.Rows[0].Cells[0].ShadingColorHex = "#123456";
            inner.Rows[0].Cells[0].Paragraphs[0].Runs[0].Formatting = RunFormatting.Default with { Bold = true };
            var child = Table.Create(1, 1);
            inner.Rows[1].Cells[1].NestedTables.Add(child);
            inner.Rows[1].Cells[1].NestedTableParagraphOffsets.Add(1);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var first = view.NestedCaretStopsForTest.Single(s => s.Text == "cell00" && s.Offset == 0).Point;
            var last = view.NestedCaretStopsForTest.Single(s => s.Text == "cell11" && s.Offset == 0).Point;
            view.PlaceNestedCaretForTest(last).Should().BeTrue();
            view.PlaceNestedCaretForTest(first, extend: true).Should().BeTrue();
            view.SelectedText.Should().Be("cell00\tcell01\ncell10\tcell11");
            var slice = view.GetTableClipboardSelection()!;
            var native = FreeWClipboardApplicationWorkflow.BuildTableSelectionNativeDocument(document, slice);
            var rich = FreeWClipboardApplicationWorkflow.BuildTableSelectionRichDocument(document, slice);
            ((Table)rich.Blocks[0]).Rows[0].Cells[0].Paragraphs[0].Runs[0].Formatting.Bold.Should().BeTrue();
            using var stream = new MemoryStream();
            DocxWriter.Write(native, stream);
            stream.Position = 0;
            var saved = (Table)DocxReader.Read(stream).Blocks[0];
            saved.Rows.Should().HaveCount(2);
            saved.Rows[0].Cells.Should().HaveCount(2);
            saved.Rows[0].Cells[0].ShadingColorHex.Should().Be("#123456");
            saved.Rows[1].Cells[1].NestedTables.Should().HaveCount(1);

            var destination = view.NestedCaretStopsForTest.Single(s => s.Text == "cell02" && s.Offset == 0).Point;
            view.PlaceNestedCaretForTest(destination).Should().BeTrue();
            view.PasteKeepSourceFormatting(native).Should().BeTrue();
            inner.Rows[0].Cells[2].NestedTables.Should().HaveCount(1);
            inner.Rows[0].Cells[2].NestedTables[0].Rows[0].Cells.Should().HaveCount(2);
            view.Undo();
            inner.Rows[0].Cells[2].NestedTables.Should().BeEmpty();
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public void Clipboard_slice_preserves_a_vertical_merge_origin_above_the_selection()
    {
        var table = Table.Create(3, 3);
        table.Rows[0].Cells[1] = new TableCell("origin") { VerticalMerge = VerticalMergeState.Restart };
        table.Rows[1].Cells[1] = new TableCell("") { VerticalMerge = VerticalMergeState.Continue };
        table.Rows[2].Cells[1] = new TableCell("") { VerticalMerge = VerticalMergeState.Continue };
        var slice = TableClipboardSlice.Create(table, 1, 2, 1, 1)!;
        slice.Rows.Should().HaveCount(2);
        slice.Rows[0].Cells[0].PlainText.Should().Be("origin");
        slice.Rows[0].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Restart);
        slice.Rows[1].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Continue);
        slice.Rows[0].Cells[0].PlainText.Should().NotBeNull();
    }

    [Fact]
    public async Task Rich_paste_in_nested_cell_tracks_insertions_and_deletions()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = new TableCell("old text");
            inner.Rows[0].Cells[0] = cell;
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var start = view.NestedCaretStopsForTest.Single(s => s.Text == "old text" && s.Offset == 0).Point;
            var end = view.NestedCaretStopsForTest.Single(s => s.Text == "old text" && s.Offset == 3).Point;
            view.PlaceNestedCaretForTest(start).Should().BeTrue();
            view.PlaceNestedCaretForTest(end, extend: true).Should().BeTrue();
            view.ToggleTrackChanges().Should().BeTrue();
            var source = TextDocument.CreateEmpty();
            source.Blocks.Clear();
            var paragraph = new Paragraph("new");
            paragraph.Runs[0].Formatting = RunFormatting.Default with { Bold = true };
            source.Blocks.Add(paragraph);
            source.Blocks.Add(new Paragraph("next"));
            view.PasteKeepSourceFormatting(source).Should().BeTrue();
            cell.Paragraphs.SelectMany(p => p.Runs).Should().Contain(r => r.Revision == RevisionKind.Deleted);
            cell.Paragraphs.SelectMany(p => p.Runs).Should().Contain(r =>
                r.Text == "new" && r.Revision == RevisionKind.Inserted && r.Formatting.Bold);
            cell.Paragraphs[0].MarkRevision.Should().Be(RevisionKind.Inserted);
            view.Undo();
            cell.PlainText.Should().Be("old text");
            cell.Paragraphs.SelectMany(p => p.Runs).Should().OnlyContain(r => r.Revision == RevisionKind.None);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Rich_paste_in_nested_cell_preserves_runs_tables_and_undo()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = new TableCell("Head REPLACE tail");
            var existing = Table.Create(1, 1);
            cell.NestedTables.Add(existing);
            cell.NestedTableParagraphOffsets.Add(1);
            inner.Rows[0].Cells[0] = cell;
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var start = view.NestedCaretStopsForTest.Single(s => s.Text == "Head REPLACE tail" && s.Offset == 5).Point;
            var end = view.NestedCaretStopsForTest.Single(s => s.Text == "Head REPLACE tail" && s.Offset == 12).Point;
            view.PlaceNestedCaretForTest(start).Should().BeTrue();
            view.PlaceNestedCaretForTest(end, extend: true).Should().BeTrue();

            var source = TextDocument.CreateEmpty();
            source.Blocks.Clear();
            var bold = new Paragraph("bold");
            bold.Runs[0].Formatting = RunFormatting.Default with { Bold = true };
            source.Blocks.Add(bold);
            source.Blocks.Add(Table.Create(1, 2));
            source.Blocks.Add(new Paragraph("Second"));
            view.PasteKeepSourceFormatting(source).Should().BeTrue();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("Head bold", "Second tail");
            cell.Paragraphs[0].Runs.Should().Contain(r => r.Text == "bold" && r.Formatting.Bold);
            cell.NestedTables.Should().HaveCount(2);
            cell.NestedTables[1].Should().BeSameAs(existing);
            cell.NestedTableParagraphOffsets.Should().Equal(1, 2);
            view.Undo();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("Head REPLACE tail");
            cell.NestedTables.Should().Equal(existing);
            cell.NestedTableParagraphOffsets.Should().Equal(1);
            view.Redo();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("Head bold", "Second tail");
            cell.NestedTables.Should().HaveCount(2);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Nested_cell_range_delete_tracks_revisions_and_undoes()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 2);
            inner.Rows[0].Cells[0] = new TableCell("left");
            inner.Rows[0].Cells[1] = new TableCell("right");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var left = view.NestedCaretStopsForTest.Single(s => s.Text == "left" && s.Offset == 0).Point;
            var right = view.NestedCaretStopsForTest.Single(s => s.Text == "right" && s.Offset == 0).Point;
            view.PlaceNestedCaretForTest(left).Should().BeTrue();
            view.PlaceNestedCaretForTest(right, extend: true).Should().BeTrue();
            view.ToggleTrackChanges().Should().BeTrue();
            view.TryDeleteSelection().Should().BeTrue();
            foreach (var cell in inner.Rows[0].Cells)
                cell.Paragraphs[0].Runs.Should().Contain(r => r.Revision == RevisionKind.Deleted);
            view.Undo();
            foreach (var cell in inner.Rows[0].Cells)
                cell.Paragraphs[0].Runs.Should().OnlyContain(r => r.Revision == RevisionKind.None);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nested_cell_range_copy_and_replacement_are_grouped(bool replace)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(2, 3);
            for (var r = 0; r < 2; r++)
                for (var c = 0; c < 3; c++)
                    inner.Rows[r].Cells[c] = new TableCell($"cell{r}{c}");
            var child = Table.Create(1, 1);
            inner.Rows[1].Cells[1].NestedTables.Add(child);
            inner.Rows[1].Cells[1].NestedTableParagraphOffsets.Add(1);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var first = view.NestedCaretStopsForTest.Single(s => s.Text == "cell00" && s.Offset == 0).Point;
            var last = view.NestedCaretStopsForTest.Single(s => s.Text == "cell11" && s.Offset == 0).Point;
            view.PlaceNestedCaretForTest(last).Should().BeTrue();
            view.PlaceNestedCaretForTest(first, extend: true).Should().BeTrue();
            view.SelectedText.Should().Be("cell00\tcell01\ncell10\tcell11");
            view.ToggleBold();
            inner.Rows[0].Cells[0].Paragraphs[0].Runs.Should().OnlyContain(r => r.Formatting.Bold);
            inner.Rows[1].Cells[1].Paragraphs[0].Runs.Should().OnlyContain(r => r.Formatting.Bold);
            inner.Rows[0].Cells[2].Paragraphs[0].Runs.Should().NotContain(r => r.Formatting.Bold);
            if (replace) view.InsertText("replacement");
            else view.TryDeleteSelection().Should().BeTrue();
            inner.Rows[0].Cells[0].PlainText.Should().Be(replace ? "replacement" : "");
            inner.Rows[1].Cells[1].PlainText.Should().Be("");
            inner.Rows[1].Cells[1].NestedTables.Should().BeEmpty();
            inner.Rows[0].Cells[2].PlainText.Should().Be("cell02");
            view.Undo();
            inner.Rows[0].Cells[0].PlainText.Should().Be("cell00");
            inner.Rows[1].Cells[1].NestedTables.Should().ContainSingle().Which.Should().BeSameAs(child);
            inner.Rows[1].Cells[1].NestedTableParagraphOffsets.Should().Equal(1);
            view.Redo();
            inner.Rows[0].Cells[0].PlainText.Should().Be(replace ? "replacement" : "");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Nested_cell_range_formatting_targets_only_selected_cells_and_undoes_as_a_group()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(3, 3);
            for (var r = 0; r < 3; r++)
                for (var c = 0; c < 3; c++)
                    inner.Rows[r].Cells[c] = new TableCell($"cell{r}{c}");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var first = view.NestedCaretStopsForTest.Single(s => s.Text == "cell00" && s.Offset == 0).Point;
            var last = view.NestedCaretStopsForTest.Single(s => s.Text == "cell11" && s.Offset == 0).Point;
            view.PlaceNestedCaretForTest(last).Should().BeTrue();
            view.PlaceNestedCaretForTest(first, extend: true).Should().BeTrue();

            view.SetCellShading("#123456");
            view.SetCaretCellAlignment(TableCellVerticalAlignment.Bottom, TextAlignment.Center);
            view.SetCaretCellTextDirection(CellTextDirection.Rotate90);
            view.SetCellBorders(CellBorderEdges.Outside);
            for (var r = 0; r < 3; r++)
                for (var c = 0; c < 3; c++)
                {
                    var cell = inner.Rows[r].Cells[c];
                    if (r < 2 && c < 2)
                    {
                        cell.ShadingColorHex.Should().Be("#123456");
                        cell.VerticalAlignment.Should().Be(TableCellVerticalAlignment.Bottom);
                        cell.Paragraphs[0].Formatting.Alignment.Should().Be(TextAlignment.Center);
                        cell.TextDirection.Should().Be(CellTextDirection.Rotate90);
                        (cell.Borders!.Top is not null).Should().Be(r == 0);
                        (cell.Borders.Bottom is not null).Should().Be(r == 1);
                        (cell.Borders.Left is not null).Should().Be(c == 0);
                        (cell.Borders.Right is not null).Should().Be(c == 1);
                    }
                    else
                    {
                        cell.ShadingColorHex.Should().BeNull();
                        cell.Borders.Should().BeNull();
                        cell.TextDirection.Should().Be(CellTextDirection.Horizontal);
                    }
                }
            view.Undo();
            view.Undo();
            view.Undo();
            view.Undo();
            inner.Rows[0].Cells[0].ShadingColorHex.Should().BeNull();
            inner.Rows[1].Cells[1].Borders.Should().BeNull();
            inner.Rows[1].Cells[1].TextDirection.Should().Be(CellTextDirection.Horizontal);
            outer.Rows[0].Cells[0].ShadingColorHex.Should().BeNull();
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Nested_rectangular_cell_merge_is_undoable(bool reverse)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(2, 2);
            inner.Rows[0].Cells[0] = new TableCell("first");
            inner.Rows[0].Cells[1] = new TableCell("second");
            inner.Rows[1].Cells[0] = new TableCell("third");
            inner.Rows[1].Cells[1] = new TableCell("fourth");
            var middle = Table.Create(1, 1);
            middle.Rows[0].Cells[0].NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(middle);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));

            var first = view.NestedCaretStopsForTest.Single(s => s.Text == "first" && s.Offset == 0).Point;
            var last = view.NestedCaretStopsForTest.Single(s => s.Text == "fourth" && s.Offset == 0).Point;
            view.PlaceNestedCaretForTest(reverse ? last : first).Should().BeTrue();
            view.PlaceNestedCaretForTest(reverse ? first : last, extend: true).Should().BeTrue();
            view.MergeSelectedCells();
            inner.Rows[0].Cells.Should().HaveCount(1);
            inner.Rows[0].Cells[0].GridSpan.Should().Be(2);
            inner.Rows[0].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Restart);
            inner.Rows[1].Cells.Should().HaveCount(1);
            inner.Rows[1].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Continue);
            outer.Rows[0].Cells.Should().HaveCount(1);
            view.Undo();
            inner.Rows[0].Cells.Should().HaveCount(2);
            inner.Rows[1].Cells.Should().HaveCount(2);
            inner.Rows[0].Cells[1].PlainText.Should().Be("second");
            view.Redo();
            inner.Rows[0].Cells[0].GridSpan.Should().Be(2);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Erase_nested_border_merges_only_inner_cells_and_preserves_content(bool deep)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 2);
            var left = new TableCell("left");
            var right = new TableCell("right");
            left.NestedTables.Add(Table.Create(1, 1));
            left.NestedTableParagraphOffsets.Add(0);
            right.NestedTables.Add(Table.Create(1, 1));
            right.NestedTableParagraphOffsets.Add(1);
            right.Paragraphs[0].Runs[0].Formatting = RunFormatting.Default with { Bold = true };
            inner.Rows[0].Cells[0] = left;
            inner.Rows[0].Cells[1] = right;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var root = Table.Create(1, 2);
            root.Rows[0].Cells[0] = outerCell;
            if (deep)
            {
                var middleCell = new TableCell("middle");
                middleCell.NestedTables.Add(root);
                root = Table.Create(1, 1);
                root.Rows[0].Cells[0] = middleCell;
            }
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(root);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var last = view.NestedCaretStopsForTest.Single(stop => stop.Text == "right" && stop.Offset == 0).Point;
            view.PlaceNestedCaretForTest(last).Should().BeTrue();
            view.EraseTableBorderAtCaret();
            inner.Rows[0].Cells.Should().Equal(left, right);
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "left" && stop.Offset == 1).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.EraseTableBorderAtCaret();
            inner.Rows[0].Cells.Should().ContainSingle().Which.Should().BeSameAs(left);
            left.GridSpan.Should().Be(2);
            left.Paragraphs.Select(p => p.PlainText).Should().Equal("left", "right");
            left.Paragraphs[1].Runs[0].Formatting.Bold.Should().BeTrue();
            left.NestedTables.Should().HaveCount(2);
            left.NestedTables[1].Should().NotBeSameAs(right.NestedTables[0]);
            left.NestedTableParagraphOffsets.Should().Equal(0, 2);
            outerCell.PlainText.Should().Be("outer");
            view.Undo();
            inner.Rows[0].Cells.Should().Equal(left, right);
            left.Paragraphs.Should().ContainSingle();
            left.NestedTableParagraphOffsets.Should().Equal(0);
            left.GridSpan.Should().Be(1);
            view.Redo();
            inner.Rows[0].Cells.Should().ContainSingle();
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Split_nested_table_preserves_rows_neighbors_and_caret(bool deep)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(3, 2);
            inner.Rows[0].Cells[0] = new TableCell("first");
            inner.Rows[1].Cells[0] = new TableCell("target");
            inner.Rows[2].Cells[0] = new TableCell("last");
            inner.ColumnWidthsPt.AddRange([80, 90]);
            var rows = inner.Rows.ToArray();
            var before = Table.Create(1, 1);
            var after = Table.Create(1, 1);
            var container = new TableCell("before text");
            container.Paragraphs.Add(new Paragraph("after text"));
            container.NestedTables.AddRange([before, inner, after]);
            container.NestedTableParagraphOffsets.AddRange([1, 1, 1]);
            var root = Table.Create(1, 1);
            root.Rows[0].Cells[0] = container;
            if (deep)
            {
                var middleCell = new TableCell("outer");
                middleCell.NestedTables.Add(root);
                root = Table.Create(1, 1);
                root.Rows[0].Cells[0] = middleCell;
            }
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(root);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "target" && stop.Offset == 1).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.SplitTable();
            container.NestedTables.Should().HaveCount(4);
            container.NestedTables[0].Should().BeSameAs(before);
            container.NestedTables[1].Rows.Should().Equal(rows[0]);
            container.NestedTables[2].Rows.Should().Equal(rows[1], rows[2]);
            container.NestedTables[2].ColumnWidthsPt.Should().Equal(80, 90);
            container.NestedTables[3].Should().BeSameAs(after);
            container.NestedTableParagraphOffsets.Should().Equal(1, 1, 2, 2);
            container.Paragraphs.Select(p => p.PlainText).Should().Equal("before text", "", "after text");
            view.InsertText("X");
            rows[1].Cells[0].PlainText.Should().Be("tXarget");
            view.Undo();
            view.Undo();
            container.NestedTables.Should().Equal(before, inner, after);
            container.NestedTableParagraphOffsets.Should().Equal(1, 1, 1);
            inner.Rows.Should().Equal(rows);
            view.Redo();
            container.NestedTables[2].Rows.Should().Equal(rows[1], rows[2]);
            view.Undo();
            view.InsertText("Y");
            rows[1].Cells[0].PlainText.Should().Be("taYrget");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Convert_nested_table_to_text_preserves_neighbor_tables_and_undo(bool deep)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(2, 2);
            inner.Rows[0].Cells[0] = new TableCell("target");
            inner.Rows[0].Cells[1] = new TableCell("B");
            inner.Rows[1].Cells[0] = new TableCell("C");
            inner.Rows[1].Cells[1] = new TableCell("D");
            var before = Table.Create(1, 1);
            var after = Table.Create(1, 1);
            var container = new TableCell("before text");
            container.Paragraphs.Add(new Paragraph("after text"));
            container.NestedTables.AddRange([before, inner, after]);
            container.NestedTableParagraphOffsets.AddRange([1, 1, 1]);
            var root = Table.Create(1, 1);
            root.Rows[0].Cells[0] = container;
            if (deep)
            {
                var middleCell = new TableCell("outer");
                middleCell.NestedTables.Add(root);
                root = Table.Create(1, 1);
                root.Rows[0].Cells[0] = middleCell;
            }
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(root);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "target" && stop.Offset == 0).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.CanConvertTableToText.Should().BeTrue();
            view.ConvertTableToText('|');
            container.Paragraphs.Select(p => p.PlainText).Should().Equal("before text", "target|B", "C|D", "after text");
            container.NestedTables.Should().Equal(before, after);
            container.NestedTableParagraphOffsets.Should().Equal(1, 3);
            view.InsertText("X");
            container.Paragraphs[1].PlainText.Should().Be("Xtarget|B");
            view.Undo();
            view.Undo();
            container.NestedTables.Should().Equal(before, inner, after);
            container.NestedTableParagraphOffsets.Should().Equal(1, 1, 1);
            container.Paragraphs.Select(p => p.PlainText).Should().Equal("before text", "after text");
            view.Redo();
            container.Paragraphs[1].PlainText.Should().Be("target|B");
            container.NestedTables.Should().Equal(before, after);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Sort_nested_table_preserves_header_caret_and_undo()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(4, 2);
            inner.Rows[0].Cells[0] = new TableCell("header");
            inner.Rows[1].Cells[0] = new TableCell("10");
            inner.Rows[2].Cells[0] = new TableCell("2");
            inner.Rows[3].Cells[0] = new TableCell("1");
            inner.Rows[1].Cells[1] = new TableCell("ten");
            var middleCell = new TableCell("middle");
            middleCell.NestedTables.Add(inner);
            var middle = Table.Create(1, 1);
            middle.Rows[0].Cells[0] = middleCell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(middle);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            // Sort by the first column of a deeply nested table.
            var keyPoint = view.NestedCaretStopsForTest.Single(stop => stop.Text == "10" && stop.Offset == 1).Point;
            view.PlaceNestedCaretForTest(keyPoint).Should().BeTrue();
            view.SortCaretTableRows(SortKind.Number, true, false, true);
            inner.Rows.Select(row => row.Cells[0].PlainText).Should().Equal("header", "1", "2", "10");
            outerCell.PlainText.Should().Be("outer");
            view.InsertText("X");
            inner.Rows[3].Cells[0].PlainText.Should().Be("1X0");
            view.Undo();
            view.Undo();
            inner.Rows.Select(row => row.Cells[0].PlainText).Should().Equal("header", "10", "2", "1");
            view.Redo();
            inner.Rows.Select(row => row.Cells[0].PlainText).Should().Equal("header", "1", "2", "10");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Sort_nested_table_uses_the_caret_grid_column()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(3, 2);
            inner.Rows[0].Cells[1] = new TableCell("b");
            inner.Rows[1].Cells[1] = new TableCell("c");
            inner.Rows[2].Cells[1] = new TableCell("a");
            var cell = new TableCell("outer");
            cell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = cell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "b" && stop.Offset == 0).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.SortCaretTableRows(SortKind.Text, true, false, false);
            inner.Rows.Select(row => row.Cells[1].PlainText).Should().Equal("a", "b", "c");
            view.InsertText("X");
            inner.Rows[1].Cells[1].PlainText.Should().Be("Xb");
            view.Undo();
            view.Undo();
            view.InsertText("Y");
            inner.Rows[0].Cells[1].PlainText.Should().Be("bY");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Split_nested_cell_changes_only_the_inner_table_and_is_reversible()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(2, 2);
            inner.Rows[0].Cells[0] = new TableCell("target");
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "target" && stop.Offset == 0).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.SplitCurrentCell(2, 2);
            inner.Rows.Should().HaveCount(3);
            outer.Rows.Should().ContainSingle();
            outer.Rows[0].Cells.Should().ContainSingle();
            view.Undo();
            inner.Rows.Should().HaveCount(2);
            inner.Rows[0].Cells.Should().HaveCount(2);
            view.Redo();
            inner.Rows.Should().HaveCount(3);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Formula_in_nested_cell_uses_inner_table_and_is_reversible()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(2, 1);
            inner.Rows[0].Cells[0] = new TableCell("12");
            inner.Rows[1].Cells[0] = new TableCell("target");
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "target" && stop.Offset == 0).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.InsertTableFormula(new TableFormulaField("=SUM(ABOVE)"));
            var paragraph = inner.Rows[1].Cells[0].Paragraphs[0];
            var formula = paragraph.Runs.Single(run => run.TableFormula is not null);
            formula.Text.Should().Be("12");
            outerCell.PlainText.Should().Be("outer");
            view.Undo();
            paragraph.PlainText.Should().Be("target");
            view.Redo();
            paragraph.Runs.Should().ContainSingle(run => run.TableFormula != null);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Layout_and_properties_target_nested_table_and_restore_on_undo()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(2, 2);
            inner.Rows[0].HeightPt = 20;
            inner.Rows[1].HeightPt = 40;
            inner.ColumnWidthsPt.AddRange([70, 110]);
            inner.Rows[1].Cells[1] = new TableCell("target");
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "target" && stop.Offset == 2).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.DistributeTableRows();
            inner.Rows[0].HeightPt.Should().Be(inner.Rows[1].HeightPt);
            view.DistributeTableColumns();
            inner.ColumnWidthsPt[0].Should().Be(inner.ColumnWidthsPt[1]);
            view.SetTableAutoFit(AutoFitMode.Contents);
            inner.AutoFit.Should().Be(AutoFitMode.Contents);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var beforeLayout = view.NestedCaretStopsForTest.Single(stop => stop.Text == "target" && stop.Offset == 2).Point;
            var values = new TablePropertiesValues(300, TableAlignment.Right, false, 12,
                new TableCellMargins(0, 6, 0, 6), 2, 36, TableRowHeightRule.Exact, false, true,
                120, 140, TableCellVerticalAlignment.Center, new TableCellMargins(2, 8, 2, 8), false, true);
            view.ApplyTableProperties(values);
            inner.PreferredWidthPt.Should().Be(300);
            inner.Rows[1].Cells[1].WidthPt.Should().Be(140);
            inner.Rows[1].Cells[1].VerticalAlignment.Should().Be(TableCellVerticalAlignment.Center);
            outer.PreferredWidthPt.Should().BeNull();
            view.Measure(new global::Avalonia.Size(816, 2000));
            var afterLayout = view.NestedCaretStopsForTest.Single(stop => stop.Text == "target" && stop.Offset == 2).Point;
            afterLayout.X.Should().BeGreaterThan(beforeLayout.X);
            view.Undo();
            inner.PreferredWidthPt.Should().BeNull();
            view.Undo();
            view.Undo();
            inner.ColumnWidthsPt.Should().Equal(70, 110);
            view.Undo();
            inner.Rows[0].HeightPt.Should().Be(20);
            inner.Rows[1].HeightPt.Should().Be(40);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Cell_and_table_formatting_targets_nested_objects_and_undoes()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(2, 2);
            var cell = new TableCell("target");
            inner.Rows[1].Cells[1] = cell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "target" && stop.Offset == 2).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.CaretTableCell()!.Value.Table.Should().BeSameAs(inner);
            view.SetCellShading("#123456");
            cell.ShadingColorHex.Should().Be("#123456");
            view.SetCellBorders(CellBorderEdges.Outside);
            cell.Borders!.Top.Should().NotBeNull();
            view.SetCaretCellAlignment(TableCellVerticalAlignment.Bottom, TextAlignment.Center);
            cell.VerticalAlignment.Should().Be(TableCellVerticalAlignment.Bottom);
            cell.Paragraphs[0].Formatting.Alignment.Should().Be(TextAlignment.Center);
            view.SetCaretCellTextDirection(CellTextDirection.Rotate90);
            cell.TextDirection.Should().Be(CellTextDirection.Rotate90);
            view.ToggleTableHeaderRow();
            inner.Formatting.HeaderRow.Should().BeTrue();
            var style = DocumentTableStyle.Catalog[1];
            view.ApplyTableStyle(style);
            inner.TableStyleId.Should().Be(style.WordStyleId);
            outerCell.ShadingColorHex.Should().BeNull();
            outer.TableStyleId.Should().BeNull();
            for (var i = 0; i < 6; i++) view.Undo();
            cell.ShadingColorHex.Should().BeNull();
            cell.Borders.Should().BeNull();
            cell.VerticalAlignment.Should().NotBe(TableCellVerticalAlignment.Bottom);
            cell.TextDirection.Should().Be(CellTextDirection.Horizontal);
            inner.TableStyleId.Should().BeNull();
            inner.Formatting.HeaderRow.Should().BeFalse();
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 3, 2)]
    [InlineData(1, 3, 2)]
    [InlineData(2, 1, 2)]
    [InlineData(3, 2, 3)]
    [InlineData(4, 2, 3)]
    [InlineData(5, 2, 1)]
    public async Task Table_ribbon_mutates_only_the_active_nested_table(int operation, int rows, int columns)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(2, 2);
            inner.Rows[1].Cells[1] = new TableCell("target");
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "target" && stop.Offset == 2).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            switch (operation)
            {
                case 0: view.InsertTableRowAbove(); break;
                case 1: view.InsertTableRowBelow(); break;
                case 2: view.DeleteTableRow(); break;
                case 3: view.InsertTableColumnLeft(); break;
                case 4: view.InsertTableColumnRight(); break;
                case 5: view.DeleteTableColumn(); break;
            }
            inner.Rows.Should().HaveCount(rows);
            inner.Rows[0].Cells.Should().HaveCount(columns);
            outer.Rows.Should().ContainSingle();
            outer.Rows[0].Cells.Should().ContainSingle();
            view.Undo();
            inner.Rows.Should().HaveCount(2);
            inner.Rows.Should().OnlyContain(row => row.Cells.Count == 2);
            inner.Rows[1].Cells[1].Paragraphs[0].PlainText.Should().Be("target");
            view.Redo();
            inner.Rows.Should().HaveCount(rows);
            inner.Rows[0].Cells.Should().HaveCount(columns);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Select_all_and_format_nested_paragraphs_without_crossing_embedded_table()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = new TableCell("first");
            cell.Paragraphs.Add(new Paragraph("second"));
            cell.Paragraphs.Add(new Paragraph("third"));
            cell.NestedTables.Add(Table.Create(1, 1));
            cell.NestedTableParagraphOffsets.Add(2);
            inner.Rows[0].Cells[0] = cell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "first" && stop.Offset == 2).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.SelectAllText();
            view.SelectedText.Should().Be("first\nsecond");
            view.ToggleBold();
            cell.Paragraphs.Take(2).SelectMany(p => p.Runs).Should().OnlyContain(run => run.Formatting.Bold);
            cell.Paragraphs[2].Runs.Should().OnlyContain(run => !run.Formatting.Bold);
            view.Undo();
            cell.Paragraphs.SelectMany(p => p.Runs).Should().OnlyContain(run => !run.Formatting.Bold);
            view.TryDeleteSelection().Should().BeTrue();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("", "third");
            cell.NestedTableParagraphOffsets.Should().Equal(1);
            view.Undo();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("first", "second", "third");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Selection_spans_nested_paragraphs_and_replaces_as_one_undo(bool backward, bool tracked)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = new TableCell("abc");
            cell.Paragraphs.Add(new Paragraph("middle"));
            cell.Paragraphs.Add(new Paragraph("def"));
            inner.Rows[0].Cells[0] = cell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => backward
                ? stop.Text == "def" && stop.Offset == 1 : stop.Text == "abc" && stop.Offset == 2).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            for (var i = 0; i < 10; i++) view.SimulateKeyForTest(backward ? Key.Left : Key.Right, shift: true);
            view.SelectedText.Should().Be("c\nmiddle\nd");
            view.GetSelectionRichSnapshot().Ranges.Should().HaveCount(3);
            if (tracked) view.ToggleTrackChanges().Should().BeTrue();
            view.PastePlainText("X").Should().BeTrue();
            if (tracked) view.AcceptAllRevisions().Should().BeTrue();
            cell.Paragraphs.Should().ContainSingle();
            cell.Paragraphs[0].PlainText.Should().Be("abXef");
            if (tracked) view.Undo();
            view.Undo();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("abc", "middle", "def");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Multiline_paste_replaces_nested_selection_as_one_undo(bool tracked)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = new TableCell("abcdef");
            cell.NestedTables.Add(Table.Create(1, 1));
            cell.NestedTableParagraphOffsets.Add(1);
            inner.Rows[0].Cells[0] = cell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "abcdef" && stop.Offset == 3).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.SimulateKeyForTest(Key.Left, shift: true);
            if (tracked) view.ToggleTrackChanges().Should().BeTrue();
            view.PastePlainText("X\r\n\r\nY\n").Should().BeTrue();
            if (tracked) view.AcceptAllRevisions().Should().BeTrue();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("abX", "", "Y", "def");
            cell.NestedTableParagraphOffsets.Should().Equal(4);
            if (tracked) view.Undo();
            view.Undo();
            cell.Paragraphs.Should().ContainSingle();
            cell.Paragraphs[0].PlainText.Should().Be("abcdef");
            cell.NestedTableParagraphOffsets.Should().Equal(1);
            view.Redo();
            cell.Paragraphs.Should().HaveCount(4);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Backspace_cancels_own_tracked_nested_paragraph_break()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = new TableCell("abcdef");
            inner.Rows[0].Cells[0] = cell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "abcdef" && stop.Offset == 3).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.ToggleTrackChanges().Should().BeTrue();
            view.SimulateKeyForTest(Key.Enter);
            view.SimulateKeyForTest(Key.Back);
            cell.Paragraphs.Should().ContainSingle();
            cell.Paragraphs[0].PlainText.Should().Be("abcdef");
            cell.Paragraphs[0].MarkRevision.Should().Be(RevisionKind.None);
            view.Undo();
            cell.Paragraphs.Should().HaveCount(2);
            cell.Paragraphs[0].MarkRevision.Should().Be(RevisionKind.Inserted);
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task Boundary_delete_merges_nested_paragraphs_and_reviews_marks(bool backward, bool tracked)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = new TableCell("abc");
            cell.Paragraphs.Add(new Paragraph("def"));
            var second = cell.Paragraphs[1];
            second.BookmarkNames.Add("target");
            second.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 0, "target"));
            second.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.End, second.Runs.Count));
            cell.NestedTables.Add(Table.Create(1, 1));
            cell.NestedTableParagraphOffsets.Add(2);
            inner.Rows[0].Cells[0] = cell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => backward
                ? stop.Text == "def" && stop.Offset == 0 : stop.Text == "abc" && stop.Offset == 3).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            if (tracked) view.ToggleTrackChanges().Should().BeTrue();
            view.SimulateKeyForTest(backward ? Key.Back : Key.Delete);
            view.NestedCaretOffsetForTest.Should().Be(3);
            if (tracked)
            {
                cell.Paragraphs[0].MarkRevision.Should().Be(RevisionKind.Deleted);
                view.AcceptAllRevisions().Should().BeTrue();
            }
            cell.Paragraphs.Should().ContainSingle();
            cell.Paragraphs[0].PlainText.Should().Be("abcdef");
            cell.Paragraphs[0].BookmarkBoundaries.Should().HaveCount(2);
            cell.NestedTableParagraphOffsets.Should().Equal(1);
            view.Undo();
            cell.Paragraphs.Should().HaveCount(2);
            cell.NestedTableParagraphOffsets.Should().Equal(2);
            if (tracked) view.Undo();
            cell.Paragraphs[0].PlainText.Should().Be("abc");
            cell.Paragraphs[1].PlainText.Should().Be("def");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Tab_navigates_nested_cells_skips_merges_and_appends_undoable_row()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(2, 2);
            inner.Rows[0].Cells[0] = new TableCell("first") { VerticalMerge = VerticalMergeState.Restart };
            inner.Rows[0].Cells[1] = new TableCell("second");
            inner.Rows[1].Cells[0] = new TableCell("") { VerticalMerge = VerticalMergeState.Continue };
            inner.Rows[1].Cells[1] = new TableCell("third");
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var start = view.NestedCaretStopsForTest.Single(stop => stop.Text == "first" && stop.Offset == 1);
            view.PlaceNestedCaretForTest(start.Point).Should().BeTrue();
            view.SimulateKeyForTest(Key.Tab);
            view.NestedCaretTextForTest.Should().Be("second");
            view.SimulateKeyForTest(Key.Tab, shift: true);
            view.NestedCaretTextForTest.Should().Be("first");
            view.SimulateKeyForTest(Key.Tab);
            view.SimulateKeyForTest(Key.Tab);
            view.NestedCaretTextForTest.Should().Be("third");
            view.ToggleTrackChanges().Should().BeTrue();
            view.SimulateKeyForTest(Key.Tab);
            inner.Rows.Should().HaveCount(3);
            inner.Rows[2].RowRevision.Should().Be(RevisionKind.Inserted);
            view.NestedCaretTextForTest.Should().BeEmpty();
            view.Undo();
            inner.Rows.Should().HaveCount(2);
            view.Redo();
            inner.Rows.Should().HaveCount(3);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task ControlTab_in_nested_cell_inserts_a_literal_tab_without_leaving_the_cell()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var nestedCell = new TableCell("first");
            inner.Rows[0].Cells[0] = nestedCell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "first" && stop.Offset == 2).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();

            view.SimulateKeyForTest(Key.Tab, control: true);

            nestedCell.PlainText.Should().Be("fi\trst");
            outerCell.PlainText.Should().Be("outer");
            view.Undo();
            nestedCell.PlainText.Should().Be("first");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Tracked_nested_split_can_be_reviewed_and_undone()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = new TableCell("abcdef");
            var original = cell.Paragraphs[0];
            original.BookmarkNames.Add("target");
            original.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 0, "target"));
            original.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.End, original.Runs.Count));
            cell.NestedTables.Add(Table.Create(1, 1));
            cell.NestedTableParagraphOffsets.Add(1);
            inner.Rows[0].Cells[0] = cell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));
            var start = view.NestedCaretStopsForTest.Single(stop => stop.Text == "abcdef" && stop.Offset == 3);
            view.PlaceNestedCaretForTest(start.Point).Should().BeTrue();
            view.ToggleTrackChanges().Should().BeTrue();
            view.SimulateKeyForTest(Key.Left, shift: true);
            view.SimulateKeyForTest(Key.Enter);
            cell.Paragraphs[0].MarkRevision.Should().Be(RevisionKind.Inserted);
            cell.Paragraphs[1].Runs.Should().Contain(run => run.Revision == RevisionKind.Deleted && run.Text == "c");
            var mark = RevisionList.Enumerate(document).Single(e => e.Run is null && e.Kind == RevisionEntryKind.Insertion);
            view.RejectRevision(mark).Should().BeTrue();
            cell.Paragraphs.Should().ContainSingle();
            cell.NestedTableParagraphOffsets.Should().Equal(1);
            cell.Paragraphs[0].BookmarkBoundaries.Should().HaveCount(2);
            view.Undo();
            cell.Paragraphs.Should().HaveCount(2);
            cell.NestedTableParagraphOffsets.Should().Equal(2);
            view.RejectAllRevisions().Should().BeTrue();
            cell.Paragraphs.Should().ContainSingle();
            cell.Paragraphs[0].PlainText.Should().Be("abcdef");
            cell.NestedTableParagraphOffsets.Should().Equal(1);
            view.Undo();
            view.AcceptAllRevisions().Should().BeTrue();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("ab", "def");
            cell.NestedTableParagraphOffsets.Should().Equal(2);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Enter_splits_nested_cell_selection_and_preserves_table_order_on_undo()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = new TableCell("abcdef");
            var original = cell.Paragraphs[0];
            original.BookmarkNames.Add("target");
            original.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 0, "target"));
            original.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.End, original.Runs.Count));
            cell.NestedTables.Add(Table.Create(1, 1));
            cell.NestedTableParagraphOffsets.Add(1);
            inner.Rows[0].Cells[0] = cell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));

            var start = view.NestedCaretStopsForTest.Single(stop => stop.Text == "abcdef" && stop.Offset == 3);
            view.PlaceNestedCaretForTest(start.Point).Should().BeTrue();
            view.SimulateKeyForTest(Key.Left, shift: true);
            view.SimulateKeyForTest(Key.Enter);
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("ab", "def");
            cell.NestedTableParagraphOffsets.Should().Equal(2);
            cell.Paragraphs[1].BookmarkBoundaries.Should().Contain(b => b.Kind == BookmarkBoundaryKind.End);
            view.Undo();
            cell.Paragraphs.Should().Equal(original);
            cell.NestedTableParagraphOffsets.Should().Equal(1);
            view.Redo();
            cell.Paragraphs.Select(p => p.PlainText).Should().Equal("ab", "def");
            cell.NestedTableParagraphOffsets.Should().Equal(2);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Vertical_navigation_preserves_column_within_nested_cell()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var cell = new TableCell("abcdef");
            cell.Paragraphs.Add(new Paragraph("x"));
            cell.Paragraphs.Add(new Paragraph("ghijkl"));
            inner.Rows[0].Cells[0] = cell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));

            var start = view.NestedCaretStopsForTest.Single(stop => stop.Text == "abcdef" && stop.Offset == 5);
            view.PlaceNestedCaretForTest(start.Point).Should().BeTrue();
            view.SimulateKeyForTest(Key.Down);
            view.NestedCaretOffsetForTest.Should().Be(1);
            view.SimulateKeyForTest(Key.Down);
            view.NestedCaretOffsetForTest.Should().Be(5);
            view.SimulateKeyForTest(Key.Up);
            view.SimulateKeyForTest(Key.Up);
            view.NestedCaretOffsetForTest.Should().Be(5);
            view.SimulateKeyForTest(Key.Down, shift: true);
            view.NestedCaretOffsetForTest.Should().Be(1);
            view.SelectedText.Should().Be("f\nx");
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Shift_vertical_navigation_selects_across_wrapped_lines()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var text = string.Join(" ", Enumerable.Repeat("wrapped", 80));
            inner.Rows[0].Cells[0] = new TableCell(text);
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(inner);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));

            var start = view.NestedCaretStopsForTest.First(stop => stop.Text == text && stop.Offset == 2);
            view.PlaceNestedCaretForTest(start.Point).Should().BeTrue();
            view.SimulateKeyForTest(Key.Down, shift: true);
            view.SelectedText.Length.Should().BeGreaterThan(2);
            view.SimulateKeyForTest(Key.Up, shift: true);
            view.SelectedText.Should().BeEmpty();
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Nested_cell_text_edit_is_undoable_and_round_trips()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("abc");
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.BookmarkNames.Add("target");
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.Start, 0, "target"));
            paragraph.BookmarkBoundaries.Add(new BookmarkBoundary("pair", BookmarkBoundaryKind.End, paragraph.Runs.Count));
            var boundaries = paragraph.BookmarkBoundaries.ToArray();
            var middleCell = new TableCell("middle");
            middleCell.NestedTables.Add(inner);
            var middle = Table.Create(1, 1);
            middle.Rows[0].Cells[0] = middleCell;
            var outerCell = new TableCell("outer");
            outerCell.NestedTables.Add(middle);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0] = outerCell;
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new global::Avalonia.Size(816, 2000));

            var point = view.NestedCaretStopsForTest.Single(stop => stop.Text == "abc" && stop.Offset == 1).Point;
            view.PlaceNestedCaretForTest(point).Should().BeTrue();
            view.InsertText("X");
            inner.Rows[0].Cells[0].PlainText.Should().Be("aXbc");
            view.Backspace();
            inner.Rows[0].Cells[0].PlainText.Should().Be("abc");
            view.Undo();
            inner.Rows[0].Cells[0].PlainText.Should().Be("aXbc");
            view.Redo();
            inner.Rows[0].Cells[0].PlainText.Should().Be("abc");
            view.SelectAllText();
            view.SelectedText.Should().Be("abc");
            view.ToggleBold();
            inner.Rows[0].Cells[0].Paragraphs[0].Runs.Should().OnlyContain(run => run.Formatting.Bold);
            view.InsertText("xyz");
            inner.Rows[0].Cells[0].PlainText.Should().Be("xyz");
            view.Undo();
            view.Undo();
            inner.Rows[0].Cells[0].PlainText.Should().Be("abc");
            paragraph.BookmarkBoundaries.Should().Equal(boundaries);
            using var stream = new MemoryStream();
            DocxWriter.Write(document, stream);
            stream.Position = 0;
            var saved = ((Table)DocxReader.Read(stream).Blocks[0]).Rows[0].Cells[0]
                .NestedTables[0].Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0];
            saved.PlainText.Should().Be("abc");
        });
        ran.Should().BeTrue();
    }
}
