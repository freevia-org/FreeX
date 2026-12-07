namespace FreeW.Core.Model;

/// <summary>
/// The kind of tracked change a <see cref="RevisionEntry"/> describes — what Word's Reviewing Pane shows
/// as the revision's verb. <see cref="Insertion"/>/<see cref="Deletion"/> mirror <see cref="RevisionKind"/>;
/// <see cref="Formatting"/> is a tracked run or paragraph-properties formatting change.
/// </summary>
public enum RevisionEntryKind
{
    Insertion,
    Deletion,
    Formatting
}

/// <summary>The source carrying a revision; distinct from its insertion/deletion/formatting verb.</summary>
public enum RevisionEntryTarget { Run, ParagraphMark, ParagraphProperties }

/// <summary>
/// One reviewable tracked change, as surfaced by the Reviewing Pane: the change's <see cref="Kind"/>,
/// <see cref="Author"/>, <see cref="DateXml"/> (the raw W3CDTF timestamp, or null), and the affected
/// <see cref="Text"/>. <see cref="BlockIndex"/> is the index of the owning paragraph in the document's
/// body-paragraph walk (top-level paragraphs and those nested in table cells, in order) — a stable handle
/// for click-to-navigate. The owning <see cref="Paragraph"/> and <see cref="Run"/> are carried so a single
/// entry can be accepted or rejected directly. A null <see cref="Run"/> describes either a paragraph mark
/// or paragraph properties, distinguished by <see cref="Target"/>. Mark entries use the pilcrow as text.
/// Immutable snapshot: re-enumerate after any accept/reject.
/// </summary>
public sealed record RevisionEntry(
    int BlockIndex,
    RevisionEntryKind Kind,
    string? Author,
    string? DateXml,
    string Text,
    Paragraph Paragraph,
    Run? Run)
{
    private RevisionEntryTarget? _target;
    /// <summary>Legacy entries derive their target from the CURRENT Run, including record-with edits.
    /// A paragraph-properties role alone grants no authority without its internal captured source.</summary>
    public RevisionEntryTarget Target
    {
        get => _target ?? (Run is null ? RevisionEntryTarget.ParagraphMark : RevisionEntryTarget.Run);
        init => _target = value;
    }
    internal RevisionList.ParagraphPropertiesWitness? PropertiesWitness { get; init; }
}

