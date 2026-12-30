using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewNestedPageSelectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Page_selection_keeps_nested_text_anchor_and_undo_restores_structure(bool backward)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(new Paragraph("Before"));
            document.Blocks.Add(new Paragraph("Page two")
                { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
            var outer = Table.Create(1, 1);
            var nested = Table.Create(1, 1);
            nested.Rows[0].Cells[0] = new TableCell("middle");
            outer.Rows[0].Cells[0].NestedTables.Add(nested);
            document.Blocks.Add(outer);
            document.Blocks.Add(new Paragraph("Page three")
                { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
            document.Blocks.Add(new Paragraph("Tail")
                { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            var stop = view.NestedCaretStopsForTest.Single(s => s.Text == "middle" && s.Offset == 2);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            view.SimulateKeyForTest(backward ? Key.PageUp : Key.PageDown, shift: true);
            var (snapshot, ranges) = view.GetSelectionRichSnapshot();
            Assert.Same(document, snapshot);
            var range = Assert.Single(ranges, r => ReferenceEquals(r.Paragraph, nested.Rows[0].Cells[0].Paragraphs[0]));
            Assert.Equal(backward ? 0 : 2, range.StartOffset);
            Assert.Equal(backward ? 2 : 6, range.EndOffset);
            var copied = FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(snapshot, ranges);
            Assert.NotNull(copied);
            view.InsertText("X");
            var current = Assert.Single(document.Blocks.OfType<Table>());
            Assert.Equal(backward ? "ddle" : "miX", current.Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].PlainText);
            if (backward) Assert.Equal("X", Assert.IsType<Paragraph>(document.Blocks[0]).PlainText);
            view.Undo();
            var restored = Assert.IsType<Table>(document.Blocks[2]);
            Assert.Equal("middle", restored.Rows[0].Cells[0].NestedTables[0].Rows[0].Cells[0].PlainText);
            Assert.Equal("Before", Assert.IsType<Paragraph>(document.Blocks[0]).PlainText);
            Assert.Equal("Tail", Assert.IsType<Paragraph>(document.Blocks[^1]).PlainText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Reversing_page_selection_keeps_the_original_nested_anchor()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var outer = Table.Create(1, 1);
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("middle");
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            document.Blocks.Add(outer);
            document.Blocks.Add(new Paragraph("Next")
                { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            Assert.True(view.PlaceNestedCaretForTest(view.NestedCaretStopsForTest.Single(
                s => s.Text == "middle" && s.Offset == 2).Point));
            view.SimulateKeyForTest(Key.PageDown, shift: true);
            Assert.StartsWith("ddle", view.SelectedText);
            view.SimulateKeyForTest(Key.PageUp, shift: true);
            var (_, ranges) = view.GetSelectionRichSnapshot();
            var range = Assert.Single(ranges, r => ReferenceEquals(r.Paragraph, inner.Rows[0].Cells[0].Paragraphs[0]));
            Assert.Equal(0, range.StartOffset);
            Assert.Equal(2, range.EndOffset);
        });
        Assert.True(ran);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Replacing_page_selection_across_nested_cell_paragraphs_joins_or_preserves_markers(bool hasBookmark)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            var outer = Table.Create(1, 1);
            var inner = Table.Create(1, 1);
            var cell = new TableCell("abc");
            cell.Paragraphs.Add(new Paragraph("def"));
            var trailingTable = Table.Create(1, 1);
            trailingTable.Rows[0].Cells[0] = new TableCell("nested");
            cell.NestedTables.Add(trailingTable);
            cell.NestedTableParagraphOffsets.Add(2);
            if (hasBookmark) cell.Paragraphs[1].BookmarkNames.Add("keep");
            inner.Rows[0].Cells[0] = cell;
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            document.Blocks.Add(outer);
            document.Blocks.Add(new Paragraph("Next")
                { Formatting = ParagraphFormatting.Default with { PageBreakBefore = true } });
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            Assert.True(view.PlaceNestedCaretForTest(view.NestedCaretStopsForTest.Single(
                s => s.Text == "abc" && s.Offset == 1).Point));
            view.SimulateKeyForTest(Key.PageDown, shift: true);

            // Move the projected endpoint back into the second paragraph.
            bool EndsAfterFirstCharacter()
            {
                var (_, ranges) = view.GetSelectionRichSnapshot();
                return ranges.Any(r => ReferenceEquals(r.Paragraph, cell.Paragraphs[1]) && r.EndOffset == 1)
                    && ranges.Any(r => ReferenceEquals(r.Paragraph, cell.Paragraphs[0]) && r.StartOffset == 1);
            }
            for (var i = 0; i < 30 && !EndsAfterFirstCharacter(); i++)
                view.SimulateKeyForTest(Key.Left, shift: true);
            Assert.True(EndsAfterFirstCharacter());
            view.InsertText("X");
            var result = Assert.IsType<Table>(document.Blocks[0]).Rows[0].Cells[0]
                .NestedTables[0].Rows[0].Cells[0];
            if (hasBookmark)
            {
                Assert.Same(cell, result);
                Assert.Equal(new[] { "abc", "def" }, result.Paragraphs.Select(p => p.PlainText));
                Assert.Equal("keep", Assert.Single(result.Paragraphs[1].BookmarkNames));
                return;
            }
            Assert.Equal("aXef", Assert.Single(result.Paragraphs).PlainText);
            Assert.Equal(1, Assert.Single(result.NestedTableParagraphOffsets));
            Assert.Equal("nested", Assert.Single(result.NestedTables).Rows[0].Cells[0].PlainText);
            view.Undo();
            var restored = Assert.IsType<Table>(document.Blocks[0]).Rows[0].Cells[0]
                .NestedTables[0].Rows[0].Cells[0];
            Assert.Equal(new[] { "abc", "def" }, restored.Paragraphs.Select(p => p.PlainText));
            Assert.Equal(2, Assert.Single(restored.NestedTableParagraphOffsets));
        });
        Assert.True(ran);
    }

}
