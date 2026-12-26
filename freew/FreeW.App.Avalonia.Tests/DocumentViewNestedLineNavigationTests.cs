using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewNestedLineNavigationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Home_and_End_use_the_rendered_nested_line(bool home)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var text = string.Concat(Enumerable.Repeat("word ", 150));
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
            var stops = view.NestedCaretStopsForTest.Where(stop => stop.Text == text).ToArray();
            var start = stops.Single(stop => stop.Offset == 183);
            var line = stops.Where(stop => Math.Abs(stop.Point.Y - start.Point.Y) < 0.5).ToArray();
            var expected = home ? line.Min(stop => stop.Offset) : line.Max(stop => stop.Offset);
            Assert.InRange(expected, 1, text.Length - 1);
            Assert.True(view.PlaceNestedCaretForTest(start.Point));
            view.SimulateKeyForTest(home ? Key.Home : Key.End, shift: true);
            Assert.Equal(expected, view.NestedCaretOffsetForTest);
            Assert.Equal(text[Math.Min(183, expected)..Math.Max(183, expected)], view.SelectedText);
            view.SimulateKeyForTest(home ? Key.End : Key.Home);
            Assert.Equal(home ? line.Max(stop => stop.Offset) : line.Min(stop => stop.Offset),
                view.NestedCaretOffsetForTest);
        });
        Assert.True(ran);
    }
}