/// <summary>
/// Pure, unit-testable enumeration and single-revision resolution over the tracked changes carried on the
/// document's runs — the model behind Word's Reviewing Pane and its Accept/Reject (this one) + Previous/Next
/// commands. <see cref="Enumerate"/> lists every revision in reading order; <see cref="Accept"/> and
/// <see cref="Reject"/> resolve exactly one of them (leaving every other revision untouched), reusing the
/// same accept/reject semantics as <see cref="TrackChanges"/>. Nothing here touches the editor or docx layers.
/// </summary>
public static class RevisionList
{
    /// <summary>
    /// Every tracked change reachable anywhere <see cref="TrackChanges"/> resolves one — the document body
    /// (top-level paragraphs and those nested in table cells, to any depth, plus any text-box shape), every
    /// header/footer slot of every section, and every footnote/endnote — in reading order: for each such
    /// paragraph, each run carrying an insertion/deletion mark, each run carrying a tracked formatting
    /// change, and (if set) the paragraph's own end-of-paragraph-mark revision
    /// (<see cref="Paragraph.MarkRevision"/>, a <see cref="RevisionEntry"/> with a null <see cref="RevisionEntry.Run"/>),
    /// as a <see cref="RevisionEntry"/>. A single run can yield two entries when it is both inserted/deleted
    /// and format-changed (mirroring how <see cref="TrackChanges"/> resolves the two marks independently).
    /// A uniquely owned top-level body paragraph's properties revision adds a separate Formatting row
    /// after its existing run/mark rows. Other story run/mark order and duplicates stay unchanged.
    /// Order drives the Reviewing Pane and Previous/Next navigation.
    /// </summary>
    public static IReadOnlyList<RevisionEntry> Enumerate(TextDocument document)
    {
        var entries = new List<RevisionEntry>();
        // Preserve the existing all-story walk exactly, including duplicate run/mark occurrences.
        var paragraphs = EnumerateParagraphs(document).ToArray();
        var occurrences = new Dictionary<Paragraph, (int Count, int Ordinal)>(ReferenceEqualityComparer.Instance);
        for (var ordinal = 0; ordinal < paragraphs.Length; ordinal++)
        {
            var source = paragraphs[ordinal];
            occurrences.TryGetValue(source, out var previous);
            occurrences[source] = (previous.Count + 1, ordinal);
        }
        var properties = new Dictionary<int, ParagraphPropertiesWitness>();
        for (var slot = 0; slot < document.Blocks.Count; slot++)
            if (document.Blocks[slot] is Paragraph source && source.ParagraphFormatRevision is not null
                && occurrences.TryGetValue(source, out var occurrence) && occurrence.Count == 1)
            {
                // The canonical slot comes ONLY from this indexed root walk, never a flattened
                // ordinal or first paragraph-reference match. The ordinal is an emission join key.
                try { properties.Add(occurrence.Ordinal, new(document, slot, source)); }
                catch (InvalidOperationException) { } // An invalid owner supplies no new pPr authority.
            }
        var blockIndex = 0;
        foreach (var paragraph in paragraphs)
        {
            foreach (var run in paragraph.Runs)
            {
                if (run.Revision == RevisionKind.Inserted)
                    entries.Add(new RevisionEntry(blockIndex, RevisionEntryKind.Insertion, run.RevisionAuthor, run.RevisionDateXml, run.Text, paragraph, run));
                else if (run.Revision == RevisionKind.Deleted)
                    entries.Add(new RevisionEntry(blockIndex, RevisionEntryKind.Deletion, run.RevisionAuthor, run.RevisionDateXml, run.Text, paragraph, run));

                if (run.FormatRevision is { } format)
                    entries.Add(new RevisionEntry(blockIndex, RevisionEntryKind.Formatting, format.Author, format.DateXml, run.Text, paragraph, run));
            }

            var markText = FormattingMarks.Pilcrow.ToString();
            if (paragraph.MarkRevision == RevisionKind.Inserted)
                entries.Add(new RevisionEntry(blockIndex, RevisionEntryKind.Insertion, paragraph.MarkRevisionAuthor, paragraph.MarkRevisionDateXml, markText, paragraph, null));
            else if (paragraph.MarkRevision == RevisionKind.Deleted)
                entries.Add(new RevisionEntry(blockIndex, RevisionEntryKind.Deletion, paragraph.MarkRevisionAuthor, paragraph.MarkRevisionDateXml, markText, paragraph, null));

            if (properties.TryGetValue(blockIndex, out var witness))
            {
                var revision = paragraph.ParagraphFormatRevision!;
                entries.Add(new RevisionEntry(blockIndex, RevisionEntryKind.Formatting, revision.Author, revision.DateXml,
                    ParagraphPropertiesPreview(paragraph), paragraph, null)
                { Target = RevisionEntryTarget.ParagraphProperties, PropertiesWitness = witness });
            }
            blockIndex++;
        }

        return entries;
    }

    private static string ParagraphPropertiesPreview(Paragraph paragraph)
    {
        const int limit = 96;
        var preview = new System.Text.StringBuilder(limit);
        foreach (var run in paragraph.Runs)
        {
            var remaining = limit - preview.Length;
            if (remaining == 0) break;
            preview.Append(run.Text, 0, Math.Min(remaining, run.Text.Length));
        }
        // Do not leave a clipped UTF-16 pair at the end of the literal preview.
        if (preview.Length > 0 && char.IsHighSurrogate(preview[preview.Length - 1])) preview.Length--;
        return preview.Length == 0 ? FormattingMarks.Pilcrow.ToString() : preview.ToString();
    }

    /// <summary>
    /// Accept exactly the change described by <paramref name="entry"/>, leaving every other revision in
    /// place. An insertion becomes ordinary text; a deletion's run is removed; a formatting change keeps the
    /// new formatting and clears its mark. The document is mutated in place. A no-op if the entry's run is no
    /// longer in its paragraph (e.g. the list is stale). Returns true when something was resolved.
    /// </summary>
    public static bool Accept(TextDocument document, RevisionEntry entry) => Resolve(document, entry, accept: true);

