namespace FreeW.Core.Model;

/// <summary>Insert a bookmark at exact text offsets, including ranges spanning paragraphs.</summary>
public sealed class InsertBookmarkRangeCommand(
    Paragraph start, int startOffset, Paragraph end, int endOffset, string name) : IDocumentCommand
{
    private readonly string _pairKey = "user:" + Guid.NewGuid().ToString("N");
    private DocumentParagraphAddress? _startAddress;
    private DocumentParagraphAddress? _endAddress;
    private List<(DocumentParagraphAddress Address, Run[] Runs, string[] Names, BookmarkBoundary[] Boundaries)>? _previous;

    public string Label => "Add Bookmark";

    public bool HasEffect(IDocumentCommandContext context)
    {
        var first = _startAddress is { } a ? DocumentBodyParagraphs.Resolve(context.Document, a) : start;
        var last = _endAddress is { } b ? DocumentBodyParagraphs.Resolve(context.Document, b) : end;
        return first is not null && last is not null && !string.IsNullOrWhiteSpace(name)
            && Bookmarks.IsOrderedRange(context.Document, first, last)
            && startOffset >= 0 && startOffset <= first.PlainText.Length
            && endOffset >= 0 && endOffset <= last.PlainText.Length
            && (!ReferenceEquals(first, last) || endOffset >= startOffset)
            && !Bookmarks.List(context.Document).Any(location => location.Name == name);
    }

    public void Apply(IDocumentCommandContext context)
    {
        if (!HasEffect(context))
            return;
        _startAddress ??= DocumentBodyParagraphs.AddressOf(context.Document, start);
        _endAddress ??= DocumentBodyParagraphs.AddressOf(context.Document, end);
        if (_startAddress is not { } startAddress || _endAddress is not { } endAddress
            || DocumentBodyParagraphs.Resolve(context.Document, startAddress) is not { } first
            || DocumentBodyParagraphs.Resolve(context.Document, endAddress) is not { } last)
            return;

        _previous = new[] { startAddress, endAddress }.Distinct().Select(address =>
        {
            var paragraph = DocumentBodyParagraphs.Resolve(context.Document, address)!;
            return (address, paragraph.Runs.ToArray(), paragraph.BookmarkNames.ToArray(), paragraph.BookmarkBoundaries.ToArray());
        }).ToList();
        var startBoundaries = BookmarkBoundaryMapper.Capture(first);
        var endBoundaries = ReferenceEquals(first, last) ? startBoundaries : BookmarkBoundaryMapper.Capture(last);
        if (ReferenceEquals(first, last))
        {
            BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(first, endOffset);
            BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(first, startOffset);
            BookmarkBoundaryMapper.Restore(first, startBoundaries);
        }
        else
        {
            BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(first, startOffset);
            BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(last, endOffset);
            BookmarkBoundaryMapper.Restore(first, startBoundaries);
            BookmarkBoundaryMapper.Restore(last, endBoundaries);
        }

        first.BookmarkNames.Add(name);
        first.BookmarkBoundaries.Add(new BookmarkBoundary(_pairKey, BookmarkBoundaryKind.Start,
            BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(first, startOffset), name));
        last.BookmarkBoundaries.Add(new BookmarkBoundary(_pairKey, BookmarkBoundaryKind.End,
            BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(last, endOffset)));
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous is null)
            return;
        foreach (var (address, runs, names, boundaries) in _previous)
        {
            if (DocumentBodyParagraphs.Resolve(context.Document, address) is not { } paragraph)
                continue;
            paragraph.Runs.Clear();
            paragraph.Runs.AddRange(runs);
            paragraph.BookmarkNames.Clear();
            paragraph.BookmarkNames.AddRange(names);
            paragraph.BookmarkBoundaries.Clear();
            paragraph.BookmarkBoundaries.AddRange(boundaries);
        }
        _previous = null;
    }
}

/// <summary>Set the primary bookmark name on a body paragraph while preserving undo state.</summary>
public sealed class SetParagraphBookmarkNameCommand(int blockIndex, string? name) : IDocumentCommand
{
    private readonly Paragraph? _target;
    private DocumentParagraphAddress? _targetAddress;
    private string[]? _previous;
    private BookmarkBoundary[]? _previousBoundaries;

    public SetParagraphBookmarkNameCommand(Paragraph target, string? name) : this(-1, name)
    {
        _target = target;
    }

    public string Label => string.IsNullOrWhiteSpace(name) ? "Remove Bookmark" : "Add Bookmark";

