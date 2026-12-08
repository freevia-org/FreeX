namespace FreeW.Core.Model;

public static partial class RevisionList
{
    // New grouped rows carry their original physical source independently of navigation data.
    // Listing/navigation do not borrow edit permission; mutation re-admits the exact owner.
    internal sealed class GroupedRevisionWitness
    {
        internal ParagraphPropertiesOwner Owner { get; }
        private readonly Run? _run;
        private readonly int _runIndex;
        private readonly RevisionEntryKind _kind;
        private readonly string? _author, _date;
        private readonly FormatRevision? _format;
        internal Shape Shape { get; }
        internal int ParagraphIndex { get; }
        internal GroupedRevisionWitness(ParagraphPropertiesOwner owner, RevisionEntry entry, int runIndex)
        {
            Owner = owner; _format = entry.Run?.FormatRevision; _run = entry.Run; _runIndex = runIndex; _kind = entry.Kind; _author = entry.Author; _date = entry.DateXml;
            var edge = owner.NavigationEdges().Last(item => item.Kind == PropertiesEdgeKind.ShapeParagraph);
            Shape = (Shape)edge.Owner; ParagraphIndex = edge.Index;
        }
        internal bool Matches(RevisionEntry entry) => ReferenceEquals(entry.Paragraph, Owner.Paragraph)
            && ReferenceEquals(entry.Run, _run) && entry.Kind == _kind && entry.Author == _author && entry.DateXml == _date
            && entry.Target == (_run is null ? RevisionEntryTarget.ParagraphMark : RevisionEntryTarget.Run);
        internal bool IsCurrent(TextDocument document, RevisionEntry entry) => Matches(entry) && Owner.IsNavigationPathCurrent(document)
            && (_run is null
                ? Owner.Paragraph.MarkRevision == (_kind == RevisionEntryKind.Insertion ? RevisionKind.Inserted : RevisionKind.Deleted)
                    && Owner.Paragraph.MarkRevisionAuthor == _author && Owner.Paragraph.MarkRevisionDateXml == _date
                : ReferenceEquals(Owner.Paragraph.Runs.ElementAtOrDefault(_runIndex), _run)
                    && (_kind == RevisionEntryKind.Formatting ? _run.FormatRevision is { } format && ReferenceEquals(format, _format) && format.Author == _author && format.DateXml == _date
                        : _run.Revision == (_kind == RevisionEntryKind.Insertion ? RevisionKind.Inserted : RevisionKind.Deleted)
                            && _run.RevisionAuthor == _author && _run.RevisionDateXml == _date));
        internal bool CanMutate(TextDocument document) => Owner.IsOwnerCurrent(document) && GroupedOwnerUnlocked(Owner)
            && (_run is null || _run.MoveRevisionId is null && !ShapeTextSourceTarget.Locked(_run.Control?.LockMode))
            && GroupedRevisionShapes(document).Any(shape => ReferenceEquals(shape, Shape));
        internal bool SameSource(GroupedRevisionWitness other) => Owner.SameSource(other.Owner) && ReferenceEquals(_run, other._run);
    }

