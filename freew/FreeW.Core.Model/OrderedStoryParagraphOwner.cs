namespace FreeW.Core.Model;

/// <summary>
/// An immutable source owner for an ordered header/footer paragraph or a text box anchored there.
/// Sibling indices can change; replacement slots, wrappers, groups and frame hosts are distinct owners.
/// </summary>
public sealed class OrderedStoryParagraphOwner
{
    private readonly TextDocument _document;
    private readonly SectionHeadersFooters _store;
    private readonly StoryHeaderFooterSlot _slot;
    private readonly HeaderFooter _region;
    private readonly HeaderFooterParagraphAddress _source;
    private readonly Paragraph _target;
    private readonly TextBoxStorySource? _box;
    private readonly object? _hostRunIdentity;
    private readonly ContentControl? _hostControl;
    private readonly BlockContentControl? _targetControl;
    private readonly BlockCustomXml? _targetCustomXml;

    private OrderedStoryParagraphOwner(TextDocument document, SectionHeadersFooters store,
        StoryHeaderFooterSlot slot, HeaderFooter region, HeaderFooterParagraphAddress source, StoryParagraph target)
    {
        _document = document; _store = store; _slot = slot; _region = region; _source = source;
        _target = target.Paragraph; _box = DocumentStories.GetTextBoxSource(target);
        _hostRunIdentity = _box is null ? null : DrawingRunSourceIdentity.Get(_box.HostRun);
        _hostControl = _box?.HostRun.Control;
        _targetControl = _target.BlockContentControl; _targetCustomXml = _target.BlockCustomXml;
    }

    /// <summary>Captures canonical header/footer provenance; unrelated stories keep their existing route.</summary>
    public static OrderedStoryParagraphOwner? Capture(TextDocument document, StoryParagraphAddress address)
    {
        ArgumentNullException.ThrowIfNull(document);
        var target = DocumentStories.Resolve(document, address);
        if (target is null) return null;
        var story = target;
        if (target.Kind == DocumentStoryKind.TextBox)
        {
            // A shared body drawing must not disguise a canonical header's payload as body-owned.
            HeaderFooter.ValidateOrderedDocumentOwnership(document);
            if (DocumentStories.GetOrderedHeaderFooterTextBoxHost(target) is not { } host) return null;
            story = host.Story;
        }
        if (story.Kind != DocumentStoryKind.HeaderFooter) return null;
        var sections = document.Sections;
        if (story.StoryNumber <= 0 || story.StoryNumber > sections.Count) return null;
        var store = sections[story.StoryNumber - 1].HeadersFooters;
        var region = Slot(store, story.Slot);
        if (region is not { HasOrderedBlocks: true }) return null;
        var index = region.Paragraphs.FindIndex(paragraph => ReferenceEquals(paragraph, story.Paragraph));
        if (index < 0) throw Stale();
        return new(document, store, story.Slot, region, region.ResolveParagraph(index), target);
    }

    /// <summary>Resolves the original source and current walk address, refusing a different owner.</summary>
    public StoryParagraph Resolve(TextDocument current)
    {
        ArgumentNullException.ThrowIfNull(current);
        if (!ReferenceEquals(current, _document)
            || !current.Sections.Any(section => ReferenceEquals(section.HeadersFooters, _store))
            || !ReferenceEquals(Slot(_store, _slot), _region)) throw Stale();
        HeaderFooter.ValidateOrderedDocumentOwnership(current);
        if (!_region.TryGetFlatIndex(_source, out _)) throw Stale();
        var kind = _box is null ? DocumentStoryKind.HeaderFooter : DocumentStoryKind.TextBox;
        var story = DocumentStories.Enumerate(current).FirstOrDefault(candidate =>
            candidate.Kind == kind && ReferenceEquals(candidate.Paragraph, _target)) ?? throw Stale();
        if (_box is not null)
        {
            var box = DocumentStories.GetTextBoxSource(story);
            if (box is null || !ReferenceEquals(box.HostParagraph, _box.HostParagraph)
                || !ReferenceEquals(DrawingRunSourceIdentity.Get(box.HostRun), _hostRunIdentity)
                || !ReferenceEquals(box.Shape, _box.Shape)
                || !box.GroupPath.SequenceEqual(_box.GroupPath)
                || !ReferenceEquals(box.HostRun.Control, _hostControl)
                || !ReferenceEquals(_target.BlockContentControl, _targetControl)
                || !ReferenceEquals(_target.BlockCustomXml, _targetCustomXml)) throw Stale();
        }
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
        new("StaleStoryCommandOwner", "The ordered header/footer source's original paragraph owner changed.");
}
