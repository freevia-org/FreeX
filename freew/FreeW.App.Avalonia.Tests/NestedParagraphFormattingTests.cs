using Avalonia;
using Avalonia.Input;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class NestedParagraphFormattingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedParagraphCommandsStayInTheirStory(bool select)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var inner = Table.Create(1, 1);
            inner.Rows[0].Cells[0] = new TableCell("alpha beta");
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            var original = paragraph.Formatting;
            var outer = Table.Create(1, 1);
            var outerParagraph = outer.Rows[0].Cells[0].Paragraphs[0];
            var outerOriginal = outerParagraph.Formatting;
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            var document = TextDocument.CreateEmpty();
            document.Blocks.Clear();
            document.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(document);
            view.Measure(new Size(900, 4000));
            var stop = view.NestedCaretStopsForTest.First(s => s.Text == "alpha beta" && s.Offset == 0);
            Assert.True(view.PlaceNestedCaretForTest(stop.Point));
            if (select) view.SimulateKeyForTest(Key.Right, shift: true);
            view.SetAlignment(TextAlignment.Center);
            view.SetSpaceAfter(18);
            view.ToggleKeepWithNext();
            Assert.Equal(TextAlignment.Center, paragraph.Formatting.Alignment);
            Assert.Equal(18, paragraph.Formatting.SpaceAfterPt);
            Assert.True(paragraph.Formatting.KeepWithNext);
            Assert.Equal(outerOriginal, outerParagraph.Formatting);
            view.Undo();
            view.Undo();
            view.Undo();
            Assert.Equal(original, paragraph.Formatting);
        });
        Assert.True(ran);
    }
}
