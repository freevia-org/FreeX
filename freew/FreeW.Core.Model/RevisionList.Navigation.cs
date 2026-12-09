namespace FreeW.Core.Model;

/// <summary>One copied physical table step; logical column and physical cell index are distinct.</summary>
public sealed class RevisionNavigationTableCell
{
    internal RevisionNavigationTableCell(Table table, int rowIndex, TableRow row, int cellIndex, TableCell cell, int? nestedTableIndex)
    {
        Table = table; RowIndex = rowIndex; Row = row; CellIndex = cellIndex; Cell = cell; NestedTableIndex = nestedTableIndex;
        LogicalColumn = TableGridProjection.ProjectRow(row)[cellIndex].StartColumn;
    }
    public Table Table { get; }
    public int RowIndex { get; }
    public TableRow Row { get; }
    public int CellIndex { get; }
    public TableCell Cell { get; }
    public int LogicalColumn { get; }
    public int? NestedTableIndex { get; }
}

/// <summary>The authored display attachment of one header/footer occurrence, not an inherited slot lookup.</summary>
public sealed class RevisionNavigationHeaderFooter
{
    internal RevisionNavigationHeaderFooter(RevisionList.HeaderAttachment attachment, HeaderFooter story, int paragraphIndex)
    { SectionIndex = attachment.SectionIndex; Section = attachment.Section; Store = attachment.Store;
        Story = story; DisplayParagraphIndex = paragraphIndex; Slot = attachment.Slot switch
        {
            0 => StoryHeaderFooterSlot.Header, 1 => StoryHeaderFooterSlot.Footer,
            2 => StoryHeaderFooterSlot.EvenHeader, 3 => StoryHeaderFooterSlot.EvenFooter,
            4 => StoryHeaderFooterSlot.FirstHeader, 5 => StoryHeaderFooterSlot.FirstFooter,
            _ => throw new InvalidOperationException("Unknown header/footer attachment."),
        }; }
    public int SectionIndex { get; }
    /// <summary>Null for the stable final section store, whose Section view may be synthesized.</summary>
    public Section? Section { get; }
    public SectionHeadersFooters Store { get; }
    public HeaderFooter Story { get; }
    public StoryHeaderFooterSlot Slot { get; }
    public int DisplayParagraphIndex { get; }
}

public sealed class RevisionNavigationNote
{
    internal RevisionNavigationNote(bool footnote, int id, object note, NoteParagraphAddress? address, int? legacyParagraphIndex)
    { IsFootnote = footnote; Id = id; Footnote = note as Footnote; Endnote = note as Endnote;
        Address = address; LegacyParagraphIndex = legacyParagraphIndex; }
    public bool IsFootnote { get; }
    public int Id { get; }
    public Footnote? Footnote { get; }
    public Endnote? Endnote { get; }
    /// <summary>Exact ordered address only; legacy Content occurrences use LegacyParagraphIndex.</summary>
    public NoteParagraphAddress? Address { get; }
    public int? LegacyParagraphIndex { get; }
}

public sealed class RevisionNavigationShape
{
    internal RevisionNavigationShape(Paragraph anchor, Run run, int runIndex, DrawingGroup? group,
        IEnumerable<int> childPath, Shape shape, int paragraphIndex)
    { AnchorParagraph = anchor; AnchorRun = run; AnchorRunIndex = runIndex; Group = group;
        ChildPath = Array.AsReadOnly(childPath.ToArray()); Shape = shape; ParagraphIndex = paragraphIndex; }
    public Paragraph AnchorParagraph { get; }
    public Run AnchorRun { get; }
    public int AnchorRunIndex { get; }
    public DrawingGroup? Group { get; }
    public IReadOnlyList<int> ChildPath { get; }
    public Shape Shape { get; }
    public int ParagraphIndex { get; }
}

