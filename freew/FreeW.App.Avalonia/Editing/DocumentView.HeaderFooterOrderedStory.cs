using FreeW.App.Presentation.Ribbon;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private static bool HfBlockOwnerIsLocked(HfTarget target, Paragraph paragraph) =>
        ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl)
        || target.SourceAddress?.Container.Path.Any(step =>
            ContentControlInteractionPlanner.IsBlockContentControlLocked(step.Table.BlockContentControl)
            || ContentControlInteractionPlanner.IsContentControlLocked(step.Row.RowContentControl?.Properties)
            || ContentControlInteractionPlanner.IsContentControlLocked(step.Cell.CellContentControl?.Properties)) == true;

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
        var floating = ReferenceEquals(blocks, story.OrderedBlocks) ? PlanFooterFloatingFlow(blocks, slot, pageNumber) : null;
        var anchorY = y;
        var blockOrdinal = -1;
        foreach (var block in blocks)
        {
            blockOrdinal++;
            if (block is Table table)
            {
                if (ReferenceEquals(table, floating?.Table)) continue;
                y = EmitHfTable(story, table, y, width, pageNumberText, pageCount, targetFactory,
                    slot, pageNumber, sectionOrdinal, sectionRelativePageNumber, sectionPageCount);
                continue;
            }
            var paragraph = (Paragraph)block;
            var index = story.Paragraphs.IndexOf(paragraph);
            var target = targetFactory?.Invoke(index);
            var formatting = ResolveParagraphFmt(paragraph);
            // Use this physical story sequence, never the flattened paragraph list: a table
            // ends adjacency. The legacy one-paragraph adapter below supplies line height only.
            var spacing = DocumentBodyParagraphLayoutPlanner.Spacing(_doc, blocks, blockOrdinal, formatting);
            formatting = formatting with { SpaceBeforePt = spacing.BeforePt, SpaceAfterPt = spacing.AfterPt };
            y += Math.Max(0, formatting.SpaceBeforePt) * PxPerPoint;
            var paragraphTop = y;
            var paragraphFirst = _headerFooterItems.Count;
            if (ReferenceEquals(paragraph, floating?.Anchor)) anchorY = y;
            if (paragraph.Runs.Count == 0)
                y = EmitOrderedHeaderFooterBlank(paragraph, y, width, target, slot, false);
            else
            {
                var adapter = new HeaderFooter(); adapter.Paragraphs.Add(paragraph);
                y = EmitHfParagraphs(adapter, y, width, pageNumberText, pageCount, _ => target,
                    slot, pageNumber, sectionOrdinal, sectionRelativePageNumber, sectionPageCount, captureDecorations: false);
            }
            CaptureHeaderFooterParagraphDecoration(story, paragraph, blockOrdinal, formatting, paragraphFirst,
                _contentLeft, paragraphTop, width, y - paragraphTop, pageNumber - 1);
            y += Math.Max(0, formatting.SpaceAfterPt) * PxPerPoint;
        }
        if (floating is not null)
            // Native table text, cell surfaces, clips and source targets share the anchor position.
            // Floating paint does not extend the inline footer story's bottom-anchored flow.
            _ = EmitHfTable(story, floating.Table, anchorY + floating.OffsetDip, width, pageNumberText,
                pageCount, targetFactory, slot, pageNumber, sectionOrdinal, sectionRelativePageNumber, sectionPageCount);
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