    public void Apply(IDocumentCommandContext context)
    {
        if (ParagraphAt(context) is not { } paragraph)
            return;

        _previous = [.. paragraph.BookmarkNames];
        _previousBoundaries = [.. paragraph.BookmarkBoundaries];
        paragraph.BookmarkName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous is null || ParagraphAt(context) is not { } paragraph)
            return;

        paragraph.BookmarkNames.Clear();
        paragraph.BookmarkNames.AddRange(_previous);
        paragraph.BookmarkBoundaries.Clear();
        paragraph.BookmarkBoundaries.AddRange(_previousBoundaries ?? []);
        _previous = null;
        _previousBoundaries = null;
    }

    private Paragraph? ParagraphAt(IDocumentCommandContext context)
    {
        if (_target is not null)
        {
            _targetAddress ??= DocumentBodyParagraphs.AddressOf(context.Document, _target);
            return _targetAddress is { } address ? DocumentBodyParagraphs.Resolve(context.Document, address) : null;
        }
        return blockIndex >= 0 && blockIndex < context.Document.Blocks.Count
            ? context.Document.Blocks[blockIndex] as Paragraph : null;
    }
}

/// <summary>Remove every occurrence of one bookmark name while preserving undo state.</summary>
public sealed class RemoveBookmarkCommand(string name) : IDocumentCommand
{
    private List<(DocumentParagraphAddress Address, string[] Names, BookmarkBoundary[] Boundaries)>? _previous;

    public string Label => "Delete Bookmark";

    public void Apply(IDocumentCommandContext context)
    {
        var targets = DocumentBodyParagraphs.Enumerate(context.Document)
            .Select(location => location.Paragraph)
            .Where(paragraph => paragraph.BookmarkNames.Contains(name, StringComparer.Ordinal));
        _previous = BookmarkRemovalSnapshot.Capture(context.Document, targets, name);
        Bookmarks.RemoveBookmark(context.Document, name);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous is null)
            return;

        BookmarkRemovalSnapshot.Restore(context.Document, _previous);
        _previous = null;
    }
}

/// <summary>
/// Remove exactly one bookmark instance — the paragraph at <paramref name="location"/> — while preserving
/// undo state. Unlike <see cref="RemoveBookmarkCommand"/> (which clears every paragraph sharing the name),
/// this targets a single location, so deleting one duplicate-named bookmark in the Bookmark Manager never
/// silently removes a different one that happens to share its name.
/// </summary>
public sealed class RemoveBookmarkAtCommand(BookmarkLocation location) : IDocumentCommand
{
    private List<(DocumentParagraphAddress Address, string[] Names, BookmarkBoundary[] Boundaries)>? _previous;

    public string Label => "Delete Bookmark";

    public void Apply(IDocumentCommandContext context)
    {
        if (Bookmarks.ResolveLocation(context.Document, location) is not { } paragraph)
            return;

        _previous = BookmarkRemovalSnapshot.Capture(context.Document, [paragraph], location.Name);
        Bookmarks.RemoveBookmarkAt(context.Document, location);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous is null)
            return;

        BookmarkRemovalSnapshot.Restore(context.Document, _previous);
        _previous = null;
    }
}

internal static class BookmarkRemovalSnapshot
{
    public static List<(DocumentParagraphAddress Address, string[] Names, BookmarkBoundary[] Boundaries)> Capture(
        TextDocument document, IEnumerable<Paragraph> targets, string name)
    {
        var affected = Bookmarks.AffectedByRemoval(document, targets, name).ToHashSet();
        return DocumentBodyParagraphs.Enumerate(document).Where(location => affected.Contains(location.Paragraph))
            .Select(location => (new DocumentParagraphAddress(location.BlockIndex, location.TableParagraph),
                location.Paragraph.BookmarkNames.ToArray(), location.Paragraph.BookmarkBoundaries.ToArray())).ToList();
    }

    public static void Restore(TextDocument document,
        IEnumerable<(DocumentParagraphAddress Address, string[] Names, BookmarkBoundary[] Boundaries)> snapshot)
    {
        foreach (var (address, names, boundaries) in snapshot)
        {
            if (DocumentBodyParagraphs.Resolve(document, address) is not { } paragraph)
                continue;
            paragraph.BookmarkNames.Clear();
            paragraph.BookmarkNames.AddRange(names);
            paragraph.BookmarkBoundaries.Clear();
            paragraph.BookmarkBoundaries.AddRange(boundaries);
        }
    }
}
