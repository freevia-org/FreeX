using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewNestedGraphemeNavigationTests
{
    [Theory]
    [InlineData("A\u0301B", 2)]
    [InlineData("\U0001F642B", 2)]
    [InlineData("\U0001F469\u200D\U0001F4BBB", 5)]
    public async Task Arrow_keys_cross_whole_graphemes_in_nested_cells(string text, int boundary)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var nested = Table.Create(1, 1);
            nested.Rows[0].Cells[0] = new TableCell(text);
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(nested);
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            var start = view.NestedCaretStopsForTest.First(stop => stop.Text == text && stop.Offset == 0);
            Assert.True(view.PlaceNestedCaretForTest(start.Point));
            view.SimulateKeyForTest(Key.Right, shift: true);
            Assert.Equal(boundary, view.NestedCaretOffsetForTest);
            Assert.Equal(text[..boundary], view.SelectedText);
            view.SimulateKeyForTest(Key.Left);
            Assert.Equal(0, view.NestedCaretOffsetForTest);
            view.SimulateKeyForTest(Key.Right);
            view.SimulateKeyForTest(Key.Left);
            Assert.Equal(0, view.NestedCaretOffsetForTest);
        });
        Assert.True(ran);
    }
}
