using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Slot creation and the first edit share an undo group. Navigation itself never writes a slot.
    private bool EnsureHfParagraphForEdit(HfTarget target)
    {
        var store = ResolveHfStore(target);
        if (store is null || target.ParaIdx != 0)
            return false;
        var previous = HeaderFooterDialogPlanner.GetSlot(store, target.Slot);
        if (previous?.Paragraphs.Count > 0)
            return false;
        if (previous?.Table is not null)
            return false;
        var replacement = DocumentModelCloner.CloneHeaderFooter(previous, RevisionClonePolicy.Preserve)
            ?? new HeaderFooter();
        replacement.Paragraphs.Add(new Paragraph());
        _bus.Execute(new SetVirtualHeaderFooterCommand(store, target.Slot, replacement));
        return true;
    }

    private sealed class SetVirtualHeaderFooterCommand(
        SectionHeadersFooters store, HeaderFooterSlotKind slot, HeaderFooter value) : IDocumentCommand
    {
        private HeaderFooter? _previous;
        public string Label => "Create header/footer";
        public void Apply(IDocumentCommandContext context)
        {
            _previous = HeaderFooterDialogPlanner.GetSlot(store, slot);
            HeaderFooterDialogPlanner.SetSlot(store, slot, value);
        }
        public void Revert(IDocumentCommandContext context) =>
            HeaderFooterDialogPlanner.SetSlot(store, slot, _previous);
    }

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
        // A missing story is represented by a virtual empty band until an edit creates its owner.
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
