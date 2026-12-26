using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NestedTableTextElementTests
{
    [Fact]
    public async Task Nested_cell_caret_and_paint_keep_text_elements_intact()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            const string text = "A\U0001F469\u200D\U0001F4BBe\u0301Z";
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell(text);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));

            var stops = view.NestedCaretStopsForTest.Where(stop => stop.Text == text).ToArray();
            stops.Select(stop => stop.Offset).Should().Equal(0, 1, 6, 8, 9);
            view.LayoutMarkersForTest.Select(marker => marker.Text)
                .Should().Contain("\U0001F469\u200D\U0001F4BB").And.Contain("e\u0301");
            view.PlaceNestedCaretForTest(stops[1].Point).Should().BeTrue();
            view.MoveCaretHorizontalForTest(1);
            view.NestedCaretOffsetForTest.Should().Be(6);
            view.MoveCaretHorizontalForTest(1, extend: true);
            view.NestedCaretOffsetForTest.Should().Be(8);
            view.MoveCaretHorizontalForTest(-1);
            view.MoveCaretHorizontalForTest(-1);
            view.NestedCaretOffsetForTest.Should().Be(1);
            view.Backspace();
            inner.Rows[0].Cells[0].PlainText.Should().Be("\U0001F469\u200D\U0001F4BBe\u0301Z");
            view.Undo();
            inner.Rows[0].Cells[0].PlainText.Should().Be(text);
        });
        ran.Should().BeTrue();
    }

    [Fact]
    public async Task Nested_cell_does_not_expose_a_caret_inside_a_cluster_across_runs()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var cell = new TableCell("");
            cell.Paragraphs[0].Runs.Clear();
            cell.Paragraphs[0].Runs.Add(new Run("e"));
            cell.Paragraphs[0].Runs.Add(new Run("\u0301Z"));
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = cell;
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            view.NestedCaretStopsForTest.Where(stop => stop.Text == "e\u0301Z")
                .Select(stop => stop.Offset).Should().Equal(0, 2, 3);
        });
        ran.Should().BeTrue();
    }
}
