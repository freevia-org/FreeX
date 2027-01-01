namespace FreeW.Core.Model;

/// <summary>Append a cross-reference field and its optional auto-bookmark as one undoable edit.</summary>
public sealed class InsertCrossReferenceCommand(
    int hostBlockIndex,
    Run fieldRun,
    int? targetBlockIndex,
    string? bookmarkName,
    int? targetRunIndex = null,
    int? targetNoteId = null,
    bool? targetIsFootnote = null,
    int? targetTextStartOffset = null,
    int? targetTextEndOffset = null,
    int? hostTextOffset = null,
    Paragraph? hostBeforeReplacement = null) : IDocumentCommand
{
    private Run[]? _previousHostRuns;
    private Run[]? _previousTargetRuns;
    private string[]? _previousTargetBookmarks;
    private BookmarkBoundary[]? _previousTargetBookmarkBoundaries;
    private Paragraph? _hostOwner;
    private Paragraph? _targetOwner;
    private BookmarkBoundary[]? _previousHostBookmarkBoundaries;
    private PermissionBoundary[]? _previousHostPermissionBoundaries;

    public int InsertedEndOffset { get; private set; }

    /// <summary>Checks cross-reference owners in an undo/redo entry before changing them.</summary>
    public static bool AllowsHistory(IDocumentCommand command, IDocumentCommandContext context, bool allowReference = true)
    {
        if (command is CompositeDocumentCommand composite)
            return composite.Commands.All(child => AllowsHistory(child, context, allowReference));
        if (command is not InsertCrossReferenceCommand reference)
            return true;
        if (!allowReference && !reference.IsTrackedInsertion)
            return false;

        var host = ParagraphAt(context, reference.HostBlockIndex);
        // Redo preflights the composite before its structural deletion replaces the host.
        var beforeReplacement = host is not null && !ReferenceEquals(host, reference._hostOwner)
            && ReferenceEquals(host, reference.HostBeforeReplacement);
        if (host is null || (!ReferenceEquals(host, reference._hostOwner) && !beforeReplacement) || IsLocked(host))
            return false;
        if (reference._targetOwner is null)
            return true;
        if (beforeReplacement)
        {
            var originalTarget = ReferenceEquals(reference._targetOwner, reference._hostOwner)
                ? host
                : TextDocumentStoryTraversal.EnumerateBlockParagraphs(
                        context.Document.Blocks,
                        TextDocumentStoryTraversalOptions.IncludeNestedTables
                        | TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs)
                    .FirstOrDefault(p => ReferenceEquals(p, reference._targetOwner));
            return originalTarget is not null && !IsParagraphLocked(context.Document, originalTarget);
        }
        var target = reference.TargetParagraph(context);
        return ReferenceEquals(target, reference._targetOwner) && target is not null
            && !IsParagraphLocked(context.Document, target);
    }

    private int HostBlockIndex => hostBlockIndex;
    private bool IsTrackedInsertion => fieldRun.Revision == RevisionKind.Inserted;
    private Paragraph? HostBeforeReplacement => hostBeforeReplacement;

    private static bool IsLocked(Paragraph paragraph)
    {
        for (var control = paragraph.BlockContentControl; control is not null; control = control.Parent)
            if (control.LockMode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked)
                return true;
        return paragraph.Runs.Any(run => run.Control?.LockMode is
            ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked);
    }

    /// <summary>Checks paragraph controls and enclosing table controls before bookmarking a target.</summary>
    public static bool IsParagraphLocked(TextDocument document, Paragraph paragraph)
    {
        if (IsLocked(paragraph)) return true;
        var path = new HashSet<Table>(ReferenceEqualityComparer.Instance);
        return document.Blocks.OfType<Table>().Any(table => ContainsLockedParagraph(table, paragraph, false, path));
    }

    private static bool ContainsLockedParagraph(Table table, Paragraph paragraph, bool inheritedLock, HashSet<Table> path)
    {
        if (!path.Add(table)) return false;
        try
        {
            var locked = inheritedLock;
            for (var control = table.BlockContentControl; control is not null; control = control.Parent)
                locked |= control.LockMode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked;
            foreach (var cell in table.Rows.SelectMany(row => row.Cells))
            {
                if (locked && cell.Paragraphs.Any(p => ReferenceEquals(p, paragraph))) return true;
                if (cell.NestedTables.Any(nested => ContainsLockedParagraph(nested, paragraph, locked, path))) return true;
            }
            return false;
        }
        finally { path.Remove(table); }
    }

    public string Label => "Insert Cross-reference";

    public void Apply(IDocumentCommandContext context)
    {
        if (ParagraphAt(context, hostBlockIndex) is not { } host)
            return;

        _hostOwner = host;
        _targetOwner = null;
        _previousHostRuns = [.. host.Runs];
        _previousHostBookmarkBoundaries = [.. host.BookmarkBoundaries];
        _previousHostPermissionBoundaries = [.. host.PermissionBoundaries];
        if (!string.IsNullOrWhiteSpace(bookmarkName)
            && TargetParagraph(context) is { } target)
        {
            _targetOwner = target;
            _previousTargetBookmarks = [.. target.BookmarkNames];
            _previousTargetBookmarkBoundaries = [.. target.BookmarkBoundaries];
            _previousTargetRuns = [.. target.Runs];
            if (!target.BookmarkNames.Contains(bookmarkName, StringComparer.Ordinal))
                target.BookmarkNames.Add(bookmarkName);
            if (targetTextStartOffset is { } textStart
                && targetTextEndOffset is { } textEnd
                && textStart >= 0
                && textEnd >= textStart
                && textEnd <= target.PlainText.Length)
            {
                var previousBoundaryPositions = BookmarkBoundaryMapper.Capture(target);
                BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(target, textEnd);
                BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(target, textStart);
                BookmarkBoundaryMapper.Restore(target, previousBoundaryPositions);
                AddBookmarkBoundaries(
                    target,
                    bookmarkName,
                    BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(target, textStart),
                    BookmarkBoundaryMapper.EnsureRunBoundaryAtTextOffset(target, textEnd));
            }
            else if (targetRunIndex is { } runIndex && runIndex >= 0 && runIndex < target.Runs.Count)
            {
                AddBookmarkBoundaries(target, bookmarkName, runIndex, runIndex + 1);
            }
        }

        if (hostTextOffset is { } requested)
        {
            var boundaries = BookmarkBoundaryMapper.Capture(host);
            var offset = Math.Clamp(requested, 0, host.PlainText.Length);
            var start = 0;
            foreach (var run in host.Runs)
            {
                var end = start + run.Text.Length;
                if (offset > start && offset < end && RevisionEditPlanner.RunCarriesNonTextContent(run))
                {
                    offset = end;
                    break;
                }
                start = end;
            }
            var actual = RevisionEditPlanner.InsertRunAtOffset(host, offset, fieldRun);
            BookmarkBoundaryMapper.Restore(host, boundaries, position =>
                position > actual ? position + fieldRun.Text.Length : position);
            InsertedEndOffset = actual + fieldRun.Text.Length;
        }
        else
        {
            host.Runs.Add(fieldRun);
            InsertedEndOffset = host.PlainText.Length;
        }
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previousHostRuns is null || ParagraphAt(context, hostBlockIndex) is not { } host)
            return;

        host.Runs.Clear();
        host.Runs.AddRange(_previousHostRuns);
        host.BookmarkBoundaries.Clear();
        host.BookmarkBoundaries.AddRange(_previousHostBookmarkBoundaries ?? []);
        host.PermissionBoundaries.Clear();
        host.PermissionBoundaries.AddRange(_previousHostPermissionBoundaries ?? []);

        if (_previousTargetBookmarks is not null
            && TargetParagraph(context) is { } target)
        {
            target.BookmarkNames.Clear();
            target.BookmarkNames.AddRange(_previousTargetBookmarks);
            target.Runs.Clear();
            target.Runs.AddRange(_previousTargetRuns ?? []);
            target.BookmarkBoundaries.Clear();
            target.BookmarkBoundaries.AddRange(_previousTargetBookmarkBoundaries ?? []);
        }

        _previousHostRuns = null;
        _previousTargetRuns = null;
        _previousTargetBookmarks = null;
        _previousTargetBookmarkBoundaries = null;
    }

    private static void AddBookmarkBoundaries(
        Paragraph target,
        string bookmarkName,
        int startRunIndex,
        int endRunIndex)
    {
        var pairKey = "auto:" + bookmarkName;
        target.BookmarkBoundaries.Add(new BookmarkBoundary(
            pairKey,
            BookmarkBoundaryKind.Start,
            startRunIndex,
            bookmarkName));
        target.BookmarkBoundaries.Add(new BookmarkBoundary(
            pairKey,
            BookmarkBoundaryKind.End,
            endRunIndex));
    }

    private static Paragraph? ParagraphAt(IDocumentCommandContext context, int blockIndex) =>
        blockIndex >= 0 && blockIndex < context.Document.Blocks.Count
            ? context.Document.Blocks[blockIndex] as Paragraph
            : null;

    private Paragraph? TargetParagraph(IDocumentCommandContext context)
    {
        if (targetNoteId is { } noteId && targetIsFootnote is { } footnote)
        {
            return TextDocumentStoryTraversal.EnumerateBlockParagraphs(
                    context.Document.Blocks,
                    TextDocumentStoryTraversalOptions.IncludeNestedTables
                    | TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs)
                .FirstOrDefault(paragraph =>
                paragraph.Runs.Any(run => (footnote ? run.FootnoteId : run.EndnoteId) == noteId));
        }

        return targetBlockIndex is { } targetIndex
            ? ParagraphAt(context, targetIndex)
            : null;
    }

}
