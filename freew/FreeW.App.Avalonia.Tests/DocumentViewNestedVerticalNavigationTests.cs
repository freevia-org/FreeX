using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewNestedVerticalNavigationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Vertical_navigation_crosses_rows_in_the_same_column(bool extend)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var outer = Table.Create(1, 1);
            var nested = Table.Create(3, 2);
            for (var row = 0; row < 3; row++)
            {
                nested.Rows[row].Cells[0] = new TableCell($"A{row}");
                nested.Rows[row].Cells[1] = new TableCell($"B{row}");
            }
            outer.Rows[0].Cells[0].NestedTables.Add(nested);
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            var start = view.NestedCaretStopsForTest.First(stop => stop.Text == "B0" && stop.Offset == 1);
            Assert.True(view.PlaceNestedCaretForTest(start.Point));
            view.SimulateKeyForTest(Key.Down, shift: extend);
            Assert.Equal("B1", view.NestedCaretTextForTest);
            view.SimulateKeyForTest(Key.Up, shift: extend);
            Assert.Equal("B0", view.NestedCaretTextForTest);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Vertical_navigation_skips_merged_continuation_cells()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var outer = Table.Create(1, 1);
            var nested = Table.Create(3, 2);
            nested.Rows[0].Cells[0] = new TableCell("A0") { VerticalMerge = VerticalMergeState.Restart };
            nested.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
            nested.Rows[2].Cells[0] = new TableCell("A2");
            outer.Rows[0].Cells[0].NestedTables.Add(nested);
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            var start = view.NestedCaretStopsForTest.First(stop => stop.Text == "A0" && stop.Offset == 1);
            Assert.True(view.PlaceNestedCaretForTest(start.Point));
            view.SimulateKeyForTest(Key.Down);
            Assert.Equal("A2", view.NestedCaretTextForTest);
        });
        Assert.True(ran);
    }
}