    /// <summary>
    /// Reject exactly the change described by <paramref name="entry"/>, leaving every other revision in
    /// place. An insertion's run is removed; a deletion becomes ordinary text; a formatting change restores
    /// the previous formatting and clears its mark. The document is mutated in place. A no-op if the entry's
    /// run is no longer in its paragraph (stale list). Returns true when something was resolved.
    /// </summary>
    public static bool Reject(TextDocument document, RevisionEntry entry) => Resolve(document, entry, accept: false);

    /// <summary>
    /// The paragraph containing <paramref name="run"/>'s paired move run (see the "A Word move" doc comment
    /// on <see cref="Resolve"/> below), or null if <paramref name="run"/> doesn't carry a
    /// <see cref="Run.MoveRevisionId"/> or no other run shares it. <see cref="Accept"/>/<see cref="Reject"/>
    /// silently resolve this OTHER paragraph too whenever <paramref name="run"/> is half of a tracked move --
    /// exposed so a caller that snapshots state for undo can find and capture that paragraph as well, not
    /// just the one <paramref name="entry"/> nominally points at.
    /// </summary>
    public static Paragraph? FindMovePairParagraph(TextDocument document, Run run)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(run);
        return run.MoveRevisionId is { } moveId ? FindMovePair(document, run, moveId)?.Paragraph : null;
    }

    // Resolve one entry's mark only. For an insertion/deletion entry we touch the run's Revision mark; for a
    // formatting entry we touch only its FormatRevision (the two are independent, exactly as TrackChanges
    // treats them). This deliberately does NOT clear the other mark on a doubly-marked run, so accepting an
    // insertion on a run that is also format-changed leaves the format revision pending (and vice versa).
    //
    // A Word move (w:moveFrom/w:moveTo) is modelled as two runs sharing Run.MoveRevisionId: the source run
    // (RevisionKind.Deleted) and the destination run (RevisionKind.Inserted) -- see TextDocument.cs's
    // MoveRevisionId doc comment. Resolving only one half independently corrupts the document (the moved
    // text is duplicated or lost entirely), so when the entry's run carries a MoveRevisionId we look up its
    // paired run anywhere in the document body and resolve it in the SAME accept/reject direction, right
    // here, in the same call. This mirrors how TrackChanges.AcceptAll/RejectAll already behave -- they
    // happen to be safe because every run in the document is resolved in one direction -- so a linked move
    // now gets that same "both halves together" treatment from the single-entry Accept/Reject path too.
    /// <summary>Checks an entry's original source rather than retargeting its ordinal or metadata.</summary>
    public static bool IsCurrent(TextDocument document, RevisionEntry entry)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(entry);
        if (!ValidTarget(entry)) return false;
        if (entry.Target == RevisionEntryTarget.ParagraphProperties)
            return entry.PropertiesWitness?.IsCurrent(document, entry) == true;
        return Enumerate(document).Any(current => IsSameTarget(current, entry));
    }

    /// <summary>Explicit source identity for re-enumerated rows. Record/value equality is not admission.</summary>
    public static bool IsSameTarget(RevisionEntry left, RevisionEntry right)
    {
        ArgumentNullException.ThrowIfNull(left); ArgumentNullException.ThrowIfNull(right);
        if (!ValidTarget(left) || !ValidTarget(right) || left.Target != right.Target || left.Kind != right.Kind
            || !ReferenceEquals(left.Paragraph, right.Paragraph) || !ReferenceEquals(left.Run, right.Run)) return false;
        return left.Target != RevisionEntryTarget.ParagraphProperties
            || left.PropertiesWitness is { } first && right.PropertiesWitness is { } second && first.SameSource(second);
    }
    private static bool ValidTarget(RevisionEntry entry) => entry.Target switch
    {
        RevisionEntryTarget.Run => entry.Run is not null && (entry.Kind is RevisionEntryKind.Insertion or RevisionEntryKind.Deletion or RevisionEntryKind.Formatting),
        RevisionEntryTarget.ParagraphMark => entry.Run is null && (entry.Kind is RevisionEntryKind.Insertion or RevisionEntryKind.Deletion),
        RevisionEntryTarget.ParagraphProperties => entry.Run is null && entry.Kind == RevisionEntryKind.Formatting
            && entry.PropertiesWitness?.MatchesEntry(entry) == true,
        _ => false,
    };
    // Undo runs after resolution removed the revision. Only its original physical owner may
    // receive the retained snapshot; initial Apply/Redo additionally requires the pending source.
    internal static bool IsParagraphPropertiesHistoryTargetCurrent(TextDocument document, RevisionEntry entry, bool apply) =>
        ValidTarget(entry) && entry.Target == RevisionEntryTarget.ParagraphProperties
        && entry.PropertiesWitness is { } witness
        && (apply ? witness.IsCurrent(document, entry) : witness.IsOwnerCurrent(document));

    internal sealed class ParagraphPropertiesWitness
    {
        private readonly TextDocument _document;
        private readonly int _slot;
        private readonly Paragraph _paragraph;
        private readonly ParagraphFormattingTarget _owner;
        private readonly ParagraphFormatRevision _revision;
        private readonly string? _style;
        private readonly ParagraphFormatting _formatting;
        private readonly ParagraphFormatting _previousFormatting;
        internal ParagraphPropertiesWitness(TextDocument document, int slot, Paragraph paragraph)
        {
            _document = document; _slot = slot; _paragraph = paragraph;
            _owner = ParagraphFormattingTarget.ForBody(document, slot, paragraph);
            _revision = paragraph.ParagraphFormatRevision ?? throw new InvalidOperationException("The paragraph revision disappeared.");
            _style = paragraph.StyleId; _formatting = Freeze(paragraph.Formatting);
            _previousFormatting = Freeze(_revision.PreviousParagraphFormatting);
        }
        internal bool MatchesEntry(RevisionEntry entry) => ReferenceEquals(entry.Paragraph, _paragraph)
            && entry.Author == _revision.Author && entry.DateXml == _revision.DateXml;
        private bool IsOriginalSlotCurrent(TextDocument document) => ReferenceEquals(document, _document) && _owner.IsCurrent
            && ReferenceEquals(document.Blocks.ElementAtOrDefault(_slot), _paragraph);
        private bool IsUniqueOccurrence(TextDocument document) =>
            EnumerateParagraphs(document).Count(source => ReferenceEquals(source, _paragraph)) == 1;
        internal bool IsOwnerCurrent(TextDocument document) => IsOriginalSlotCurrent(document) && IsUniqueOccurrence(document);
        internal bool IsCurrent(TextDocument document, RevisionEntry entry) => MatchesEntry(entry) && IsOriginalSlotCurrent(document)
            && ReferenceEquals(_paragraph.ParagraphFormatRevision, _revision) && _paragraph.StyleId == _style
            && SameFormatting(_paragraph.Formatting, _formatting)
            && SameFormatting(_revision.PreviousParagraphFormatting, _previousFormatting) && IsUniqueOccurrence(document);
        internal bool SameSource(ParagraphPropertiesWitness other) => ReferenceEquals(_document, other._document)
            && _slot == other._slot && ReferenceEquals(_paragraph, other._paragraph) && ReferenceEquals(_revision, other._revision)
            && _style == other._style && SameFormatting(_formatting, other._formatting)
            && SameFormatting(_previousFormatting, other._previousFormatting);
        private static ParagraphFormatting Freeze(ParagraphFormatting source) => source with { TabStops = source.TabStops.ToArray() };
        private static bool SameFormatting(ParagraphFormatting source, ParagraphFormatting expected) =>
            (source with { TabStops = expected.TabStops }) == expected && source.TabStops.SequenceEqual(expected.TabStops);
    }

    internal static bool CanResolve(TextDocument document, RevisionEntry entry, bool accept) =>
        Resolve(document, entry, accept, apply: false);

    private static bool Resolve(TextDocument document, RevisionEntry entry, bool accept, bool apply = true)
    {
        if (!IsCurrent(document, entry)) return false;
        var paragraph = entry.Paragraph;
        var run = entry.Run;
        if (entry.Target == RevisionEntryTarget.ParagraphProperties)
            return !apply || TrackChanges.ResolveParagraphProperties(paragraph, accept);
        if (entry.Target == RevisionEntryTarget.ParagraphMark)
            return ResolveMarkRevision(document, paragraph, accept, apply);
        if (run is null) return false;
        if (!apply) return true;

        var index = paragraph.Runs.IndexOf(run);
        if (index < 0)
            return false;

        if (entry.Kind == RevisionEntryKind.Formatting)
        {
            if (run.FormatRevision is not { } format)
                return false;
            if (!accept)
                run.Formatting = format.PreviousFormatting;
            run.FormatRevision = null;
            return true;
        }

        // Capture the paired move run (if any) before mutating -- removing entry's run must not disturb
        // the search, and the pair must be resolved even though it lives in a different Run instance (and
        // possibly a different paragraph).
        var moveId = run.MoveRevisionId;
        var pair = moveId is { } id ? FindMovePair(document, run, id) : null;

        if (!ResolveInsertionOrDeletion(paragraph, run, index, accept))
            return false;

        if (pair is { } linked)
        {
            var pairIndex = linked.Paragraph.Runs.IndexOf(linked.Run);
            if (pairIndex >= 0)
                ResolveInsertionOrDeletion(linked.Paragraph, linked.Run, pairIndex, accept);
        }

        return true;
    }

    // Drop the run when the change is being thrown away (insertion rejected or deletion accepted);
    // otherwise keep the run as ordinary text and clear its revision metadata.
    private static bool ResolveInsertionOrDeletion(Paragraph paragraph, Run run, int index, bool accept)
    {
        var dropKind = accept ? RevisionKind.Deleted : RevisionKind.Inserted;
        if (run.Revision == RevisionKind.None)
            return false;

        if (run.Revision == dropKind)
        {
            paragraph.Runs.RemoveAt(index);
        }
        else
        {
            run.Revision = RevisionKind.None;
            run.RevisionAuthor = null;
            run.RevisionDateXml = null;
        }

        return true;
    }

    // The other half of a move: same MoveRevisionId, a different Run instance, anywhere in the document
    // body (source and destination are usually in different paragraphs).
    private static (Paragraph Paragraph, Run Run)? FindMovePair(TextDocument document, Run self, int moveId)
    {
        foreach (var paragraph in EnumerateParagraphs(document))
        {
            foreach (var candidate in paragraph.Runs)
            {
                if (!ReferenceEquals(candidate, self) && candidate.MoveRevisionId == moveId)
                    return (paragraph, candidate);
            }
        }

        return null;
    }

    // Every paragraph reachable anywhere TrackChanges.HasRevisions/AcceptAll/RejectAll look: the document
    // body (top-level paragraphs and those nested in table cells, including tables nested inside table
    // cells, to any depth, plus the text-box content of any Run.Shape a run carries), every header/footer
    // slot of every section, and every footnote/endnote. Before
    // this, RevisionList only walked the body, so a tracked change living in a header/footer/footnote/
    // endnote produced an empty Reviewing Pane and no per-item Accept/Reject even though
    // TrackChanges.HasRevisions/AcceptAll/RejectAll (TrackChanges.cs's own Resolve) already reached it.
    private static IEnumerable<Paragraph> EnumerateParagraphs(TextDocument document) =>
        TextDocumentStoryTraversal.EnumerateParagraphs(
            document,
            TextDocumentStorySubset.All,
            TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes
            | TextDocumentStoryTraversalOptions.IncludeNestedTables
            | TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs);

    // Resolve a paragraph-mark revision (Paragraph.MarkRevision) in isolation, leaving every other
    // revision untouched -- the mark-revision counterpart to ResolveInsertionOrDeletion above. Mirrors
    // TrackChanges.ResolveBlockList/ResolveParagraphContainer's own paragraph-mark handling: an accepted
    // deletion (or rejected insertion) of the mark merges this paragraph's runs into the following
    // paragraph in the SAME container (or, if there is no following paragraph and this one is empty and
    // unanchored, drops it outright); otherwise the mark is simply cleared. Unlike TrackChanges' bulk
    // Resolve, only the ONE target paragraph is touched -- every other paragraph's mark (and every run
    // revision anywhere) is left exactly as it was.
    private static bool ResolveMarkRevision(TextDocument document, Paragraph target, bool accept, bool apply)
    {
        if (target.MarkRevision == RevisionKind.None)
            return false;

        if (TryResolveMarkInBlockList(document.Blocks, target, accept, apply))
            return true;

        foreach (var section in document.Sections)
        {
            var headersFooters = section.HeadersFooters;
            if (TryResolveMarkInHeaderFooter(headersFooters.Header, target, accept, apply)) return true;
            if (TryResolveMarkInHeaderFooter(headersFooters.Footer, target, accept, apply)) return true;
            if (TryResolveMarkInHeaderFooter(headersFooters.EvenHeader, target, accept, apply)) return true;
            if (TryResolveMarkInHeaderFooter(headersFooters.EvenFooter, target, accept, apply)) return true;
            if (TryResolveMarkInHeaderFooter(headersFooters.FirstHeader, target, accept, apply)) return true;
            if (TryResolveMarkInHeaderFooter(headersFooters.FirstFooter, target, accept, apply)) return true;
        }

        foreach (var footnote in document.Footnotes.Values)
            if (TryResolveMarkInOrderedNote(footnote.OrderedStory, target, accept, apply)
                || !footnote.HasOrderedBlocks && TryResolveMarkInParagraphList(footnote.Content, target, accept, apply))
                return true;
        foreach (var endnote in document.Endnotes.Values)
            if (TryResolveMarkInOrderedNote(endnote.OrderedStory, target, accept, apply)
                || !endnote.HasOrderedBlocks && TryResolveMarkInParagraphList(endnote.Content, target, accept, apply))
                return true;

        return false;
    }

    private static bool TryResolveMarkInOrderedNote(NoteOrderedStory? story, Paragraph target, bool accept, bool apply)
    {
        if (story is null) return false;
        story.EnsureValidStructure();
        var resolved = TryResolveMarkInHeaderFooter(story.Storage, target, accept, apply);
        if (resolved && apply) story.RefreshRevisionAliases();
        return resolved;
    }

    private static bool TryResolveMarkInHeaderFooter(HeaderFooter? headerFooter, Paragraph target, bool accept, bool apply)
    {
        if (headerFooter is null) return false;
        if (!headerFooter.HasOrderedBlocks) return TryResolveMarkInParagraphList(headerFooter.Paragraphs, target, accept, apply);
        headerFooter.EnsureValidStructure();
        if (TrackChanges.ResolveOrderedHeaderFooterMark(headerFooter, target, accept, apply)) return true;
        foreach (var paragraph in headerFooter.Paragraphs)
            if (TryResolveMarkInShapes(paragraph, target, accept, apply)) return true;
        return false;
    }

    // Top-level body block list: a paragraph may merge into a following paragraph in the SAME list, but
    // only when that next block is itself a paragraph (a pilcrow cannot merge text into a table). Tables
    // (including nested tables and any cell's text-box shapes) are searched recursively for the target.
    private static bool TryResolveMarkInBlockList(IList<Block> blocks, Paragraph target, bool accept, bool apply)
    {
        for (var index = 0; index < blocks.Count; index++)
        {
            switch (blocks[index])
            {
                case Paragraph paragraph when ReferenceEquals(paragraph, target):
                    return ResolveMarkAtBlockIndex(blocks, index, accept, apply);
                case Paragraph paragraph when TryResolveMarkInShapes(paragraph, target, accept, apply):
                    return true;
                case Table table when TryResolveMarkInTable(table, target, accept, apply):
                    return true;
            }
        }

        return false;
    }

    private static bool ResolveMarkAtBlockIndex(IList<Block> blocks, int index, bool accept, bool apply)
    {
        var paragraph = (Paragraph)blocks[index];
        var dropKind = accept ? RevisionKind.Deleted : RevisionKind.Inserted;
        if (paragraph.MarkRevision == dropKind)
        {
            if (index + 1 < blocks.Count && blocks[index + 1] is Paragraph next)
            {
                if (!ParagraphMarkResolution.CanMerge(paragraph, next)) return false;
                if (!apply) return true;
                ParagraphMarkResolution.MergeContent(paragraph, next);
                blocks.RemoveAt(index);
                return true;
            }

            if (IsEmptyUnanchoredParagraph(paragraph) && blocks.Count > 1)
            {
                if (!apply) return true;
                blocks.RemoveAt(index);
                return true;
            }
        }

        if (!apply) return true;
        ClearMarkRevision(paragraph);
        return true;
    }

    private static bool TryResolveMarkInTable(Table table, Paragraph target, bool accept, bool apply)
    {
        foreach (var row in table.Rows)
        {
            foreach (var cell in row.Cells)
            {
                if (TryResolveMarkInParagraphList(cell.Paragraphs, target, accept, apply, cell))
                    return true;
                foreach (var nested in cell.NestedTables)
                    if (TryResolveMarkInTable(nested, target, accept, apply))
                        return true;
            }
        }

        return false;
    }

    // A self-contained paragraph list (a table cell's paragraphs, a header/footer slot, or a
    // footnote's/endnote's content) resolved the same way as the top-level body: the next paragraph in
    // the SAME list must also pass its actual cell's authored child-table boundaries.
    private static bool TryResolveMarkInParagraphList(IList<Paragraph> paragraphs, Paragraph target, bool accept, bool apply, TableCell? ownerCell = null)
    {
        for (var index = 0; index < paragraphs.Count; index++)
        {
            var paragraph = paragraphs[index];
            if (ReferenceEquals(paragraph, target))
            {
                return ResolveMarkAtParagraphIndex(paragraphs, index, accept, apply, ownerCell);
            }

            if (TryResolveMarkInShapes(paragraph, target, accept, apply))
                return true;
        }

        return false;
    }

    private static bool ResolveMarkAtParagraphIndex(IList<Paragraph> paragraphs, int index, bool accept, bool apply, TableCell? ownerCell)
    {
        var paragraph = paragraphs[index];
        var dropKind = accept ? RevisionKind.Deleted : RevisionKind.Inserted;
        if (paragraph.MarkRevision == dropKind)
        {
            if (index + 1 < paragraphs.Count)
            {
                if (!ParagraphMarkResolution.CanMerge(paragraphs, index, ownerCell)) return false;
                if (!apply) return true;
                _ = ParagraphMarkResolution.CanSplice(paragraphs, index, 2, 1, ownerCell, out var offsets);
                ParagraphMarkResolution.MergeContent(paragraph, paragraphs[index + 1]);
                paragraphs.RemoveAt(index); ParagraphMarkResolution.PublishOffsets(ownerCell, offsets);
                return true;
            }
            if (IsEmptyUnanchoredParagraph(paragraph) && paragraphs.Count > 1)
            {
                if (!ParagraphMarkResolution.CanSplice(paragraphs, index, 1, 0, ownerCell, out var offsets)) return false;
                if (!apply) return true;
                paragraphs.RemoveAt(index); ParagraphMarkResolution.PublishOffsets(ownerCell, offsets);
                return true;
            }
        }
        if (!apply) return true;
        ClearMarkRevision(paragraph);
        return true;
    }

    private static bool TryResolveMarkInShapes(Paragraph host, Paragraph target, bool accept, bool apply)
    {
        foreach (var run in host.Runs)
        {
            if (run.Shape is { } shape && TryResolveMarkInParagraphList(shape.TextParagraphs, target, accept, apply))
                return true;
        }

        return false;
    }

    // A paragraph whose dropped mark can safely take the whole paragraph with it: no surviving run
    // content and no bookmark anchored on it (mirrors TrackChanges.IsEmptyUnanchoredParagraph).
    private static bool IsEmptyUnanchoredParagraph(Paragraph paragraph) =>
        ParagraphMarkResolution.IsEmptyUnanchored(paragraph);

    private static void ClearMarkRevision(Paragraph paragraph)
    {
        paragraph.MarkRevision = RevisionKind.None;
        paragraph.MarkRevisionAuthor = null;
        paragraph.MarkRevisionDateXml = null;
    }
}
