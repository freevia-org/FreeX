namespace FreeW.Core.Model;

/// <summary>
/// An immutable source owner for an ordered header/footer paragraph. It follows the same paragraph
/// through sibling reordering, while replacement slots, wrappers and table groups are different owners.
/// </summary>
public sealed class OrderedStoryParagraphOwner
{
    private readonly TextDocument _document;
    private readonly SectionHeadersFooters _store;
    private readonly StoryHeaderFooterSlot _slot;
    private readonly HeaderFooter _region;
    private readonly HeaderFooterParagraphAddress _source;

    private OrderedStoryParagraphOwner(TextDocument document, SectionHeadersFooters store,
        StoryHeaderFooterSlot slot, HeaderFooter region, HeaderFooterParagraphAddress source)
    { _document = document; _store = store; _slot = slot; _region = region; _source = source; }

    /// <summary>Captures an ordered header/footer owner; other story kinds retain their existing route.</summary>
    public static OrderedStoryParagraphOwner? Capture(TextDocument document, StoryParagraphAddress address)
    {
        ArgumentNullException.ThrowIfNull(document);
        var story = DocumentStories.Resolve(document, address);
        if (story is not { Kind: DocumentStoryKind.HeaderFooter }) return null;
        var sections = document.Sections;
        if (story.StoryNumber <= 0 || story.StoryNumber > sections.Count) return null;
        var store = sections[story.StoryNumber - 1].HeadersFooters;
        var region = Slot(store, story.Slot);
        if (region is not { HasOrderedBlocks: true }) return null;
        var index = region.Paragraphs.FindIndex(paragraph => ReferenceEquals(paragraph, story.Paragraph));
        if (index < 0) throw Stale();
        return new(document, store, story.Slot, region, region.ResolveParagraph(index));
    }

    /// <summary>Resolves the original source and current walk address, refusing a different owner.</summary>
    public StoryParagraph Resolve(TextDocument current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (!ReferenceEquals(current, _document)
            || !current.Sections.Any(section => ReferenceEquals(section.HeadersFooters, _store))
            || !ReferenceEquals(Slot(_store, _slot), _region))
            throw Stale();
        HeaderFooter.ValidateOrderedDocumentOwnership(current);
        if (!_region.TryGetFlatIndex(_source, out _)) throw Stale();
        return DocumentStories.Enumerate(current).FirstOrDefault(story =>
            story.Kind == DocumentStoryKind.HeaderFooter && ReferenceEquals(story.Paragraph, _source.Paragraph))
            ?? throw Stale();
    }

    private static HeaderFooter? Slot(SectionHeadersFooters store, StoryHeaderFooterSlot slot) => slot switch
    {
        StoryHeaderFooterSlot.Header => store.Header,
        StoryHeaderFooterSlot.Footer => store.Footer,
        StoryHeaderFooterSlot.FirstHeader => store.FirstHeader,
        StoryHeaderFooterSlot.FirstFooter => store.FirstFooter,
        StoryHeaderFooterSlot.EvenHeader => store.EvenHeader,
        StoryHeaderFooterSlot.EvenFooter => store.EvenFooter,
        _ => null,
    };

    private static HeaderFooterIntegrityException Stale() =>
        new("StaleStoryCommandOwner", "The ordered header/footer source's original paragraph owner changed.");
}
