namespace FreeW.Core.Model;

public static partial class RevisionList
{
    // Private source data only. No flattened ordinal, view, delegate or editing permission grants
    // ownership. A fresh ledger can compare the same exact path without sharing witness objects.
    internal enum PropertiesEdgeKind
    {
        BodyBlock, StoryAttachments, StoryMode,
        StoryRoot, StoryParagraph, StoryTable, Row, Cell, RowControl, CellControl, RowGrid,
        CellSpan, CellParagraph, NestedTable, CellOffsets, Note, NoteMode, NoteRoot,
        Run, RunControl, Shape, Group, Child, ShapeParagraph, Wrapper,
    }

    internal sealed record HeaderAttachment(int SectionIndex, Section? Section, SectionHeadersFooters Store, int Slot);
    private static HeaderFooter? PropertiesSlot(SectionHeadersFooters store, int slot) => slot switch
    {
        0 => store.Header, 1 => store.Footer, 2 => store.EvenHeader, 3 => store.EvenFooter,
        4 => store.FirstHeader, 5 => store.FirstFooter, _ => null,
    };
    internal sealed record PropertiesEdge(object Owner, PropertiesEdgeKind Kind, int Index, object? Value)
    {
        internal object? Read() => Kind switch
        {
            PropertiesEdgeKind.BodyBlock => ((TextDocument)Owner).Blocks.ElementAtOrDefault(Index),
            PropertiesEdgeKind.StoryAttachments => CurrentAttachments((TextDocument)Owner, (HeaderFooter)Value!),
            PropertiesEdgeKind.StoryMode => ((HeaderFooter)Owner).HasOrderedBlocks,
            PropertiesEdgeKind.StoryRoot => ((HeaderFooter)Owner).OrderedBlocks?.ElementAtOrDefault(Index),
            PropertiesEdgeKind.StoryParagraph => ((HeaderFooter)Owner).Paragraphs.ElementAtOrDefault(Index),
            PropertiesEdgeKind.StoryTable => ((HeaderFooter)Owner).Table,
            PropertiesEdgeKind.Row => ((Table)Owner).Rows.ElementAtOrDefault(Index),
            PropertiesEdgeKind.Cell => ((TableRow)Owner).Cells.ElementAtOrDefault(Index),
            PropertiesEdgeKind.RowControl => ((TableRow)Owner).RowContentControl,
            PropertiesEdgeKind.CellControl => ((TableCell)Owner).CellContentControl,
            PropertiesEdgeKind.RowGrid => (((TableRow)Owner).GridBefore, ((TableRow)Owner).GridAfter),
            PropertiesEdgeKind.CellSpan => (((TableCell)Owner).GridSpan, ((TableCell)Owner).VerticalMerge),
            PropertiesEdgeKind.CellParagraph => ((TableCell)Owner).Paragraphs.ElementAtOrDefault(Index),
            PropertiesEdgeKind.NestedTable => ((TableCell)Owner).NestedTables.ElementAtOrDefault(Index),
            PropertiesEdgeKind.CellOffsets => ((TableCell)Owner).NestedTableParagraphOffsets.ToArray(),
            PropertiesEdgeKind.Note => Index == 0 ? ((TextDocument)Owner).Footnotes.GetValueOrDefault((int)Value!)
                : ((TextDocument)Owner).Endnotes.GetValueOrDefault((int)Value!),
            PropertiesEdgeKind.NoteMode => Owner is Footnote f ? f.OrderedStory : ((Endnote)Owner).OrderedStory,
            PropertiesEdgeKind.NoteRoot => Owner is Footnote foot ? foot.Content.ElementAtOrDefault(Index) : ((Endnote)Owner).Content.ElementAtOrDefault(Index),
            PropertiesEdgeKind.Run => ((Paragraph)Owner).Runs.ElementAtOrDefault(Index),
            PropertiesEdgeKind.RunControl => ((Run)Owner).Control,
            PropertiesEdgeKind.Shape => ((Run)Owner).Shape,
            PropertiesEdgeKind.Group => ((Run)Owner).DrawingGroup,
            PropertiesEdgeKind.Child => ((DrawingGroup)Owner).Children.ElementAtOrDefault(Index),
            PropertiesEdgeKind.ShapeParagraph => ((Shape)Owner).TextParagraphs.ElementAtOrDefault(Index),
            PropertiesEdgeKind.Wrapper => new HeaderFooterWrapperOwnership((Block)Owner),
            _ => throw new InvalidOperationException("Unknown paragraph-properties source edge."),
        };
        internal bool Same(PropertiesEdge other) => ReferenceEquals(Owner, other.Owner) && Kind == other.Kind && Index == other.Index
            && (Kind == PropertiesEdgeKind.StoryAttachments
                ? ReferenceEquals(Value, other.Value) : SameValue(Value, other.Value));
        internal static bool SameValue(object? first, object? second) => first switch
        {
            HeaderFooterWrapperOwnership wrapper => second is HeaderFooterWrapperOwnership other && wrapper.SameOwner(other),
            int[] offsets => second is int[] other && offsets.SequenceEqual(other),
            HeaderAttachment[] routes => second is HeaderAttachment[] other && ParagraphPropertiesOwner.SameAttachments(routes, other),
            _ => first?.GetType().IsValueType == true ? Equals(first, second) : ReferenceEquals(first, second),
        };
    }

