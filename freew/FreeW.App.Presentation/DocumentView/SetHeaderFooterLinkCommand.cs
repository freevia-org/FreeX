using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Changes one section's linkage without losing its own definition on undo.</summary>
public sealed class SetHeaderFooterLinkCommand(
    IReadOnlyList<Section> sections, int sectionIndex, HeaderFooterSlotKind slot, bool linked) : IDocumentCommand
{
    private HeaderFooter? _before;
    private HeaderFooter? _after;
    private bool _initialized;

    public string Label => "Link header/footer to previous";

    public bool HasEffect(IDocumentCommandContext context) =>
        sectionIndex > 0 && sectionIndex < sections.Count
        && HeaderFooterSectionLinkPlanner.IsLinkedToPrevious(sections, sectionIndex, slot) != linked;

    public void Apply(IDocumentCommandContext context)
    {
        var store = sections[sectionIndex].HeadersFooters;
        if (!_initialized)
        {
            _before = HeaderFooterDialogPlanner.GetSlot(store, slot);
            HeaderFooterSectionLinkPlanner.SetLinkedToPrevious(sections, sectionIndex, slot, linked);
            _after = HeaderFooterDialogPlanner.GetSlot(store, slot);
            _initialized = true;
        }
        else
        {
            HeaderFooterDialogPlanner.SetSlot(store, slot, _after);
        }
    }

    public void Revert(IDocumentCommandContext context) =>
        HeaderFooterDialogPlanner.SetSlot(sections[sectionIndex].HeadersFooters, slot, _before);
}