/// <summary>
/// Read-only, internally admitted navigation data. Its public coordinates never grant mutation authority.
/// IsCurrent checks the captured source occurrence; it does not select a replacement or consult editing policy.
/// </summary>
public sealed class RevisionNavigationTarget
{
    private readonly RevisionList.NavigationStamp _stamp;
    internal RevisionNavigationTarget(RevisionList.NavigationStamp stamp, int rootIndex, int paragraphIndex,
        IEnumerable<RevisionNavigationTableCell> tables, RevisionNavigationHeaderFooter? headerFooter,
        RevisionNavigationNote? note, RevisionNavigationShape? shape)
    {
        _stamp = stamp; Document = stamp.Document; Paragraph = stamp.Paragraph; RootIndex = rootIndex;
        ParagraphIndex = paragraphIndex; TablePath = Array.AsReadOnly(tables.ToArray());
        HeaderFooter = headerFooter; Note = note; Shape = shape;
    }
    public TextDocument Document { get; }
    public Paragraph Paragraph { get; }
    /// <summary>The physical BODY block, story root or legacy paragraph slot.</summary>
    public int RootIndex { get; }
    /// <summary>The paragraph slot in the leaf container (separate from a shape text paragraph slot).</summary>
    public int ParagraphIndex { get; }
    public IReadOnlyList<RevisionNavigationTableCell> TablePath { get; }
    public RevisionNavigationHeaderFooter? HeaderFooter { get; }
    public RevisionNavigationNote? Note { get; }
    public RevisionNavigationShape? Shape { get; }
    public bool IsBody => HeaderFooter is null && Note is null;
    public bool IsCurrent(TextDocument document) => _stamp.IsCurrent(document);
}

public static partial class RevisionList
{
    internal sealed record NavigationOccurrence(ParagraphPropertiesOwner Owner, HeaderAttachment? Attachment, int DisplayParagraphIndex);

