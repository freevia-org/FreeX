using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class HeaderFooterLinkHistoryTests
{
    [Theory]
    [InlineData(HeaderFooterSlotKind.Header)]
    [InlineData(HeaderFooterSlotKind.Footer)]
    [InlineData(HeaderFooterSlotKind.FirstHeader)]
    [InlineData(HeaderFooterSlotKind.EvenFooter)]
    public void Link_changes_restore_exact_definitions_and_notify_on_undo_redo(HeaderFooterSlotKind slot)
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("first") { SectionBreak = new Section(new PageSettings()) });
        doc.Blocks.Add(new Paragraph("second"));
        var inherited = new HeaderFooter("inherited");
        HeaderFooterDialogPlanner.SetSlot(doc.Sections[0].HeadersFooters, slot, inherited);
        var bus = new DocumentCommandBus(new Context(doc));
        var changes = 0;
        bus.Changed += () => changes++;

        bus.Execute(new SetHeaderFooterLinkCommand(doc.Sections, 1, slot, linked: false));
        var own = HeaderFooterDialogPlanner.GetSlot(doc.Sections[1].HeadersFooters, slot);
        Assert.NotNull(own);
        Assert.NotSame(inherited, own);
        Assert.Equal("inherited", own!.PlainText);
        Assert.Equal(1, changes);
        Assert.True(bus.Undo());
        Assert.Null(HeaderFooterDialogPlanner.GetSlot(doc.Sections[1].HeadersFooters, slot));
        Assert.True(bus.Redo());
        Assert.Same(own, HeaderFooterDialogPlanner.GetSlot(doc.Sections[1].HeadersFooters, slot));

        bus.Execute(new SetHeaderFooterLinkCommand(doc.Sections, 1, slot, linked: true));
        Assert.Same(inherited, HeaderFooterSectionLinkPlanner.Describe(doc.Sections, 1, slot).Content);
        Assert.True(bus.Undo());
        Assert.Same(own, HeaderFooterDialogPlanner.GetSlot(doc.Sections[1].HeadersFooters, slot));
        Assert.True(bus.Redo());
        Assert.Null(HeaderFooterDialogPlanner.GetSlot(doc.Sections[1].HeadersFooters, slot));
        Assert.Equal(6, changes);
    }

    [Fact]
    public void Invalid_or_unchanged_link_does_not_clear_redo()
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph("first") { SectionBreak = new Section(new PageSettings()) });
        doc.Blocks.Add(new Paragraph("second"));
        var bus = new DocumentCommandBus(new Context(doc));
        bus.Execute(new SetHeaderFooterLinkCommand(doc.Sections, 1, HeaderFooterSlotKind.Header, linked: false));
        Assert.True(bus.Undo());
        bus.Execute(new SetHeaderFooterLinkCommand(doc.Sections, 0, HeaderFooterSlotKind.Header, linked: false));
        bus.Execute(new SetHeaderFooterLinkCommand(doc.Sections, 1, HeaderFooterSlotKind.Header, linked: true));
        Assert.True(bus.Redo());
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document => document;
    }
}
