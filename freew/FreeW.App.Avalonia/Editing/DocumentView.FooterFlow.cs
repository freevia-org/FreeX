using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private double EmitFooterFlow(HeaderFooter footer, double y, double width,
        string pageNumberText, int pageCount, Func<int, HfTarget?>? targetFactory,
        HeaderFooterSlotKind slot, int pageNumber, int sectionOrdinal,
        int sectionRelativePageNumber, int sectionPageCount)
    {
        // Ordered roots and table-cell paragraphs already account for source spacing in their
        // own emitters. Empty editing chrome is not an authored paragraph-spacing instruction.
        if (footer.HasOrderedBlocks || footer.Table is not null || !footer.HasContent)
            return EmitHfParagraphs(footer, y, width, pageNumberText, pageCount, targetFactory,
                slot, pageNumber, sectionOrdinal, sectionRelativePageNumber, sectionPageCount);

        // Honor the roots supplied by a legacy flat model without changing that model or the
        // header emitter. This cannot recover table/anchor structure already lost on import.
        for (var index = 0; index < footer.Paragraphs.Count; index++)
        {
            var paragraph = footer.Paragraphs[index];
            var formatting = ResolveParagraphFmt(paragraph);
            y += Math.Max(0, formatting.SpaceBeforePt) * PxPerPoint;
            var adapter = new HeaderFooter(); adapter.Paragraphs.Add(paragraph);
            var target = targetFactory?.Invoke(index);
            y = EmitHfParagraphs(adapter, y, width, pageNumberText, pageCount, _ => target,
                slot, pageNumber, sectionOrdinal, sectionRelativePageNumber, sectionPageCount);
            y += Math.Max(0, formatting.SpaceAfterPt) * PxPerPoint;
        }
        return y;
    }
}
