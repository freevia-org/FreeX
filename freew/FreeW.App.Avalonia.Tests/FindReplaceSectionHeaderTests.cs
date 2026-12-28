using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class FindReplaceSectionHeaderTests
{
    [Fact]
    public async Task ReplacingAfterCaretMovesDoesNotRewriteTheOldStory()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.FinalSectionHeadersFooters.FirstHeader = new HeaderFooter("draft first");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            Assert.True(view.FindNext("draft"));
            view.PlaceCaretInHeaderFooter(false);
            view.ReplaceNext("draft", "final");
            Assert.Equal("draft first", doc.FinalSectionHeadersFooters.FirstHeader!.PlainText);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task FindAndReplaceFirstAndEvenHeadersWithoutRepeatingDefault()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Header = new HeaderFooter("draft default");
            doc.FinalSectionHeadersFooters.FirstHeader = new HeaderFooter("draft first");
            doc.FinalSectionHeadersFooters.EvenFooter = new HeaderFooter("draft even");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));
            Assert.True(view.FindNext("draft"));
            Assert.True(view.FindNext("draft"));
            Assert.Equal(HeaderFooterSlotKind.FirstHeader, view.HeaderFooterCaretInfo?.Slot);
            Assert.True(view.FindNext("draft"));
            Assert.Equal(HeaderFooterSlotKind.EvenFooter, view.HeaderFooterCaretInfo?.Slot);
            Assert.True(view.ReplaceNext("draft", "final"));
            Assert.Equal("final even", doc.FinalSectionHeadersFooters.EvenFooter!.PlainText);
            view.Undo();
            Assert.Equal("draft even", doc.FinalSectionHeadersFooters.EvenFooter!.PlainText);
        });
        Assert.True(ran);
    }
}