    private static void AppendGroupedRows(TextDocument document, List<RevisionEntry> entries,
        ParagraphPropertiesOwner owner, int ordinal, NavigationOccurrence? anchor)
    {
        var paragraph = owner.Paragraph;
        void Add(RevisionEntryKind kind, string? author, string? date, string text, Run? run, int index)
        {
            var entry = new RevisionEntry(ordinal, kind, author, date, text, paragraph, run);
            entry = entry with { GroupedWitness = new(owner, entry, index) };
            entries.Add(StampNavigation(document, entry, new NavigationOccurrence(owner, anchor?.Attachment,
                anchor?.DisplayParagraphIndex ?? -1), index));
        }
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            if (run.Revision != RevisionKind.None) Add(run.Revision == RevisionKind.Inserted ? RevisionEntryKind.Insertion : RevisionEntryKind.Deletion,
                run.RevisionAuthor, run.RevisionDateXml, run.Text, run, index);
            if (run.FormatRevision is { } format) Add(RevisionEntryKind.Formatting, format.Author, format.DateXml, run.Text, run, index);
        }
        if (paragraph.MarkRevision != RevisionKind.None) Add(paragraph.MarkRevision == RevisionKind.Inserted ? RevisionEntryKind.Insertion : RevisionEntryKind.Deletion,
            paragraph.MarkRevisionAuthor, paragraph.MarkRevisionDateXml, FormattingMarks.Pilcrow.ToString(), null, -1);
    }

    // Capability and physical ambiguity are separate from locks/read-only editing policy.
    // Stored Word-unsupported note/nested textboxes remain data, without newly granted rows.
    private static bool SupportedGroupedSource(ParagraphPropertiesOwner owner)
    {
        var edges = owner.NavigationEdges();
        return owner.Grouped && !edges.Any(edge => edge.Kind == PropertiesEdgeKind.Note)
            && edges.Count(edge => edge.Kind == PropertiesEdgeKind.ShapeParagraph) == 1;
    }
    private static IEnumerable<ParagraphPropertiesOwner> GroupedListingOwners(PropertiesOwnerLedger ledger) =>
        ledger.NavigationOccurrences.Where(owner => SupportedGroupedSource(owner) && ledger.Count(owner.Paragraph) == 1
            && ledger.ShapeCount((Shape)owner.NavigationEdges().Last(edge => edge.Kind == PropertiesEdgeKind.ShapeParagraph).Owner) == 1);
    internal static bool HasGroupedRunOrMarkRevision(TextDocument document) => GroupedListingOwners(PropertiesOwnerLedger.Capture(document))
        .Any(owner => OwnRunOrMarkRevision(owner.Paragraph));
    internal static bool IsGroupedRevisionHistoryTargetCurrent(TextDocument document, RevisionEntry entry) =>
        ValidTarget(entry) && entry.GroupedWitness is { } witness && witness.IsCurrent(document, entry) && witness.CanMutate(document);

    internal static IReadOnlyList<Shape> GroupedRevisionShapes(TextDocument document, RevisionKind? droppingAncestor = null)
    {
        var ledger = PropertiesOwnerLedger.Capture(document);
        if (!ledger.IsValid) return [];
        var shapes = ledger.Owners.Where(SupportedGroupedSource)
            .Select(owner => (Shape)owner.NavigationEdges().Last(edge => edge.Kind == PropertiesEdgeKind.ShapeParagraph).Owner)
            .Distinct<Shape>(ReferenceEqualityComparer.Instance);
        return shapes.Where(shape => ledger.ShapeCount(shape) == 1 && shape.TextParagraphs.Any(OwnRunOrMarkRevision)
            && shape.TextParagraphs.All(paragraph => ledger.TryGetOwner(paragraph, out var owner) && owner.Grouped && GroupedOwnerUnlocked(owner)
                && !paragraph.Runs.Any(run => ShapeTextSourceTarget.Locked(run.Control?.LockMode))
                && (droppingAncestor is null || !owner.NavigationEdges().Any(edge => edge.Value is Run run && run.Revision == droppingAncestor
                    || edge.Value is TableRow row && row.RowRevision == droppingAncestor)))).ToArray();
    }
    private static bool OwnRunOrMarkRevision(Paragraph paragraph) => paragraph.MarkRevision != RevisionKind.None
        || paragraph.Runs.Any(run => run.Revision != RevisionKind.None || run.FormatRevision is not null);
    private static bool GroupedOwnerUnlocked(ParagraphPropertiesOwner owner)
    {
        foreach (var edge in owner.NavigationEdges())
        {
            if (edge.Value is Run run && ShapeTextSourceTarget.Locked(run.Control?.LockMode)
                || edge.Value is TableRow row && ShapeTextSourceTarget.Locked(row.RowContentControl?.Properties.LockMode)
                || edge.Value is TableCell cell && ShapeTextSourceTarget.Locked(cell.CellContentControl?.Properties.LockMode)) return false;
            if (edge.Owner is Block block)
            {
                var seen = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
                for (var control = block.BlockContentControl; control is not null; control = control.Parent)
                    if (!seen.Add(control) || ShapeTextSourceTarget.Locked(control.LockMode)) return false;
            }
        }
        return true;
    }

    // Capture before resolving a mark can remove its paragraph; never find a replacement owner afterward.
    private static (Run Run, Shape Shape, string Text)? CaptureDirectMirror(TextDocument document, Paragraph paragraph)
    {
        var owner = CaptureUniqueParagraphSourceOwner(document, paragraph);
        if (owner is null) return null;
        var edges = owner.NavigationEdges(); var leaf = edges.LastOrDefault(edge => edge.Kind == PropertiesEdgeKind.ShapeParagraph);
        return leaf?.Owner is Shape shape && edges.LastOrDefault(edge => edge.Kind == PropertiesEdgeKind.Shape && ReferenceEquals(edge.Value, shape))?.Owner is Run run
            ? (run, shape, shape.PlainText) : null;
    }
}