    internal sealed class ParagraphPropertiesOwner
    {
        internal TextDocument Document => _document;
        private readonly TextDocument _document;
        private readonly PropertiesEdge[] _path;
        private readonly HeaderAttachment[]? _attachments;
        internal Paragraph Paragraph { get; }
        internal bool Grouped { get; }
        internal Paragraph EmissionAnchor { get; }
        internal bool Eligible { get; }
        internal ParagraphPropertiesOwner(TextDocument document, Paragraph paragraph, PropertiesEdge[] path,
            bool eligible, bool grouped, Paragraph emissionAnchor, HeaderAttachment[]? attachments)
        {
            _document = document; Paragraph = paragraph; _path = path; Eligible = eligible;
            Grouped = grouped; EmissionAnchor = emissionAnchor; _attachments = attachments;
        }
        internal bool SameSource(ParagraphPropertiesOwner other) => ReferenceEquals(_document, other._document)
            && ReferenceEquals(Paragraph, other.Paragraph) && _path.Length == other._path.Length
            && _path.Zip(other._path).All(pair => pair.First.Same(pair.Second)) && SameAttachments(_attachments, other._attachments);
        internal static bool SameAttachments(HeaderAttachment[]? first, HeaderAttachment[]? second) =>
            first is null ? second is null : second is not null && first.Length == second.Length
                && first.Zip(second).All(pair => pair.First.SectionIndex == pair.Second.SectionIndex
                    && ReferenceEquals(pair.First.Section, pair.Second.Section)
                    && ReferenceEquals(pair.First.Store, pair.Second.Store) && pair.First.Slot == pair.Second.Slot);
        // Navigation exports copies of the same captured physical edges. It does not borrow
        // mutation eligibility (e.g. read-only story policy) or a paragraph-format snapshot.
        internal PropertiesEdge[] NavigationEdges() => _path.ToArray();
        internal HeaderAttachment[] NavigationAttachments() => _attachments?.ToArray() ?? [];
        internal bool IsNavigationPathCurrent(TextDocument document)
        {
            if (!ReferenceEquals(document, _document)) return false;
            try
            {
                return _path.All(edge => edge.Kind == PropertiesEdgeKind.Note
                    ? ReferenceEquals(edge.Read(), _path.First(item => item.Kind == PropertiesEdgeKind.NoteMode).Owner)
                    : edge.Kind == PropertiesEdgeKind.StoryAttachments
                        ? PropertiesEdge.SameValue(edge.Read(), _attachments)
                        : PropertiesEdge.SameValue(edge.Read(), edge.Value));
            }
            catch (InvalidOperationException) { return false; }
        }
        internal int EstimatedBytes => 256 + _path.Length * 64 + (_attachments?.Length ?? 0) * 64;
        internal PropertiesAppliedBoundary SealAppliedBoundary(int count) => new(this, _path, count);
        internal bool IsOwnerCurrent(TextDocument document)
        {
            if (!ReferenceEquals(document, _document)) return false;
            try
            {
                // A fresh pass includes foreign aliases in otherwise unsupported stored textboxes.
                // This is a query, not a way to retarget the original owner after graph changes.
                var ledger = PropertiesOwnerLedger.Capture(document);
                return ledger.TryGetOwner(Paragraph, out var current) && SameSource(current);
            }
            catch (InvalidOperationException) { return false; }
        }
    }

