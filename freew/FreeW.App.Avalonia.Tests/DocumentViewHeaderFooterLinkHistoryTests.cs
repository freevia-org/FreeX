using Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewHeaderFooterLinkHistoryTests
{
    [Fact]
    public async Task Link_toggle_notifies_document_changes_and_is_undoable()
    {
        Assert.True(await HeadlessUiThread.Run(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Section(new PageSettings(), SectionBreakKind.NextPage);
            var inherited = new HeaderFooter("first header");
            first.HeadersFooters.Header = inherited;
            doc.Blocks.Add(new Paragraph("first") { SectionBreak = first });
            doc.Blocks.Add(new Paragraph("second"));
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(900, 3000));
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
            // Opening the final slot materializes it. Navigate from the first section back to
            // the linked final section after restoring its initially absent definition.
            doc.FinalSectionHeadersFooters.Header = null;
            view.MoveHeaderFooterSection(-1);
            view.MoveHeaderFooterSection(1);
            Assert.Equal(1, view.ActiveHeaderFooterSectionSlot.SectionIndex);
            Assert.True(view.ActiveHeaderFooterSectionSlot.IsLinkedToPrevious);
            var changes = 0;
            view.DocumentChanged += () => changes++;

            view.ToggleHeaderFooterLinkToPrevious();
            var own = doc.Sections[1].HeadersFooters.Header;
            Assert.NotNull(own);
            Assert.NotSame(inherited, own);
            Assert.Equal("first header", own!.PlainText);
            Assert.Equal(1, changes);
            view.Undo();
            Assert.Null(doc.Sections[1].HeadersFooters.Header);
            view.Redo();
            Assert.Same(own, doc.Sections[1].HeadersFooters.Header);
            view.EditHeaderFooterSlot(HeaderFooterSlotKind.Header);
            if (view.ActiveHeaderFooterSectionSlot.SectionIndex == 0)
                view.MoveHeaderFooterSection(1);
            view.ToggleHeaderFooterLinkToPrevious();
            Assert.Null(doc.Sections[1].HeadersFooters.Header);
            view.Undo();
            Assert.Same(own, doc.Sections[1].HeadersFooters.Header);
            view.Redo();
            Assert.Null(doc.Sections[1].HeadersFooters.Header);
            Assert.Equal(6, changes);
        }));
    }
}
