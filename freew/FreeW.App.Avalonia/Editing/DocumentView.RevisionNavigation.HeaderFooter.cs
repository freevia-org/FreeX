using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool TryNavigateHeaderFooterRevision(RevisionNavigationTarget navigation)
    {
        if (navigation.HeaderFooter is not { } route || navigation.Note is not null
            || navigation.Shape is not null || !navigation.IsCurrent(_doc)) return false;
        var source = _doc;
        var binding = _caretBindingIdentity;
        bool Current()
        {
            if (!RevisionNavigationCurrent(navigation, source, binding)) return false;
            try { route.Story.EnsureValidStructure(); return true; }
            catch (HeaderFooterIntegrityException) { return false; }
        }
        if (!Current()) return false;

        var sections = source.Sections;
        if (route.SectionIndex < 0 || route.SectionIndex >= sections.Count
            || !ReferenceEquals(sections[route.SectionIndex].HeadersFooters, route.Store)
            || (route.Section is null
                ? route.SectionIndex != sections.Count - 1 || !ReferenceEquals(source.FinalSectionHeadersFooters, route.Store)
                : !ReferenceEquals(sections[route.SectionIndex], route.Section))) return false;

        // Core and presentation deliberately use different First/Even slot orders.
        var slot = route.Slot switch
        {
            StoryHeaderFooterSlot.Header => HeaderFooterSlotKind.Header,
            StoryHeaderFooterSlot.Footer => HeaderFooterSlotKind.Footer,
            StoryHeaderFooterSlot.FirstHeader => HeaderFooterSlotKind.FirstHeader,
            StoryHeaderFooterSlot.FirstFooter => HeaderFooterSlotKind.FirstFooter,
            StoryHeaderFooterSlot.EvenHeader => HeaderFooterSlotKind.EvenHeader,
            StoryHeaderFooterSlot.EvenFooter => HeaderFooterSlotKind.EvenFooter,
            _ => (HeaderFooterSlotKind?)null,
        };
        var paragraphIndex = route.DisplayParagraphIndex;
        if (slot is null || !ReferenceEquals(HeaderFooterDialogPlanner.GetSlot(route.Store, slot.Value), route.Story)
            || route.Story.IsReadOnly || paragraphIndex < 0 || paragraphIndex >= route.Story.Paragraphs.Count
            || !ReferenceEquals(route.Story.Paragraphs[paragraphIndex], navigation.Paragraph)) return false;
        // Legacy layout keys a paragraph by its flat alias. A repeated alias has no unique
        // native band yet; never paint the first occurrence for a different physical cell.
        if (!route.Story.HasOrderedBlocks
            && route.Story.Paragraphs.Count(paragraph => ReferenceEquals(paragraph, navigation.Paragraph)) != 1) return false;

        if (ViewMode != DocumentViewMode.PrintLayout) ViewMode = DocumentViewMode.PrintLayout;
        if (!Current()) return false;
        Relayout(_laidOutWidth > 0 ? _laidOutWidth : FallbackWidth);
        if (!Current() || !HasRevisionHeaderFooterDisplaySlot(route, slot.Value)) return false;

        HfTarget caret;
        try
        {
            // Membership was checked against the exact authored attachment above. Normalize
            // only the native render key, which can share a store with the final section.
            caret = MakeHfTarget(route.Store, slot.Value, paragraphIndex)
                with { DisplaySectionIndex = route.SectionIndex };
            if (!ReferenceEquals(ResolveHfSourceStore(caret), route.Store)
                || !ReferenceEquals(GetHfParagraph(caret), navigation.Paragraph)) return false;
        }
        catch (HeaderFooterIntegrityException) { return false; }
        if (!Current()) return false;

        ClearRevisionNavigationRegions();
        PlaceCaretInHeaderFooter(caret, 0);
        if (!Current()) return false;
        Relayout(_laidOutWidth > 0 ? _laidOutWidth : FallbackWidth);
        return Current() && _hfCaret is { } placed && placed.Target.Equals(caret) && placed.Offset == 0
            && TryGetHfCaretRect(out var rectangle) && rectangle.Width > 0 && rectangle.Height > 0;
    }

    private bool HasRevisionHeaderFooterDisplaySlot(RevisionNavigationHeaderFooter route, HeaderFooterSlotKind slot)
    {
        var assignments = ComputeBlockPageAssignments(_pageCount);
        var pages = HeaderFooterPagePlanner.MapPagesToSections(_doc, assignments, _pageCount);
        var numbering = PageNumberFormatDialogPlanner.BuildDisplayPlans(pages, _doc, assignments);
        var oddEven = HeaderFooterPagePlanner.UsesDifferentOddEvenPages(_doc);
        for (var index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            if (page.SectionIndex != route.SectionIndex) continue;
            var slots = HeaderFooterPagePlanner.ResolveSlots(page.HeadersFooters, page.SectionRelativePageNumber,
                page.PageSettings, oddEven, numbering[index].LogicalPageNumber);
            if (HeaderFooterDialogPlanner.IsFooterSlot(slot)
                ? slots.FooterSlot == slot && ReferenceEquals(slots.Footer, route.Story)
                : slots.HeaderSlot == slot && ReferenceEquals(slots.Header, route.Story)) return true;
        }
        return false;
    }
}