    // Bulk resolution can itself remove the group's host/section. Compare the actual sealed
    // applied edges, rather than demanding its pre-operation owner be attached before restoration.
    internal sealed class PropertiesAppliedBoundary
    {
        private readonly ParagraphPropertiesOwner _owner;
        private readonly (PropertiesEdge Edge, object? Value)[] _edges;
        private readonly int _occurrences;
        internal Paragraph Paragraph => _owner.Paragraph;
        internal PropertiesAppliedBoundary(ParagraphPropertiesOwner owner, PropertiesEdge[] path, int occurrences)
        {
            _owner = owner; _edges = path.Select(edge => (edge, edge.Read())).ToArray();
            _occurrences = occurrences;
        }
        internal void Validate(TextDocument document, int occurrences)
        {
            if (!ReferenceEquals(document, _owner.Document)
                || _edges.Any(edge => !PropertiesEdge.SameValue(edge.Value, edge.Edge.Read()))
                || occurrences != _occurrences)
                throw new InvalidOperationException("The resolved grouped paragraph's applied source edges changed before Undo.");
        }
    }
    internal static PropertiesAppliedBoundary[] SealAppliedPropertiesOwners(IReadOnlyList<ParagraphPropertiesOwner> owners)
    {
        if (owners.Count == 0) return [];
        var ledger = PropertiesOwnerLedger.Capture(owners[0].Document);
        if (!ledger.IsValid) throw new InvalidOperationException("The resolved grouped source ownership is invalid.");
        return owners.Select(owner => owner.SealAppliedBoundary(ledger.Count(owner.Paragraph))).ToArray();
    }
    internal static void ValidateAppliedPropertiesOwners(TextDocument document, IReadOnlyList<PropertiesAppliedBoundary> boundaries)
    {
        if (boundaries.Count == 0) return;
        var ledger = PropertiesOwnerLedger.Capture(document);
        if (!ledger.IsValid) throw new InvalidOperationException("The resolved grouped source ownership changed before Undo.");
        foreach (var boundary in boundaries) boundary.Validate(document, ledger.Count(boundary.Paragraph));
    }
    private static HeaderAttachment[] CurrentAttachments(TextDocument document, HeaderFooter story)
    {
        var result = new List<HeaderAttachment>(); var sections = document.Sections;
        for (var index = 0; index < sections.Count; index++)
        {
            var section = sections[index]; var store = section.HeadersFooters;
            for (var slot = 0; slot < 6; slot++)
                if (ReferenceEquals(PropertiesSlot(store, slot), story))
                    result.Add(new(index, index == sections.Count - 1 ? null : section, store, slot));
        }
        return result.ToArray();
    }

    internal sealed class ParagraphPropertiesWitness
    {
        internal ParagraphPropertiesOwner Owner { get; }
        internal Paragraph Paragraph => Owner.Paragraph;
        private readonly ParagraphFormatRevision _revision;
        private readonly string? _style;
        private readonly ParagraphFormatting _formatting;
        private readonly ParagraphFormatting _previousFormatting;
        internal ParagraphPropertiesWitness(ParagraphPropertiesOwner owner)
        {
            Owner = owner;
            _revision = Paragraph.ParagraphFormatRevision ?? throw new InvalidOperationException("The paragraph revision disappeared.");
            _style = Paragraph.StyleId; _formatting = Freeze(Paragraph.Formatting);
            _previousFormatting = Freeze(_revision.PreviousParagraphFormatting);
        }
        internal bool MatchesEntry(RevisionEntry entry) => ReferenceEquals(entry.Paragraph, Paragraph)
            && entry.Author == _revision.Author && entry.DateXml == _revision.DateXml;
        internal bool IsOwnerCurrent(TextDocument document) => Owner.IsOwnerCurrent(document);
        internal bool IsNavigationRevisionCurrent(RevisionEntry entry) => MatchesEntry(entry)
            && ReferenceEquals(Paragraph.ParagraphFormatRevision, _revision);
        internal bool IsCurrent(TextDocument document, RevisionEntry entry) => MatchesEntry(entry) && Owner.IsOwnerCurrent(document)
            && ReferenceEquals(Paragraph.ParagraphFormatRevision, _revision) && Paragraph.StyleId == _style
            && SameFormatting(Paragraph.Formatting, _formatting)
            && SameFormatting(_revision.PreviousParagraphFormatting, _previousFormatting);
        internal bool SameSource(ParagraphPropertiesWitness other) => Owner.SameSource(other.Owner)
            && ReferenceEquals(_revision, other._revision) && _style == other._style
            && SameFormatting(_formatting, other._formatting) && SameFormatting(_previousFormatting, other._previousFormatting);
        private static ParagraphFormatting Freeze(ParagraphFormatting source) => source with { TabStops = source.TabStops.ToArray() };
        private static bool SameFormatting(ParagraphFormatting source, ParagraphFormatting expected) =>
            (source with { TabStops = expected.TabStops }) == expected && source.TabStops.SequenceEqual(expected.TabStops);
    }

