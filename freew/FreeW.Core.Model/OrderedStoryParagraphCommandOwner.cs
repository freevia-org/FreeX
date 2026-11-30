namespace FreeW.Core.Model;

/// <summary>
/// The source owner of an ordered header/footer run command. Paragraph indices can change while
/// the original paragraph still belongs to its container; replacement wrappers and slots are owners.
/// </summary>
internal sealed class OrderedStoryParagraphCommandOwner(
    TextDocument document,
    SectionHeadersFooters store,
    StoryHeaderFooterSlot slot,
    HeaderFooter region,
    HeaderFooterParagraphAddress source,
    StoryParagraph story)
{
    internal static OrderedStoryParagraphCommandOwner? Capture(TextDocument document, StoryParagraphAddress address)
    {
        var story = DocumentStories.Resolve(document, address);
        if (story is not { Kind: DocumentStoryKind.HeaderFooter }) return null;
        var sections = document.Sections;
        if (story.StoryNumber <= 0 || story.StoryNumber > sections.Count) return null;
        var store = sections[story.StoryNumber - 1].HeadersFooters;
        var region = Slot(store, story.Slot);
        if (region is not { HasOrderedBlocks: true }) return null;
        var index = region.Paragraphs.FindIndex(paragraph => ReferenceEquals(paragraph, story.Paragraph));
        if (index < 0) throw Stale();
        return new(document, store, story.Slot, region, region.ResolveParagraph(index), story);
    }

    internal StoryParagraph Resolve(TextDocument current)
    {
        // Validate before the command replaces a snapshot or changes any accepted run/format state.
        if (!ReferenceEquals(current, document)
            || !current.Sections.Any(section => ReferenceEquals(section.HeadersFooters, store))
            || !ReferenceEquals(Slot(store, slot), region)) throw Stale();
        HeaderFooter.ValidateOrderedDocumentOwnership(current);
        if (!region.TryGetFlatIndex(source, out _)) throw Stale();
        return story;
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
        new("StaleStoryCommandOwner", "The ordered header/footer command's original paragraph owner changed.");
}
