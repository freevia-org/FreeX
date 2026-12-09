namespace FreeW.Core.Model;

/// <summary>One canonical drawing owner. Visual page/caret coordinates and revision rows grant no authority.</summary>
public sealed class ShapeTextSourceTarget
{
    private readonly RevisionList.ParagraphPropertiesOwner _anchorOwner;
    private readonly int _runIndex;
    private readonly DrawingGroup? _rootGroup;
    private readonly (DrawingGroup Group, int Index, object Child)[] _groups;
    private readonly ContentControl? _anchorControl;
    private readonly HeaderFooter? _story;
    private readonly int? _bodyBlockIndex;
    private readonly int[] _path;

    private ShapeTextSourceTarget(TextDocument document, HeaderFooter? story, Paragraph anchor, int runIndex,
        RevisionList.ParagraphPropertiesOwner owner, IReadOnlyList<int>? childPath, int? bodyBlockIndex = null)
    {
        Document = document; _story = story; _bodyBlockIndex = bodyBlockIndex;
        AnchorParagraph = anchor; _runIndex = runIndex; _anchorOwner = owner;
        AnchorRun = anchor.Runs.ElementAtOrDefault(runIndex) ?? throw Stale(); _anchorControl = AnchorRun.Control;
        _path = childPath?.ToArray() ?? []; ChildPath = Array.AsReadOnly(_path);
        _rootGroup = AnchorRun.DrawingGroup;
        var groups = new List<(DrawingGroup, int, object)>();
        if (_path.Length == 0) Shape = AnchorRun.Shape ?? throw Stale();
        else
        {
            var group = _rootGroup ?? throw Stale();
            for (var index = 0; index < _path.Length; index++)
            {
                var child = group.Children.ElementAtOrDefault(_path[index]) ?? throw Stale();
                groups.Add((group, _path[index], child));
                if (index + 1 == _path.Length) { Shape = child as Shape ?? throw Stale(); break; }
                group = child as DrawingGroup ?? throw Stale();
            }
        }
        _groups = groups.ToArray(); _replay = new(document, includeParagraphPropertiesOwners: true); ValidateSource(document);
    }

    public TextDocument Document { get; }
    public Paragraph AnchorParagraph { get; }
    public Run AnchorRun { get; }
    internal int AnchorRunIndex => _runIndex;
    public Shape Shape { get; } = null!;
    public IReadOnlyList<int> ChildPath { get; }