    private sealed class PropertiesOwnerCycleException() : InvalidOperationException("Cyclic paragraph-properties source ownership supplies no review authority.") { }

    // A drawing's stable anchor needs physical source ownership even while a permission-only
    // change makes pPr editing ineligible. This grants no edit permission or revision authority.
    internal static ParagraphPropertiesOwner? CaptureUniqueParagraphSourceOwner(TextDocument document, Paragraph paragraph, Shape? shape = null)
    {
        var ledger = PropertiesOwnerLedger.Capture(document);
        return ledger.IsValid && ledger.Count(paragraph) == 1 && (shape is null || ledger.ShapeCount(shape) == 1)
            ? ledger.NavigationOccurrences.Single(owner => ReferenceEquals(owner.Paragraph, paragraph)) : null;
    }

    private sealed class PropertiesOwnerLedger
    {
        private readonly TextDocument _document;
        private readonly List<ParagraphPropertiesOwner> _occurrences = [];
        private readonly Dictionary<Paragraph, int> _counts = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<Shape, int> _shapeCounts = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<object> _ancestry = new(ReferenceEqualityComparer.Instance);
        private Paragraph? _lastLegacy;
        internal bool IsValid { get; private set; }
        private PropertiesOwnerLedger(TextDocument document) => _document = document;
        internal static PropertiesOwnerLedger Capture(TextDocument document)
        {
            try
            {
                HeaderFooter.ValidateOrderedDocumentOwnership(document);
                var result = new PropertiesOwnerLedger(document); result.Capture(); result.IsValid = true; return result;
            }
            // Admission of NEW pPr authority must not expand the legacy listing/query failure
            // scope. Discard the whole partial ledger, never admit an early valid-looking owner.
            // Actual resolution keeps its existing structural/source validation.
            catch (HeaderFooterIntegrityException) { return new(document); }
            catch (PropertiesOwnerCycleException) { return new(document); }
        }
        internal int Count(Paragraph paragraph) => _counts.GetValueOrDefault(paragraph);
        internal int ShapeCount(Shape shape) => _shapeCounts.GetValueOrDefault(shape);
        internal bool TryGetOwner(Paragraph paragraph, out ParagraphPropertiesOwner owner)
        {
            owner = null!;
            if (!IsValid || !_counts.TryGetValue(paragraph, out var count) || count != 1) return false;
            owner = _occurrences.First(item => ReferenceEquals(item.Paragraph, paragraph));
            return owner.Eligible;
        }
        internal IReadOnlyList<ParagraphPropertiesOwner> NavigationOccurrences =>
            IsValid ? _occurrences.AsReadOnly() : Array.Empty<ParagraphPropertiesOwner>();
        internal IEnumerable<ParagraphPropertiesOwner> Owners => _occurrences.Where(owner => IsValid && owner.Eligible && _counts[owner.Paragraph] == 1);
        internal Dictionary<int, List<ParagraphPropertiesWitness>> EmissionPoints(Paragraph[] legacy)
        {
            // A reference joins an ALREADY admitted exact owner to its existing row position only.
            // It is never used to resolve/capture the owner's address or choose among physical aliases.
            var ordinals = new Dictionary<Paragraph, int>(ReferenceEqualityComparer.Instance);
            for (var index = 0; index < legacy.Length; index++) ordinals.TryAdd(legacy[index], index);
            var result = new Dictionary<int, List<ParagraphPropertiesWitness>>();
            foreach (var owner in Owners)
            {
                if (owner.Paragraph.ParagraphFormatRevision is null || !ordinals.TryGetValue(owner.EmissionAnchor, out var ordinal)) continue;
                if (!result.TryGetValue(ordinal, out var rows)) result.Add(ordinal, rows = []);
                rows.Add(new(owner));
            }
            return result;
        }
        private void Capture()
        {
            for (var index = 0; index < _document.Blocks.Count; index++)
                Block(_document.Blocks[index], [new(_document, PropertiesEdgeKind.BodyBlock, index, _document.Blocks[index])], true, false, false, null);
            var routes = new Dictionary<HeaderFooter, List<HeaderAttachment>>(ReferenceEqualityComparer.Instance);
            var stories = new List<HeaderFooter>(); var sections = _document.Sections;
            for (var sectionIndex = 0; sectionIndex < sections.Count; sectionIndex++)
            {
                var section = sections[sectionIndex]; var store = section.HeadersFooters;
                for (var slot = 0; slot < 6; slot++)
                    if (PropertiesSlot(store, slot) is { } story)
                    {
                        if (!routes.TryGetValue(story, out var attachments))
                        { routes.Add(story, attachments = []); stories.Add(story); }
                        attachments.Add(new(sectionIndex, sectionIndex == sections.Count - 1 ? null : section, store, slot));
                    }
            }
            foreach (var story in stories)
                Story(story, [new(_document, PropertiesEdgeKind.StoryAttachments, 0, story)], !story.IsReadOnly, false, routes[story].ToArray());
            foreach (var pair in _document.Footnotes)
                Note(pair.Key, pair.Value, true);
            foreach (var pair in _document.Endnotes)
                Note(pair.Key, pair.Value, false);
        }
        private static List<PropertiesEdge> Append(IReadOnlyList<PropertiesEdge> path, params PropertiesEdge[] edges) => [.. path, .. edges];
        private void Enter(object node)
        {
            if (!_ancestry.Add(node)) throw new PropertiesOwnerCycleException();
        }
        private void Note(int id, object note, bool footnote)
        {
            var mode = note is Footnote f ? f.OrderedStory : ((Endnote)note).OrderedStory;
            // The key is data in this edge; expected note identity has its own edge so no first match is used.
            var path = new List<PropertiesEdge> { new(_document, PropertiesEdgeKind.Note, footnote ? 0 : 1, id), new(note, PropertiesEdgeKind.NoteMode, 0, mode) };
            if (mode is not null) Story(mode.Storage, path, true, true, null);
            else
            {
                var content = note is Footnote foot ? foot.Content : ((Endnote)note).Content;
                for (var index = 0; index < content.Count; index++)
                    Block(content[index], Append(path, new PropertiesEdge(note, PropertiesEdgeKind.NoteRoot, index, content[index])), true, true, false, null);
            }
        }
        private void Story(HeaderFooter story, List<PropertiesEdge> path, bool eligible, bool note, HeaderAttachment[]? attachments)
        {
            Enter(story);
            try
            {
                story.EnsureValidStructure(); path = Append(path, new PropertiesEdge(story, PropertiesEdgeKind.StoryMode, 0, story.HasOrderedBlocks));
                if (story.HasOrderedBlocks)
                {
                    var roots = story.OrderedBlocks!;
                    for (var index = 0; index < roots.Count; index++)
                        Block(roots[index], Append(path, new PropertiesEdge(story, PropertiesEdgeKind.StoryRoot, index, roots[index])), eligible, note, false, attachments);
                }
                else if (story.Table is { } table)
                {
                    // Legacy Table's flat Paragraphs are documented display aliases, just like
                    // ordered-story/note Content. The actual table cells are the physical source.
                    Block(table, Append(path, new PropertiesEdge(story, PropertiesEdgeKind.StoryTable, 0, table)), eligible, note, false, attachments);
                }
                else
                    for (var index = 0; index < story.Paragraphs.Count; index++)
                        Block(story.Paragraphs[index], Append(path, new PropertiesEdge(story, PropertiesEdgeKind.StoryParagraph, index, story.Paragraphs[index])), eligible, note, false, attachments);
            }
            finally { _ancestry.Remove(story); }
        }
        private void Block(Block block, List<PropertiesEdge> path, bool eligible, bool note, bool grouped, HeaderAttachment[]? attachments, bool insideTextBox = false)
        {
            Enter(block);
            try
            {
                path = Append(path, new PropertiesEdge(block, PropertiesEdgeKind.Wrapper, 0, new HeaderFooterWrapperOwnership(block)));
                if (block is Paragraph paragraph)
                {
                    if (!grouped) _lastLegacy = paragraph;
                    var owner = new ParagraphPropertiesOwner(_document, paragraph, path.ToArray(), eligible, grouped,
                        grouped ? _lastLegacy ?? paragraph : paragraph, attachments);
                    _occurrences.Add(owner); _counts.TryGetValue(paragraph, out var count); _counts[paragraph] = count + 1;
                    for (var runIndex = 0; runIndex < paragraph.Runs.Count; runIndex++)
                    {
                        var run = paragraph.Runs[runIndex]; var runPath = Append(path, new(paragraph, PropertiesEdgeKind.Run, runIndex, run),
                            new(run, PropertiesEdgeKind.RunControl, 0, run.Control));
                        // Word excludes textboxes in notes and inside other textboxes. Their stored
                        // paths still count for ambiguity; only new pPr authority is unavailable.
                        if (run.Shape is { } shape) Shape(shape, Append(runPath, new PropertiesEdge(run, PropertiesEdgeKind.Shape, 0, shape)), eligible && !note && !insideTextBox, note, grouped, attachments);
                        if (run.DrawingGroup is { } group) Group(group, Append(runPath, new PropertiesEdge(run, PropertiesEdgeKind.Group, 0, group)), eligible && !note && !insideTextBox, note, attachments);
                    }
                }
                else if (block is Table table)
                    for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
                    {
                        var row = table.Rows[rowIndex]; var rowPath = Append(path, new(table, PropertiesEdgeKind.Row, rowIndex, row),
                            new(row, PropertiesEdgeKind.RowControl, 0, row.RowContentControl), new(row, PropertiesEdgeKind.RowGrid, 0, (row.GridBefore, row.GridAfter)));
                        for (var cellIndex = 0; cellIndex < row.Cells.Count; cellIndex++)
                        {
                            var cell = row.Cells[cellIndex];
                            var cellPath = Append(rowPath, new(row, PropertiesEdgeKind.Cell, cellIndex, cell),
                                new(cell, PropertiesEdgeKind.CellControl, 0, cell.CellContentControl),
                                new(cell, PropertiesEdgeKind.CellSpan, 0, (cell.GridSpan, cell.VerticalMerge)),
                                new(cell, PropertiesEdgeKind.CellOffsets, 0, cell.NestedTableParagraphOffsets.ToArray()));
                            for (var previous = 0; previous < cellIndex; previous++)
                                cellPath.Add(new(row.Cells[previous], PropertiesEdgeKind.CellSpan, 0, (row.Cells[previous].GridSpan, row.Cells[previous].VerticalMerge)));
                            // Iterate exact indexed storage. Reading order is joined separately to the
                            // unchanged legacy stream; ordered flat aliases are never extra owners.
                            for (var index = 0; index < cell.Paragraphs.Count; index++)
                                Block(cell.Paragraphs[index], Append(cellPath, new PropertiesEdge(cell, PropertiesEdgeKind.CellParagraph, index, cell.Paragraphs[index])), eligible, note, grouped, attachments);
                            for (var index = 0; index < cell.NestedTables.Count; index++)
                                Block(cell.NestedTables[index], Append(cellPath, new PropertiesEdge(cell, PropertiesEdgeKind.NestedTable, index, cell.NestedTables[index])), eligible, note, grouped, attachments);
                        }
                    }
            }
            finally { _ancestry.Remove(block); }
        }
        private void Shape(Shape shape, List<PropertiesEdge> path, bool eligible, bool note, bool grouped, HeaderAttachment[]? attachments)
        {
            _shapeCounts[shape] = _shapeCounts.GetValueOrDefault(shape) + 1;
            Enter(shape);
            try
            {
                for (var index = 0; index < shape.TextParagraphs.Count; index++)
                    Block(shape.TextParagraphs[index], Append(path, new PropertiesEdge(shape, PropertiesEdgeKind.ShapeParagraph, index, shape.TextParagraphs[index])), eligible, note, grouped, attachments, insideTextBox: true);
            }
            finally { _ancestry.Remove(shape); }
        }
        private void Group(DrawingGroup group, List<PropertiesEdge> path, bool eligible, bool note, HeaderAttachment[]? attachments)
        {
            Enter(group);
            try
            {
                for (var index = 0; index < group.Children.Count; index++)
                {
                    var child = group.Children[index]; var childPath = Append(path, new PropertiesEdge(group, PropertiesEdgeKind.Child, index, child));
                    if (child is Shape shape) Shape(shape, childPath, eligible, note, true, attachments);
                    else if (child is DrawingGroup nested) Group(nested, childPath, eligible, note, attachments);
                }
            }
            finally { _ancestry.Remove(group); }
        }
    }

    internal static IReadOnlyList<ParagraphPropertiesOwner> GroupedPropertiesOwners(TextDocument document) =>
        PropertiesOwnerLedger.Capture(document).Owners.Where(owner => owner.Grouped && owner.Paragraph.ParagraphFormatRevision is not null).ToArray();
}
