using FreeW.Core.Model;
using FreeW.App.Presentation.Ribbon;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Undoably replaces a contiguous paragraph span inside a section header/footer slot.</summary>
public sealed class SpliceHeaderFooterParagraphsCommand(
    int sectionIndex,
    bool useFinalSectionStore,
    int slot,
    int firstParagraphIndex,
    int removeCount,
    Func<IReadOnlyList<Paragraph>> buildReplacement,
    HeaderFooterParagraphAddress? ownerAddress = null) : IDocumentCommand
{
    private List<Paragraph>? _removed;
    private HeaderFooterTableParagraphAddress? _tableAddress;
    private int _insertedCount;
    private HeaderFooterEditReceipt? _orderedReceipt;
    private IReadOnlyList<Paragraph>? _orderedReplacement;
    private HeaderFooterTableCellDeletePlan[]? _orderedPlans;
    private Paragraph? _resultParagraph;
    private int _resultOffset;

    /// <summary>Source-backed caret after an ordered Apply/Redo; null after Undo or an empty splice.</summary>
    public HeaderFooterTextPosition? ResultCaret { get; private set; }

    /// <summary>Publishes every ordered deletion segment as one atomic canonical edit.</summary>
    public static SpliceHeaderFooterParagraphsCommand ForOrderedDeletePlan(int sectionIndex, bool useFinalSectionStore,
        HeaderFooterSlotKind slot, HeaderFooterTableDeletePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var segments = plan.CellPlans.ToArray();
        if (segments.Length == 0 || segments.Any(segment => segment.Source is null
            || !ReferenceEquals(segment.Address, segment.Source.Address)
            || segment.FirstParagraphIndex != segment.Source.InitialFirstIndex || segment.RemoveCount != segment.Source.Count))
            throw new ArgumentException("An ordered planner result with captured source owners is required.", nameof(plan));
        return new(sectionIndex, useFinalSectionStore, HeaderFooterDialogPlanner.CommandSlotIndexFor(slot), 0, 0, () => []) { _orderedPlans = segments };
    }

    /// <summary>Uses the same atomic owner/source validation for a single ordered text plan.</summary>
    public static SpliceHeaderFooterParagraphsCommand ForOrderedTextPlan(int sectionIndex, bool useFinalSectionStore,
        HeaderFooterSlotKind slot, HeaderFooterTextDeletePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var segment = new HeaderFooterTableCellDeletePlan(plan.FirstParagraphIndex, plan.RemoveCount, plan.ReplacementParagraphs)
        { Address = plan.Address, Source = plan.Source };
        return ForOrderedDeletePlan(sectionIndex, useFinalSectionStore, slot, new(plan.Caret, [segment]));
    }

    public string Label => "Edit header/footer";

    public void Apply(IDocumentCommandContext context)
    {
        ResultCaret = null;
        _removed = null;
        _tableAddress = null;
        _insertedCount = 0;
        var story = HeaderFooterCommandAddress.ResolveStory(
            context.Document,
            sectionIndex,
            useFinalSectionStore,
            slot);
        if (_orderedReceipt is not null)
        {
            EnsureReceiptOwner(story);
            HeaderFooter.ValidateOrderedDocumentOwnership(context.Document);
            _orderedReceipt.Redo();
            RebindResultCaret(story!);
            return;
        }
        if (_orderedPlans is not null || ownerAddress is not null || story?.HasOrderedBlocks == true)
        {
            if (story is null || !story.HasOrderedBlocks)
                throw new HeaderFooterIntegrityException("StaleAddress", "The ordered edit no longer belongs to this slot.");
            story.EnsureValidStructure();
            HeaderFooter.ValidateOrderedDocumentOwnership(context.Document);
            var requests = new List<HeaderFooterEditRequest>();
            if (_orderedPlans is not null)
            {
                // Validate every run/field source and owner before rebuilding any detached segment.
                foreach (var segment in _orderedPlans) segment.Source!.Validate(story);
                var replacements = _orderedPlans.Select(segment => segment.Source!.Rebuild(story)).ToArray();
                _resultParagraph = replacements[0].ReplacementParagraphs.FirstOrDefault();
                _resultOffset = replacements[0].Caret.Offset;
                for (var index = 0; index < _orderedPlans.Length; index++)
                {
                    var source = _orderedPlans[index].Source!;
                    requests.Add(story.CreateParagraphSpliceRequest(source.Address, source.Count, replacements[index].ReplacementParagraphs));
                }
            }
            else
            {
                if (story.Paragraphs.Count == 0) return;
                var orderedAt = Math.Clamp(firstParagraphIndex, 0, story.Paragraphs.Count - 1);
                var orderedAddress = ownerAddress ?? story.ResolveParagraph(orderedAt);
                if (!story.TryGetFlatIndex(orderedAddress, out orderedAt))
                    throw new HeaderFooterIntegrityException("StaleAddress", "The paragraph owner changed after the edit was planned.");
                var count = Math.Clamp(removeCount, 0, story.Paragraphs.Count - orderedAt);
                if (!story.CanSpliceParagraphs(orderedAt, count)) return;
                _orderedReplacement ??= buildReplacement().ToArray();
                _resultParagraph = _orderedReplacement.FirstOrDefault(); _resultOffset = 0;
                requests.Add(story.CreateParagraphSpliceRequest(orderedAddress, count, _orderedReplacement));
            }
            _orderedReceipt = story.PrepareBatch(requests).Apply();
            RebindResultCaret(story);
            return;
        }
        if (story is null || story.Paragraphs.Count == 0)
            return;

        var paragraphs = story.Paragraphs;
        var at = Math.Clamp(firstParagraphIndex, 0, paragraphs.Count - 1);
        var actualRemoveCount = Math.Clamp(removeCount, 0, paragraphs.Count - at);
        if (!HeaderFooterTableParagraphMap.CanSplice(story, at, actualRemoveCount))
            return;

        var tableAddress = HeaderFooterTableParagraphMap.TryResolveAddress(story, at, out var resolvedAddress)
            ? resolvedAddress
            : (HeaderFooterTableParagraphAddress?)null;
        var replacement = buildReplacement();
        if (tableAddress is not null && replacement.Count == 0)
            return;

        _removed = paragraphs.GetRange(at, actualRemoveCount);
        _tableAddress = tableAddress;
        paragraphs.RemoveRange(at, actualRemoveCount);
        paragraphs.InsertRange(at, replacement);
        if (_tableAddress is { } address && story.Table is { } table)
        {
            var cellParagraphs = table.Rows[address.RowIndex].Cells[address.CellIndex].Paragraphs;
            cellParagraphs.RemoveRange(address.CellParagraphIndex, actualRemoveCount);
            cellParagraphs.InsertRange(address.CellParagraphIndex, replacement);
        }
        _insertedCount = replacement.Count;
    }

    private void RebindResultCaret(HeaderFooter story)
    {
        if (_resultParagraph is null) return;
        var index = story.Paragraphs.IndexOf(_resultParagraph);
        if (index < 0) throw new HeaderFooterIntegrityException("StaleAddress", "The resulting caret paragraph is no longer owned by this story.");
        ResultCaret = new(index, Math.Clamp(_resultOffset, 0, _resultParagraph.PlainText.Length));
    }

    private void EnsureReceiptOwner(HeaderFooter? story)
    {
        if (!ReferenceEquals(story, _orderedReceipt!.Story))
            throw new HeaderFooterIntegrityException("StaleAddress", "The original ordered edit no longer owns this slot.");
    }

    public void Revert(IDocumentCommandContext context)
    {
        ResultCaret = null;
        if (_orderedReceipt is not null)
        {
            EnsureReceiptOwner(HeaderFooterCommandAddress.ResolveStory(context.Document, sectionIndex, useFinalSectionStore, slot));
            HeaderFooter.ValidateOrderedDocumentOwnership(context.Document);
            _orderedReceipt.Undo();
            return;
        }
        if (_removed is null)
            return;
        var story = HeaderFooterCommandAddress.ResolveStory(
            context.Document,
            sectionIndex,
            useFinalSectionStore,
            slot);
        if (story is null)
            return;

        var paragraphs = story.Paragraphs;
        var at = Math.Clamp(firstParagraphIndex, 0, paragraphs.Count);
        var count = Math.Clamp(_insertedCount, 0, paragraphs.Count - at);
        paragraphs.RemoveRange(at, count);
        paragraphs.InsertRange(at, _removed);
        if (_tableAddress is { } address && story.Table is { } table)
        {
            var cellParagraphs = table.Rows[address.RowIndex].Cells[address.CellIndex].Paragraphs;
            var cellCount = Math.Clamp(_insertedCount, 0, cellParagraphs.Count - address.CellParagraphIndex);
            cellParagraphs.RemoveRange(address.CellParagraphIndex, cellCount);
            cellParagraphs.InsertRange(address.CellParagraphIndex, _removed);
        }
    }
}

internal static class HeaderFooterCommandAddress
{
    public static HeaderFooter? ResolveStory(
        TextDocument document,
        int sectionIndex,
        bool useFinalSectionStore,
        int slot)
    {
        var store = useFinalSectionStore || sectionIndex < 0 || sectionIndex >= document.Sections.Count
            ? document.FinalSectionHeadersFooters
            : document.Sections[sectionIndex].HeadersFooters;
        return slot switch
        {
            0 => store.Header,
            1 => store.Footer,
            2 => store.FirstHeader,
            3 => store.FirstFooter,
            4 => store.EvenHeader,
            5 => store.EvenFooter,
            _ => null
        };
    }
}
