using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellNestedTextDragTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task Drag_between_top_and_nested_cells(bool copy, bool tracked, bool toNested = false)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var top = Table.Create(1, 1);
            top.Rows[0].Cells[0] = new TableCell(toNested ? "ABCDE" : "XYZ");
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell(toNested ? "XYZ" : "ABCDE");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(top);
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(816, 3000));
            Point TopPoint(int offset, bool end = false)
            {
                view.PlaceCaretInCell(0, 0, 0, 0, offset);
                var start = view.CaretRectForTest!.Value;
                if (end) return new Point(start.X, start.Y + start.Height / 2);
                view.PlaceCaretInCell(0, 0, 0, 0, offset + 1);
                var next = view.CaretRectForTest!.Value;
                return new Point(start.X + (next.X - start.X) * 0.25, start.Y + start.Height / 2);
            }
            var nested = view.NestedCaretStopsForTest.ToArray();
            Point NestedPoint(int offset) => nested.Single(s => s.Text == (toNested ? "XYZ" : "ABCDE") && s.Offset == offset).Point;
            var press = toNested ? TopPoint(2) : NestedPoint(2);
            var drop = toNested ? NestedPoint(1) : TopPoint(1, true);
            if (tracked) view.ToggleTrackChanges();
            if (toNested)
            {
                view.SetCellTextSelectionForTest(0, 0, 0, 0, 1, 0, 0, 0, 3);
                view.TryArmCellTextDragForTest(press).Should().BeTrue();
                view.UpdateCellTextDragForTest(drop, copy);
                view.CommitCellTextDragForTest(drop, copy);
            }
            else
            {
                view.PlaceNestedCaretForTest(NestedPoint(1)).Should().BeTrue();
                view.PlaceNestedCaretForTest(NestedPoint(3), true).Should().BeTrue();
                view.TryArmNestedTextDragForTest(press).Should().BeTrue();
                view.UpdateNestedTextDragForTest(drop, copy);
                view.CommitNestedTextDragForTest(drop, copy);
            }
            if (tracked) view.AcceptAllRevisions().Should().BeTrue();
            top.Rows[0].Cells[0].PlainText.Should().Be(toNested ? (copy ? "ABCDE" : "ADE") : "XBCYZ");
            inner.Rows[0].Cells[0].PlainText.Should().Be(toNested ? "XBCYZ" : (copy ? "ABCDE" : "ADE"));
            if (!tracked)
            {
                view.Undo();
                top.Rows[0].Cells[0].PlainText.Should().Be(toNested ? "ABCDE" : "XYZ");
                inner.Rows[0].Cells[0].PlainText.Should().Be(toNested ? "XYZ" : "ABCDE");
            }
        });
        ran.Should().BeTrue();
    }
}
