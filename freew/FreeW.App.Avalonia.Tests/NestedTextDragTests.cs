using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NestedTextDragTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tracked_nested_move_can_be_accepted_or_rejected(bool accept)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("ABCDEFG");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            var stops = view.NestedCaretStopsForTest.Where(s => s.Text == "ABCDEFG").ToArray();
            view.ToggleTrackChanges();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Offset == 2).Point).Should().BeTrue();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Offset == 4).Point, true).Should().BeTrue();
            view.TryArmNestedTextDragForTest(stops.Single(s => s.Offset == 3).Point).Should().BeTrue();
            var drop = stops.Single(s => s.Offset == 7).Point;
            view.UpdateNestedTextDragForTest(drop, false);
            view.CommitNestedTextDragForTest(drop, false);
            var cell = inner.Rows[0].Cells[0];
            cell.PlainText.Should().Be("ABCDEFGCD");
            if (accept) view.AcceptAllRevisions().Should().BeTrue();
            else view.RejectAllRevisions().Should().BeTrue();
            cell.PlainText.Should().Be(accept ? "ABEFGCD" : "ABCDEFG");
        });
        ran.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Move_or_copy_nested_selection_preserves_format_and_undo(bool copy, bool before)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(new Run("AB"));
            paragraph.Runs.Add(new Run("CD") { Formatting = RunFormatting.Default with { Bold = true } });
            paragraph.Runs.Add(new Run("EFG"));
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 2000));
            var stops = view.NestedCaretStopsForTest.Where(s => s.Text == "ABCDEFG").ToArray();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Offset == 2).Point).Should().BeTrue();
            view.PlaceNestedCaretForTest(stops.Single(s => s.Offset == 4).Point, true).Should().BeTrue();
            view.TryArmNestedTextDragForTest(stops.Single(s => s.Offset == 3).Point).Should().BeTrue();
            var drop = stops.Single(s => s.Offset == (before ? 0 : 7)).Point;
            view.UpdateNestedTextDragForTest(drop, copy);
            view.CommitNestedTextDragForTest(drop, copy);
            var cell = inner.Rows[0].Cells[0];
            cell.PlainText.Should().Be(copy
                ? (before ? "CDABCDEFG" : "ABCDEFGCD")
                : (before ? "CDABEFG" : "ABEFGCD"));
            cell.Paragraphs.SelectMany(p => p.Runs).Should().Contain(r => r.Text == "CD" && r.Formatting.Bold);
            view.Undo();
            cell.PlainText.Should().Be("ABCDEFG");
        });
        ran.Should().BeTrue();
    }
}