    public static ShapeTextSourceTarget ForHeaderFooter(TextDocument document, int sectionIndex,
        bool useFinalSectionStore, StoryHeaderFooterSlot slot, int anchorParagraphIndex, Paragraph anchorParagraph,
        int anchorRunIndex, IReadOnlyList<int>? childPath = null)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(anchorParagraph);
        var sections = document.Sections;
        if (sectionIndex < 0 || sectionIndex >= sections.Count || useFinalSectionStore && sectionIndex != sections.Count - 1) throw Stale();
        var store = useFinalSectionStore ? document.FinalSectionHeadersFooters : sections[sectionIndex].HeadersFooters;
        var story = Slot(store, slot) ?? throw Stale(); story.EnsureValidStructure();
        if (!ReferenceEquals(story.Paragraphs.ElementAtOrDefault(anchorParagraphIndex), anchorParagraph)) throw Stale();
        var owner = RevisionList.CaptureUniqueParagraphSourceOwner(document, anchorParagraph) ?? throw Stale();
        // The selected authored attachment must be among this actual anchor's captured source edges.
        if (!owner.NavigationEdges().Any(edge => edge.Kind == RevisionList.PropertiesEdgeKind.StoryAttachments
                && ReferenceEquals(edge.Value, story))
            || !owner.NavigationAttachments().Any(route => route.SectionIndex == sectionIndex
                && ReferenceEquals(route.Store, store) && route.Slot == OwnerSlot(slot))) throw Stale();
        return new(document, story, anchorParagraph, anchorRunIndex, owner, childPath);
    }

    /// <summary>Captures a top-level BODY drawing anchor and its exact direct or grouped shape path.
    /// A null/empty path denotes the direct shape; no ambient renderer path is consulted.</summary>
    public static ShapeTextSourceTarget ForBody(TextDocument document, int blockIndex, Paragraph anchorParagraph,
        int anchorRunIndex, IReadOnlyList<int>? childPath = null)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(anchorParagraph);
        if (!ReferenceEquals(document.Blocks.ElementAtOrDefault(blockIndex), anchorParagraph)) throw Stale();
        var owner = RevisionList.CaptureUniqueParagraphSourceOwner(document, anchorParagraph) ?? throw Stale();
        if (!owner.NavigationEdges().Any(edge => edge.Kind == RevisionList.PropertiesEdgeKind.BodyBlock
                && ReferenceEquals(edge.Owner, document) && edge.Index == blockIndex
                && ReferenceEquals(edge.Value, anchorParagraph))) throw Stale();
        return new(document, null, anchorParagraph, anchorRunIndex, owner, childPath, blockIndex);
    }

    internal bool IsBody => _bodyBlockIndex is not null;

    public bool IsCurrent
    {
        get { try { ValidateSource(Document); return true; } catch (InvalidOperationException) { return false; } }
    }

    /// <summary>Source/range policy only; the canonical command context retains document-level editing policy.</summary>
    public bool CanEditParagraph(int paragraphIndex, Paragraph source, int startOffset, int endOffset)
    {
        try { ValidateSource(Document); ValidateParagraph(paragraphIndex, source); ValidateAvailability(source, startOffset, endOffset); return true; }
        catch (InvalidOperationException) { return false; }
    }

    internal void ValidateSource(TextDocument document)
    {
        if (!ReferenceEquals(Document, document) || CaptureAnchorOwner() is not { } current || !_anchorOwner.SameSource(current)
            || !ReferenceEquals(AnchorParagraph.Runs.ElementAtOrDefault(_runIndex), AnchorRun)
            || !ReferenceEquals(AnchorRun.Control, _anchorControl)
            || (_path.Length == 0 ? !ReferenceEquals(AnchorRun.Shape, Shape) : !ReferenceEquals(AnchorRun.DrawingGroup, _rootGroup))) throw Stale();
        foreach (var (group, index, child) in _groups)
            if (!ReferenceEquals(group.Children.ElementAtOrDefault(index), child)) throw Stale();
    }
    internal void ValidateParagraph(int index, Paragraph paragraph)
    {
        if (!ReferenceEquals(Shape.TextParagraphs.ElementAtOrDefault(index), paragraph)) throw Stale();
    }
    internal void ValidateAvailability(Paragraph? source = null, int start = 0, int end = 0)
    {
        if (_story?.IsReadOnly == true || Locked(_anchorControl?.LockMode)) throw LockedError();
        foreach (var edge in _anchorOwner.NavigationEdges())
        {
            if (edge.Owner is Block block) CheckBlock(block);
            if (edge.Value is TableRow row && Locked(row.RowContentControl?.Properties.LockMode)) throw LockedError();
            if (edge.Value is TableCell cell && Locked(cell.CellContentControl?.Properties.LockMode)) throw LockedError();
        }
        CheckBlock(AnchorParagraph);
        if (source is null)
        {
            foreach (var paragraph in Shape.TextParagraphs) ValidateAvailability(paragraph, 0, paragraph.PlainText.Length);
            return;
        }
        CheckBlock(source);
        if (start < 0 || end < start || end > source.PlainText.Length) throw Stale();
        var position = 0;
        foreach (var run in source.Runs)
        {
            var next = position + run.Text.Length;
            if ((start == end ? start >= position && start <= next : end > position && start < next)
                && Locked(run.Control?.LockMode)) throw LockedError();
            position = next;
        }
    }
    private RevisionList.ParagraphPropertiesOwner? CaptureAnchorOwner() =>
        RevisionList.CaptureUniqueParagraphSourceOwner(Document, AnchorParagraph, Shape);
    private readonly RevisionReplayOwnership _replay;
    internal void CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context) => _replay.Capture(capture, context);
    internal void ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        _replay.ValidateStage(context, view);
        if (_story is not null)
        {
            var sections = view.Read<Block>(Document, "blocks").OfType<Paragraph>()
                .Select(paragraph => view.Read<Section?>(paragraph, "section")[0]).OfType<Section>().ToArray();
            var finalStore = view.Read<SectionHeadersFooters>(Document, "revision-final-slots")[0];
            var routes = new List<RevisionList.HeaderAttachment>();
            for (var index = 0; index <= sections.Length; index++)
            {
                var section = index < sections.Length ? sections[index] : null;
                var store = section is null ? finalStore : view.Read<SectionHeadersFooters>(section, "revision-slots")[0];
                var slots = view.Read<HeaderFooter?>(store, "revision-stories");
                for (var slot = 0; slot < slots.Length; slot++)
                    if (ReferenceEquals(slots[slot], _story)) routes.Add(new(index, section, store, OwnerSlot((StoryHeaderFooterSlot)slot)));
            }
            if (!RevisionList.ParagraphPropertiesOwner.SameAttachments(_anchorOwner.NavigationAttachments(), routes.OrderBy(route => route.SectionIndex).ThenBy(route => route.Slot).ToArray())) throw Stale();
        }
        foreach (var edge in _anchorOwner.NavigationEdges())
        {
            object? actual = edge.Kind switch
            {
                RevisionList.PropertiesEdgeKind.BodyBlock => view.BlockAt(Document, edge.Index),
                RevisionList.PropertiesEdgeKind.StoryAttachments => _story,
                RevisionList.PropertiesEdgeKind.StoryMode => view.Read<bool>((HeaderFooter)edge.Owner, "revision-mode")[0],
                RevisionList.PropertiesEdgeKind.StoryRoot => view.Read<Block>(edge.Owner, "blocks").ElementAtOrDefault(edge.Index),
                RevisionList.PropertiesEdgeKind.StoryParagraph => view.Read<Paragraph>(edge.Owner, "paragraphs").ElementAtOrDefault(edge.Index),
                RevisionList.PropertiesEdgeKind.StoryTable => view.Read<Table>(edge.Owner, "table").FirstOrDefault(),
                RevisionList.PropertiesEdgeKind.Row => view.Read<TableRow>(edge.Owner, "rows").ElementAtOrDefault(edge.Index),
                RevisionList.PropertiesEdgeKind.Cell => view.Read<TableCell>(edge.Owner, "cells").ElementAtOrDefault(edge.Index),
                RevisionList.PropertiesEdgeKind.RowControl => view.Read<TableContentControl?>(edge.Owner, "control")[0],
                RevisionList.PropertiesEdgeKind.CellControl => view.Read<TableContentControl?>(edge.Owner, "control")[0],
                RevisionList.PropertiesEdgeKind.RowGrid => (view.Read<int>(edge.Owner, "grid")[0], view.Read<int>(edge.Owner, "grid")[1]),
                RevisionList.PropertiesEdgeKind.CellSpan => ((int)view.Read<object>(edge.Owner, "span")[0], (VerticalMergeState)view.Read<object>(edge.Owner, "span")[1]),
                RevisionList.PropertiesEdgeKind.CellParagraph => view.Read<Paragraph>(edge.Owner, "paragraphs").ElementAtOrDefault(edge.Index),
                RevisionList.PropertiesEdgeKind.NestedTable => view.Read<Table>(edge.Owner, "tables").ElementAtOrDefault(edge.Index),
                RevisionList.PropertiesEdgeKind.CellOffsets => view.Read<int>(edge.Owner, "offsets"),
                RevisionList.PropertiesEdgeKind.Wrapper => view.Wrapper((Block)edge.Owner),
                _ => throw Stale(),
            };
            if (!RevisionList.PropertiesEdge.SameValue(actual, edge.Value)) throw Stale();
        }
        if (!ReferenceEquals(view.Read<Run>(AnchorParagraph, "runs").ElementAtOrDefault(_runIndex), AnchorRun)) throw Stale();
        if (_path.Length == 0)
        {
            if (!ReferenceEquals(view.Read<Shape?>(AnchorRun, "revision-shape")[0], Shape)) throw Stale();
        }
        else if (!ReferenceEquals(view.Read<DrawingGroup?>(AnchorRun, "revision-drawing-group")[0], _rootGroup)) throw Stale();
        foreach (var (group, index, child) in _groups)
            if (!ReferenceEquals(view.Read<object>(group, "revision-group-children").ElementAtOrDefault(index), child)) throw Stale();
    }
    internal bool IsDirect => _path.Length == 0;
    internal void SyncMirror() { if (IsDirect) AnchorRun.Text = Shape.PlainText; }
    internal static bool Locked(ContentControlLockMode? mode) => mode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked;
    private static void CheckBlock(Block block)
    {
        var seen = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
        for (var control = block.BlockContentControl; control is not null; control = control.Parent)
            if (!seen.Add(control) || Locked(control.LockMode)) throw LockedError();
    }
    private static int OwnerSlot(StoryHeaderFooterSlot slot) => slot switch
    { StoryHeaderFooterSlot.Header => 0, StoryHeaderFooterSlot.Footer => 1, StoryHeaderFooterSlot.EvenHeader => 2,
        StoryHeaderFooterSlot.EvenFooter => 3, StoryHeaderFooterSlot.FirstHeader => 4, StoryHeaderFooterSlot.FirstFooter => 5, _ => -1 };
    private static HeaderFooter? Slot(SectionHeadersFooters store, StoryHeaderFooterSlot slot) => slot switch
    { StoryHeaderFooterSlot.Header => store.Header, StoryHeaderFooterSlot.Footer => store.Footer,
        StoryHeaderFooterSlot.FirstHeader => store.FirstHeader, StoryHeaderFooterSlot.FirstFooter => store.FirstFooter,
        StoryHeaderFooterSlot.EvenHeader => store.EvenHeader, StoryHeaderFooterSlot.EvenFooter => store.EvenFooter, _ => null };
    internal static InvalidOperationException Stale() => new("The original header/footer shape text owner changed.");
    private static InvalidOperationException LockedError() => new("The original header/footer shape text range is locked.");
}
