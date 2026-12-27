using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewNestedWordNavigationTests
{
    [Fact]
    public async Task Word_navigation_and_deletion_use_text_element_and_punctuation_boundaries()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            const string text = "A\u0301, beta";
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell(text);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            var start = view.NestedCaretStopsForTest.First(stop => stop.Text == text && stop.Offset == 0);
            Assert.True(view.PlaceNestedCaretForTest(start.Point));
            view.SimulateKeyForTest(Key.Right, control: true, shift: true);
            Assert.Equal(2, view.NestedCaretOffsetForTest);
            Assert.Equal("A\u0301", view.SelectedText);
            view.SimulateKeyForTest(Key.Delete);
            Assert.Equal(", beta", paragraph.PlainText);
            view.Undo();
            Assert.Equal(text, paragraph.PlainText);
            view.Measure(new Size(900, 4000));
            start = view.NestedCaretStopsForTest.First(stop => stop.Text == text && stop.Offset == 0);
            Assert.True(view.PlaceNestedCaretForTest(start.Point));
            view.SimulateKeyForTest(Key.Delete, control: true);
            Assert.Equal(", beta", paragraph.PlainText);
        });
        Assert.True(ran);
    }
}
