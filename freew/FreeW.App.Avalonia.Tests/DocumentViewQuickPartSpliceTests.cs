using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewQuickPartSpliceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Multiline_quick_part_replaces_selection_and_keeps_suffix(bool reverse)
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var original = new Paragraph("AlphaCUTOmega");
            doc.Blocks.Add(original);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            if (reverse) view.SetBodySelectionForTest(0, 8, 0, 5);
            else view.SetBodySelectionForTest(0, 5, 0, 8);

            view.InsertQuickPartText("One\r\nTwo\rThree");

            Assert.Equal(new[] { "AlphaOne", "Two", "ThreeOmega" },
                doc.Blocks.OfType<Paragraph>().Select(p => p.PlainText));
            view.InsertText("!");
            Assert.Equal("Three!Omega", Assert.IsType<Paragraph>(doc.Blocks[2]).PlainText);
            view.Undo();
            view.Undo();
            Assert.Equal("AlphaCUTOmega", Assert.IsType<Paragraph>(Assert.Single(doc.Blocks)).PlainText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Blank_quick_part_lines_split_at_the_caret()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("AlphaOmega"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            view.SetBodySelectionForTest(0, 5, 0, 5);
            view.InsertQuickPartText("\nMiddle\n");
            Assert.Equal(new[] { "Alpha", "Middle", "Omega" },
                doc.Blocks.OfType<Paragraph>().Select(p => p.PlainText));
            view.Undo();
            Assert.Equal("AlphaOmega", Assert.IsType<Paragraph>(Assert.Single(doc.Blocks)).PlainText);
        });
        Assert.True(ran);
    }
}