    internal sealed class NavigationStamp
    {
        private readonly NavigationOccurrence? _occurrence;
        private readonly RevisionEntry _entry;
        private readonly int _runIndex;
        private readonly FormatRevision? _format;
        private readonly NoteOrderedStory? _orderedNote;
        private readonly HeaderFooter? _displayStory;
        private readonly Paragraph? _displayParagraph;
        internal TextDocument Document { get; }
        internal Paragraph Paragraph => _entry.Paragraph;
        internal NavigationStamp(TextDocument document, RevisionEntry entry, NavigationOccurrence? occurrence, int runIndex)
        {
            Document = document; _entry = entry; _occurrence = occurrence; _runIndex = runIndex;
            _format = entry.Run?.FormatRevision;
            var edges = occurrence?.Owner.NavigationEdges() ?? [];
            _orderedNote = edges.FirstOrDefault(edge => edge.Kind == PropertiesEdgeKind.NoteMode)?.Value as NoteOrderedStory;
            if (occurrence is { DisplayParagraphIndex: >= 0 })
            {
                _displayStory = edges.FirstOrDefault(edge => edge.Kind == PropertiesEdgeKind.StoryAttachments)?.Value as HeaderFooter;
                _displayParagraph = _displayStory?.Paragraphs.ElementAtOrDefault(occurrence.DisplayParagraphIndex);
            }
        }
        internal bool Matches(RevisionEntry entry) => _entry.BlockIndex == entry.BlockIndex && _entry.Kind == entry.Kind
            && _entry.Author == entry.Author && _entry.DateXml == entry.DateXml && _entry.Text == entry.Text
            && _entry.Target == entry.Target && ReferenceEquals(Paragraph, entry.Paragraph)
            && ReferenceEquals(_entry.Run, entry.Run) && ReferenceEquals(_entry.PropertiesWitness, entry.PropertiesWitness)
            && ReferenceEquals(_entry.RowWitness, entry.RowWitness);
        internal bool IsCurrent(TextDocument document)
        {
            if (!ReferenceEquals(Document, document) || _occurrence is not { } occurrence
                || !occurrence.Owner.IsNavigationPathCurrent(document)
                || _displayStory is not null && (_displayParagraph is null
                    || !ReferenceEquals(_displayStory.Paragraphs.ElementAtOrDefault(occurrence.DisplayParagraphIndex), _displayParagraph))) return false;
            // The private storage edges do not include the separate ordered-note Content aliases.
            // Validate that whole note before building its public address; malformed unrelated
            // containers/projections refuse navigation without repairing the graph or throwing UI.
            if (_orderedNote is not null)
            {
                try { _orderedNote.EnsureValidStructure(); }
                catch (NoteStoryIntegrityException) { return false; }
            }
            if (_entry.Target == RevisionEntryTarget.TableRow)
                return _entry.RowWitness?.IsCurrent(document, _entry) == true;
            if (_entry.Target == RevisionEntryTarget.ParagraphProperties)
                return _entry.PropertiesWitness?.IsNavigationRevisionCurrent(_entry) == true
                    && PropertiesOwnerLedger.Capture(document).Count(Paragraph) == 1;
            if (_entry.Target == RevisionEntryTarget.ParagraphMark)
                return Paragraph.MarkRevision == (_entry.Kind == RevisionEntryKind.Insertion ? RevisionKind.Inserted : RevisionKind.Deleted)
                    && Paragraph.MarkRevisionAuthor == _entry.Author && Paragraph.MarkRevisionDateXml == _entry.DateXml;
            if (_entry.Run is not { } run || _runIndex < 0 || _runIndex >= Paragraph.Runs.Count
                || !ReferenceEquals(Paragraph.Runs[_runIndex], run) || run.Text != _entry.Text) return false;
            return _entry.Kind == RevisionEntryKind.Formatting
                ? ReferenceEquals(run.FormatRevision, _format) && _format is not null
                    && _format.Author == _entry.Author && _format.DateXml == _entry.DateXml
                : run.Revision == (_entry.Kind == RevisionEntryKind.Insertion ? RevisionKind.Inserted : RevisionKind.Deleted)
                    && run.RevisionAuthor == _entry.Author && run.RevisionDateXml == _entry.DateXml;
        }
        internal RevisionNavigationTarget? Packet()
        {
            if (!IsCurrent(Document) || _occurrence is not { } occurrence) return null;
            var edges = occurrence.Owner.NavigationEdges();
            var tables = new List<RevisionNavigationTableCell>();
            for (var index = 0; index < edges.Length; index++)
                if (edges[index] is { Kind: PropertiesEdgeKind.Row, Owner: Table table, Value: TableRow row } rowEdge)
                {
                    var cellEdge = edges.Skip(index + 1).FirstOrDefault(edge => edge.Kind == PropertiesEdgeKind.Cell);
                    if (cellEdge is { Value: TableCell cell })
                        tables.Add(new(table, rowEdge.Index, row, cellEdge.Index, cell,
                            edges.Take(index).LastOrDefault(edge => edge.Kind == PropertiesEdgeKind.NestedTable && ReferenceEquals(edge.Value, table))?.Index));
                }
            var root = edges.FirstOrDefault(edge => edge.Kind is PropertiesEdgeKind.BodyBlock or PropertiesEdgeKind.StoryRoot
                or PropertiesEdgeKind.StoryParagraph or PropertiesEdgeKind.StoryTable or PropertiesEdgeKind.NoteRoot);
            var leaf = edges.LastOrDefault(edge => edge.Kind is PropertiesEdgeKind.CellParagraph or PropertiesEdgeKind.StoryRoot
                or PropertiesEdgeKind.StoryParagraph or PropertiesEdgeKind.NoteRoot or PropertiesEdgeKind.BodyBlock);
            RevisionNavigationHeaderFooter? header = null;
            if (edges.FirstOrDefault(edge => edge.Kind == PropertiesEdgeKind.StoryAttachments)?.Value is HeaderFooter story)
            {
                // pPr rows use their already captured emission attachment. Group-only rows have
                // no legacy row; choose the first of the captured authored attachments explicitly.
                var attachment = occurrence.Attachment ?? occurrence.Owner.NavigationAttachments().FirstOrDefault();
                if (attachment is null) return null;
                header = new(attachment, story, occurrence.DisplayParagraphIndex);
            }
            RevisionNavigationNote? note = null;
            if (edges.FirstOrDefault(edge => edge.Kind == PropertiesEdgeKind.Note) is { } noteEdge)
            {
                if (edges.Any(edge => edge.Kind == PropertiesEdgeKind.ShapeParagraph)) return null;
                var mode = edges.First(edge => edge.Kind == PropertiesEdgeKind.NoteMode);
                var legacyIndex = mode.Value is null ? edges.First(edge => edge.Kind == PropertiesEdgeKind.NoteRoot).Index : (int?)null;
                var address = mode.Value is null ? null
                    : NoteStoryOwner.Capture(Document, (int)noteEdge.Value!, noteEdge.Index == 0).ParagraphAddress(Paragraph);
                note = new(noteEdge.Index == 0, (int)noteEdge.Value!, mode.Owner, address, legacyIndex);
            }
            RevisionNavigationShape? shapeRoute = null;
            if (edges.Count(edge => edge.Kind == PropertiesEdgeKind.ShapeParagraph) > 1) return null;
            var anchor = edges.FirstOrDefault(edge => edge.Kind == PropertiesEdgeKind.Run);
            if (anchor is { Owner: Paragraph anchorParagraph, Value: Run anchorRun })
            {
                // Stored note textboxes have no supported native caret surface.
                if (note is not null) return null;
                var shapeEdge = edges.LastOrDefault(edge => edge.Kind == PropertiesEdgeKind.ShapeParagraph);
                if (shapeEdge is { Owner: Shape shape })
                    shapeRoute = new(anchorParagraph, anchorRun, anchor.Index,
                        edges.FirstOrDefault(edge => edge.Kind == PropertiesEdgeKind.Group)?.Value as DrawingGroup,
                        edges.Where(edge => edge.Kind == PropertiesEdgeKind.Child).Select(edge => edge.Index), shape, shapeEdge.Index);
            }
            return new(this, root?.Index ?? 0, leaf?.Index ?? 0, tables, header, note, shapeRoute);
        }
    }

