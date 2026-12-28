using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class FindReplaceSectionHeaderTests
{
    [Fact]
    public async Task FindAndReplaceAcrossNonFinalDefaultSlotsAndFinalSection()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Section(new PageSettings(), SectionBreakKind.NextPage);
            first.HeadersFooters.Header = new HeaderFooter("draft first header");
            first.HeadersFooters.Footer = new HeaderFooter("draft first footer");
            doc.Blocks.Add(new Paragraph("First body") { SectionBreak = first });
            doc.Blocks.Add(new Paragraph("Final body"));
            doc.Header = new HeaderFooter("draft final header");
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 4000));

            // The existing default-final slot is visited first, then the additional section slots.
            Assert.True(view.FindNext("draft"));
            Assert.Equal(HeaderFooterSlotKind.Header, view.HeaderFooterCaretInfo?.Slot);
            Assert.True(view.FindNext("draft"));
            Assert.Equal(0, view.HeaderFooterCaretInfo?.SectionIndex);
            Assert.Equal(HeaderFooterSlotKind.Header, view.HeaderFooterCaretInfo?.Slot);
            Assert.True(view.FindNext("draft"));
            Assert.Equal(0, view.HeaderFooterCaretInfo?.SectionIndex);
            Assert.Equal(HeaderFooterSlotKind.Footer, view.HeaderFooterCaretInfo?.Slot);
            Assert.True(view.ReplaceNext("draft", "final"));
            Assert.Equal("final first footer", first.HeadersFooters.Footer!.PlainText);
            Assert.Equal("draft final header", doc.Header!.PlainText);
            view.Undo();
            Assert.Equal("draft first footer", first.HeadersFooters.Footer!.PlainText);
            Assert.True(view.FindNext("draft"));
        });
        Assert.True(ran);
    }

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
