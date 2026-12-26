namespace FreeW.Core.Model;

/// <summary>Insert a bookmark at exact text offsets, including ranges spanning paragraphs.</summary>
public sealed class InsertBookmarkRangeCommand(
    Paragraph start, int startOffset, Paragraph end, int endOffset, string name) : IDocumentCommand
{
    private readonly string _pairKey = "user:" + Guid.NewGuid().ToString("N");
    private List<(Paragraph Paragraph, Run[] Runs, string[] Names, BookmarkBoundary[] Boundaries)>? _previous;

    public string Label => "Add Bookmark";

    public bool HasEffect(IDocumentCommandContext context) =>
        !string.IsNullOrWhiteSpace(name) && Bookmarks.IsOrderedRange(context.Document, start, end)
        && startOffset >= 0 && startOffset <= start.PlainText.Length
        && endOffset >= 0 && endOffset <= end.PlainText.Length
        && (!ReferenceEquals(start, end) || endOffset >= startOffset)
        && !Bookmarks.List(context.Document).Any(location => location.Name == name);

    public void Apply(IDocumentCommandContext context)
    {
        if (!HasEffect(context))
            return;
        var paragraphs = DocumentBodyParagraphs.Enumerate(context.Document).Select(item => item.Paragraph).ToList();
        var first = paragraphs.FindIndex(item => ReferenceEquals(item, start));
        var last = paragraphs.FindIndex(item => ReferenceEquals(item, end));
        if (first < 0 || last < first || string.IsNullOrWhiteSpace(name)
            || startOffset < 0 || startOffset > start.PlainText.Length
            || endOffset < 0 || endOffset > end.PlainText.Length
            || (first == last && endOffset < startOffset))
            return;

        _previous = new[] { start, end }.Distinct().Select(paragraph =>
            (paragraph, paragraph.Runs.ToArray(), paragraph.BookmarkNames.ToArray(), paragraph.BookmarkBoundaries.ToArray())).ToList();
        var startBoundaries = BookmarkBoundaryMapper.Capture(start);
        var endBoundaries = ReferenceEquals(start, end) ? startBoundaries : BookmarkBoundaryMapper.Capture(end);
        if (ReferenceEquals(start, end))
        {
            BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(start, endOffset);
            BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(start, startOffset);
            BookmarkBoundaryMapper.Restore(start, startBoundaries);
        }
        else
        {
            BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(start, startOffset);
            BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(end, endOffset);
            BookmarkBoundaryMapper.Restore(start, startBoundaries);
            BookmarkBoundaryMapper.Restore(end, endBoundaries);
        }

        start.BookmarkNames.Add(name);
        start.BookmarkBoundaries.Add(new BookmarkBoundary(_pairKey, BookmarkBoundaryKind.Start,
            BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(start, startOffset), name));
        end.BookmarkBoundaries.Add(new BookmarkBoundary(_pairKey, BookmarkBoundaryKind.End,
            BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(end, endOffset)));
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous is null)
            return;
        foreach (var (paragraph, runs, names, boundaries) in _previous)
        {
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
    private string[]? _previous;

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
        paragraph.BookmarkName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous is null || ParagraphAt(context) is not { } paragraph)
            return;

        paragraph.BookmarkNames.Clear();
        paragraph.BookmarkNames.AddRange(_previous);
        _previous = null;
    }

    private Paragraph? ParagraphAt(IDocumentCommandContext context) => _target is not null
        ? DocumentBodyParagraphs.Enumerate(context.Document).Any(location => ReferenceEquals(location.Paragraph, _target))
            ? _target : null
        : blockIndex >= 0 && blockIndex < context.Document.Blocks.Count
            ? context.Document.Blocks[blockIndex] as Paragraph
            : null;
}

/// <summary>Remove every occurrence of one bookmark name while preserving undo state.</summary>
public sealed class RemoveBookmarkCommand(string name) : IDocumentCommand
{
    private List<(Paragraph Paragraph, string[] Names, BookmarkBoundary[] Boundaries)>? _previous;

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

        BookmarkRemovalSnapshot.Restore(_previous);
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
    private List<(Paragraph Paragraph, string[] Names, BookmarkBoundary[] Boundaries)>? _previous;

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

        BookmarkRemovalSnapshot.Restore(_previous);
        _previous = null;
    }
}

internal static class BookmarkRemovalSnapshot
{
    public static List<(Paragraph Paragraph, string[] Names, BookmarkBoundary[] Boundaries)> Capture(
        TextDocument document, IEnumerable<Paragraph> targets, string name) =>
        Bookmarks.AffectedByRemoval(document, targets, name)
            .Select(paragraph => (paragraph, paragraph.BookmarkNames.ToArray(), paragraph.BookmarkBoundaries.ToArray())).ToList();

    public static void Restore(IEnumerable<(Paragraph Paragraph, string[] Names, BookmarkBoundary[] Boundaries)> snapshot)
    {
        foreach (var (paragraph, names, boundaries) in snapshot)
        {
            paragraph.BookmarkNames.Clear();
            paragraph.BookmarkNames.AddRange(names);
            paragraph.BookmarkBoundaries.Clear();
            paragraph.BookmarkBoundaries.AddRange(boundaries);
        }
    }
}