    /// <summary>
    /// Resolves navigation only. Stamped entries never fall back to a body ordinal after source changes.
    /// Seven-argument manually constructed legacy BODY entries retain their compatibility path.
    /// </summary>
    public static RevisionNavigationTarget? ResolveNavigationTarget(TextDocument document, RevisionEntry entry)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(entry);
        if (entry.NavigationOwner is { } captured)
            return ReferenceEquals(document, captured.Document) && captured.Matches(entry) ? captured.Packet() : null;
        if (entry.Target is RevisionEntryTarget.ParagraphProperties or RevisionEntryTarget.TableRow || !ValidTarget(entry)) return null;
        var ledger = PropertiesOwnerLedger.Capture(document);
        var paragraphs = EnumerateParagraphs(document).ToArray();
        if (entry.BlockIndex < 0 || entry.BlockIndex >= paragraphs.Length
            || !ReferenceEquals(paragraphs[entry.BlockIndex], entry.Paragraph)) return null;
        var occurrence = NavigationEmissionOwners(document, ledger, paragraphs)[entry.BlockIndex];
        if (occurrence is null || !occurrence.Owner.NavigationEdges().Any(edge => edge.Kind == PropertiesEdgeKind.BodyBlock)) return null;
        var runIndex = entry.Run is null ? -1 : entry.Paragraph.Runs.FindIndex(run => ReferenceEquals(run, entry.Run));
        if (entry.Run is not null && entry.Paragraph.Runs.Count(run => ReferenceEquals(run, entry.Run)) != 1) return null;
        return new NavigationStamp(document, entry, occurrence, runIndex).Packet();
    }

    private static RevisionEntry StampNavigation(TextDocument document, RevisionEntry entry, NavigationOccurrence? occurrence, int runIndex)
    {
        // Even an unhandled occurrence is stamped: null authority must not enable BODY fallback.
        return entry with { NavigationOwner = new NavigationStamp(document, entry, occurrence, runIndex) };
    }

    private static NavigationOccurrence?[] NavigationEmissionOwners(TextDocument document, PropertiesOwnerLedger ledger, Paragraph[] legacy)
    {
        var owners = ledger.NavigationOccurrences;
        var paths = owners.ToDictionary(owner => owner, owner => owner.NavigationEdges());
        var scopes = new Dictionary<object, Dictionary<Paragraph, List<ParagraphPropertiesOwner>>>(ReferenceEqualityComparer.Instance);
        foreach (var owner in owners)
        {
            var path = paths[owner];
            object scope = path[0].Kind == PropertiesEdgeKind.StoryAttachments ? path[0].Value!
                : path[0].Kind == PropertiesEdgeKind.Note ? path.First(edge => edge.Kind == PropertiesEdgeKind.NoteMode).Owner : document;
            if (!scopes.TryGetValue(scope, out var paragraphs))
                scopes.Add(scope, paragraphs = new(ReferenceEqualityComparer.Instance));
            if (!paragraphs.TryGetValue(owner.Paragraph, out var occurrences)) paragraphs.Add(owner.Paragraph, occurrences = []);
            occurrences.Add(owner);
        }
        var legacyTableProjections = new Dictionary<HeaderFooter, ParagraphPropertiesOwner[]?>(ReferenceEqualityComparer.Instance);
        var emitted = new List<(Paragraph Paragraph, NavigationOccurrence? Occurrence)>();
        // The ledger's storage pass is authority, not the reading-order contract. Join each
        // indexed BODY emission to its exact captured path, independently of ledger list order.
        var body = new Dictionary<string, ParagraphPropertiesOwner?>(StringComparer.Ordinal);
        foreach (var owner in owners.Where(owner => !owner.Grouped && paths[owner][0].Kind == PropertiesEdgeKind.BodyBlock))
        {
            var key = BodyEmissionKey(paths[owner].Where(edge => IsBodyEmissionIndex(edge.Kind)).Select(edge => (edge.Kind, edge.Index)));
            if (!body.TryAdd(key, owner)) body[key] = null;
        }
        for (var index = 0; index < document.Blocks.Count; index++)
            AppendBodyBlock(document.Blocks[index], [(PropertiesEdgeKind.BodyBlock, index)]);
        foreach (var section in document.Sections.Select((value, index) => (value, index)))
            for (var slot = 0; slot < 6; slot++)
                if (PropertiesSlot(section.value.HeadersFooters, slot) is { } story)
                {
                    var attachment = new HeaderAttachment(section.index, section.index == document.Sections.Count - 1 ? null : section.value,
                        section.value.HeadersFooters, slot);
                    for (var flat = 0; flat < story.Paragraphs.Count; flat++)
                        AppendExpanded(story.Paragraphs[flat], story,
                            attachment, flat, story.HasOrderedBlocks || story.Table is not null ? null : PropertiesEdgeKind.StoryParagraph);
                }
        foreach (var note in document.Footnotes.Values) AppendNote(note);
        foreach (var note in document.Endnotes.Values) AppendNote(note);
        if (emitted.Count != legacy.Length || !emitted.Select(item => item.Paragraph).Zip(legacy).All(pair => ReferenceEquals(pair.First, pair.Second)))
            return new NavigationOccurrence?[legacy.Length];
        return emitted.Select(item => item.Occurrence).ToArray();

        void AppendBodyBlock(Block block, List<(PropertiesEdgeKind Kind, int Index)> route)
        {
            if (block is Paragraph paragraph) { AppendBodyParagraph(paragraph, route); return; }
            if (block is not Table table) return;
            for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
                for (var cellIndex = 0; cellIndex < table.Rows[rowIndex].Cells.Count; cellIndex++)
                {
                    var cell = table.Rows[rowIndex].Cells[cellIndex];
                    List<(PropertiesEdgeKind Kind, int Index)> cellRoute = [.. route,
                        (PropertiesEdgeKind.Row, rowIndex), (PropertiesEdgeKind.Cell, cellIndex)];
                    // Match the existing non-logical legacy BODY walk exactly: paragraphs, then
                    // nested tables. NestedTableParagraphOffsets belongs to other opt-in walks.
                    for (var index = 0; index < cell.Paragraphs.Count; index++)
                        AppendBodyParagraph(cell.Paragraphs[index], [.. cellRoute, (PropertiesEdgeKind.CellParagraph, index)]);
                    for (var index = 0; index < cell.NestedTables.Count; index++)
                        AppendBodyBlock(cell.NestedTables[index], [.. cellRoute, (PropertiesEdgeKind.NestedTable, index)]);
                }
        }
        void AppendBodyParagraph(Paragraph paragraph, List<(PropertiesEdgeKind Kind, int Index)> route)
        {
            body.TryGetValue(BodyEmissionKey(route), out var owner);
            emitted.Add((paragraph, owner is not null && ReferenceEquals(owner.Paragraph, paragraph) ? new(owner, null, -1) : null));
            for (var runIndex = 0; runIndex < paragraph.Runs.Count; runIndex++)
                if (paragraph.Runs[runIndex].Shape is { } shape)
                    for (var index = 0; index < shape.TextParagraphs.Count; index++)
                        AppendBodyParagraph(shape.TextParagraphs[index], [.. route,
                            (PropertiesEdgeKind.Run, runIndex), (PropertiesEdgeKind.Shape, 0), (PropertiesEdgeKind.ShapeParagraph, index)]);
        }
        void AppendNote(object note)
        {
            var story = note is Footnote f ? f.OrderedStory : ((Endnote)note).OrderedStory;
            var content = note is Footnote foot ? foot.Content : ((Endnote)note).Content;
            var paragraphs = story?.EnumerateParagraphs(true) ?? content;
            var flat = 0;
            foreach (var paragraph in paragraphs)
            {
                AppendExpanded(paragraph, note, null, flat, story is null ? PropertiesEdgeKind.NoteRoot : null);
                flat++;
            }
        }
        void AppendExpanded(Paragraph paragraph, object scope,
            HeaderAttachment? attachment, int flat, PropertiesEdgeKind? indexedKind)
        {
            scopes.TryGetValue(scope, out var scoped);
            var candidates = scoped?.GetValueOrDefault(paragraph) ?? [];
            // Flat ordered aliases join only an unambiguous exact physical owner, never the first
            // matching paragraph. Legacy duplicate flat storage uses its authored index instead.
            var roots = candidates.Where(owner => !owner.Grouped && ReferenceEquals(owner.Paragraph, paragraph)
                && !paths[owner].Any(edge => edge.Kind == PropertiesEdgeKind.Run)
                && (indexedKind is null || paths[owner].Any(edge => edge.Kind == indexedKind && edge.Index == flat))).ToArray();
            var rootOwner = roots.Length == 1 ? roots[0] : null;
            if (scope is HeaderFooter { HasOrderedBlocks: false, Table: not null } legacyStory)
            {
                // A legacy table's flat aliases may repeat the same Paragraph object. Only an
                // exact full projection join supplies an authored occurrence index for that case;
                // a custom ambiguous alias order supplies no navigation authority.
                if (!legacyTableProjections.TryGetValue(legacyStory, out var physical))
                {
                    physical = owners.Where(owner => !owner.Grouped && paths[owner][0].Kind == PropertiesEdgeKind.StoryAttachments
                        && ReferenceEquals(paths[owner][0].Value, legacyStory)
                        && !paths[owner].Any(edge => edge.Kind == PropertiesEdgeKind.Run)).ToArray();
                    if (physical.Length != legacyStory.Paragraphs.Count
                        || !physical.Select(owner => owner.Paragraph).Zip(legacyStory.Paragraphs).All(pair => ReferenceEquals(pair.First, pair.Second)))
                        physical = null;
                    legacyTableProjections.Add(legacyStory, physical);
                }
                if (physical is not null) rootOwner = physical[flat];
            }
            foreach (var expanded in ExpandNavigationParagraph(paragraph))
            {
                ParagraphPropertiesOwner? owner = null;
                if (rootOwner is not null)
                {
                    var path = paths[rootOwner];
                    var matches = (scoped?.GetValueOrDefault(expanded) ?? []).Where(item => !item.Grouped
                        && paths[item].Length >= path.Length
                        && paths[item].Take(path.Length).Zip(path).All(pair => pair.First.Same(pair.Second))).ToArray();
                    if (matches.Length == 1) owner = matches[0];
                }
                emitted.Add((expanded, owner is null ? null : new(owner, attachment, flat)));
            }
        }
    }
    // This private indexed emission key joins a known traversal to an existing owner. It is not
    // public authority: the stamp still validates every original reference/wrapper edge.
    private static bool IsBodyEmissionIndex(PropertiesEdgeKind kind) => kind is PropertiesEdgeKind.BodyBlock
        or PropertiesEdgeKind.Row or PropertiesEdgeKind.Cell or PropertiesEdgeKind.CellParagraph or PropertiesEdgeKind.NestedTable
        or PropertiesEdgeKind.Run or PropertiesEdgeKind.Shape or PropertiesEdgeKind.ShapeParagraph;
    private static string BodyEmissionKey(IEnumerable<(PropertiesEdgeKind Kind, int Index)> route) =>
        string.Join("/", route.Select(step => $"{(int)step.Kind}:{step.Index}"));

    private static IEnumerable<Paragraph> ExpandNavigationParagraph(Paragraph paragraph)
    {
        yield return paragraph;
        foreach (var run in paragraph.Runs)
            if (run.Shape is { } shape)
                foreach (var child in shape.TextParagraphs)
                    foreach (var item in ExpandNavigationParagraph(child)) yield return item;
    }
}
