using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    /// <summary>Moves the in-place header/footer caret to the adjacent logical section.</summary>
    public void MoveHeaderFooterSection(int direction)
    {
        if (IsEditingLocked)
            return;

        var current = ActiveHeaderFooterSectionSlot;
        if (HeaderFooterSectionLinkPlanner.PlanAdjacentSection(_doc.Sections, current.SectionIndex, direction)
            is not { } next)
            return;

        var slot = HeaderFooterSectionLinkPlanner.ResolveSlotForSection(_doc.Sections[next], current.Slot);
        var target = MakeHfTarget(next, slot, 0);
        var store = ResolveHfStore(target)!;
        var story = HeaderFooterDialogPlanner.GetSlot(store, slot);
        if (story is null)
        {
            story = new HeaderFooter();
            HeaderFooterDialogPlanner.SetSlot(store, slot, story);
        }
        if (story.Paragraphs.Count == 0)
            story.Paragraphs.Add(new Paragraph());

        // Section-scoped commands use the body caret's block. Keep it in the section being viewed
        // while the actual editing caret addresses the persisted owner of the linked slot.
        var blockSections = HeaderFooterPagePlanner.MapBlocksToSections(_doc.Blocks, _doc.Sections.Count);
        var fallbackBlock = -1;
        for (var block = 0; block < blockSections.Length; block++)
        {
            if (blockSections[block] != next)
                continue;
            if (fallbackBlock < 0)
                fallbackBlock = block;
            if (_doc.Blocks[block] is not Paragraph)
                continue;
            MoveCaretToBlock(block, 0);
            fallbackBlock = -1;
            break;
        }
        if (fallbackBlock >= 0)
            MoveCaretToBlock(fallbackBlock, 0);

        PlaceCaretInHeaderFooter(target, 0);
        Relayout(_laidOutWidth > 0 ? _laidOutWidth : FallbackWidth);
        Focus();
        ScrollToCaretRequested?.Invoke();
    }
}
