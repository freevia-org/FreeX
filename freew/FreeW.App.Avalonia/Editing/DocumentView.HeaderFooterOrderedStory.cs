using FreeW.App.Presentation.Ribbon;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // A gesture composite historically swallows child Undo exceptions. This narrow guard runs
    // outside it, so unsupported ordered-node sharing is refused before caret/history publication.
    // It does not claim to make arbitrary composite undo failures atomic.
    private sealed class OrderedHeaderFooterHistoryGuard(IDocumentCommand command) : IDocumentCommand
    {
        public string Label => command.Label;
        public int EstimatedBytes => command.EstimatedBytes;
        public DocumentCommandMutationKind MutationKind => command.MutationKind;
        public bool HasEffect(IDocumentCommandContext context) => command.HasEffect(context);
        public void Apply(IDocumentCommandContext context)
        { HeaderFooter.ValidateOrderedDocumentOwnership(context.Document); command.Apply(context); }
        public void Revert(IDocumentCommandContext context)
        { HeaderFooter.ValidateOrderedDocumentOwnership(context.Document); command.Revert(context); }
    }

    private static bool HfBlockOwnerIsLocked(HfTarget target, Paragraph paragraph) =>
        ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl)
        || target.SourceAddress?.Container.Path.Any(step =>
            ContentControlInteractionPlanner.IsBlockContentControlLocked(step.Table.BlockContentControl)) == true;

    private HfTarget HfTargetAt(HfTarget target, int paragraphIndex)
    {
        var story = HeaderFooterDialogPlanner.GetSlot(ResolveHfStore(target)!, target.Slot);
        return target with
        {
            ParaIdx = paragraphIndex,
            SourceAddress = story is { HasOrderedBlocks: true } && paragraphIndex >= 0 && paragraphIndex < story.Paragraphs.Count
                ? story.ResolveParagraph(paragraphIndex) : null,
        };
    }

    private HfTarget ResolveOrderedHfTarget(HfTarget target)
    {
        if (target.SourceAddress is not { } address) return target;
        var story = HeaderFooterDialogPlanner.GetSlot(ResolveHfStore(target)!, target.Slot);
        if (story is not { HasOrderedBlocks: true } || !story.TryGetFlatIndex(address, out var index))
            throw new HeaderFooterIntegrityException("StaleAddress", "The header/footer caret's original paragraph owner changed.");
        return target with { ParaIdx = index };
    }

    private void ResolveOrderedHfSelectionOwners()
    {
        if (_hfCaret is { } caret) _hfCaret = (ResolveOrderedHfTarget(caret.Target), caret.Offset);
        if (_hfSelectionAnchor is { } anchor) _hfSelectionAnchor = (ResolveOrderedHfTarget(anchor.Target), anchor.Offset);
    }

    private double EmitOrderedHeaderFooterBlocks(HeaderFooter story, IReadOnlyList<Block> blocks,
        double y, double width, string pageNumberText, int pageCount, Func<int, HfTarget?>? targetFactory,
        HeaderFooterSlotKind slot, int pageNumber, int sectionOrdinal, int sectionRelativePageNumber, int sectionPageCount)
    {
        story.EnsureValidStructure();
        foreach (var block in blocks)
        {
            if (block is Table table)
            {
                y = EmitHfTable(story, table, y, width, pageNumberText, pageCount, targetFactory,
                    slot, pageNumber, sectionOrdinal, sectionRelativePageNumber, sectionPageCount);
                continue;
            }
            var paragraph = (Paragraph)block;
            var index = story.Paragraphs.IndexOf(paragraph);
            var target = targetFactory?.Invoke(index);
            var formatting = ResolveParagraphFmt(paragraph);
            y += Math.Max(0, formatting.SpaceBeforePt) * PxPerPoint;
            if (paragraph.Runs.Count == 0)
                y = EmitOrderedHeaderFooterBlank(paragraph, y, width, target, slot, false);
            else
            {
                var adapter = new HeaderFooter(); adapter.Paragraphs.Add(paragraph);
                y = EmitHfParagraphs(adapter, y, width, pageNumberText, pageCount, _ => target,
                    slot, pageNumber, sectionOrdinal, sectionRelativePageNumber, sectionPageCount);
            }
            y += Math.Max(0, formatting.SpaceAfterPt) * PxPerPoint;
        }
        return y;
    }

    private double EmitOrderedHeaderFooterBlank(Paragraph paragraph, double y, double width,
        HfTarget? target, HeaderFooterSlotKind slot, bool tableBold)
    {
        var formatting = ResolveRunFmt(paragraph.MarkFormatting ?? RunFormatting.Default, paragraph, null);
        var layout = BuildHeaderFooterTableParagraphLayout(paragraph, width, true, tableBold, paragraph.MarkFormatting);
        var item = new HfRenderItem
        {
            Text = string.Empty, Fmt = formatting, Slot = slot, X = _contentLeft, Y = y,
            AvailableWidth = width, Alignment = ResolveParagraphFmt(paragraph).Alignment,
            Target = target, OwnerTarget = target, LineHeight = layout.Height, Height = layout.Height,
        };
        _headerFooterItems.Add(item); _headerFooterTableParagraphs.Add(item, layout);
        return y + layout.Height;
    }
}
