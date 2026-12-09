namespace FreeW.Core.Model;

/// <summary>
/// Pure, unit-testable operations over tracked changes (revisions) carried on <see cref="Run.Revision"/>,
/// <see cref="TableRow.RowRevision"/> and <see cref="Paragraph.MarkRevision"/>.
/// Accept turns insertions into ordinary content and drops deletions; Reject does the inverse (drops
/// insertions, restores deletions to ordinary content). Both walk every paragraph and table row in the
/// document body (including paragraphs nested in table cells, and tables nested inside table cells to
/// any depth), plus the text-box content of any <see cref="Run.Shape"/> a run carries (recursively, for a
/// shape nested inside another shape's text box), and clear the revision marks they resolve.
/// The document is mutated in place; nothing here touches the editor or docx layers.
/// </summary>
public static class TrackChanges
{
    /// <summary>
    /// True when any run, paragraph, or table row anywhere in the document body carries a tracked-change
    /// mark — an insertion or deletion (<see cref="Run.Revision"/>, <see cref="TableRow.RowRevision"/>,
    /// <see cref="Paragraph.MarkRevision"/>), a tracked run-formatting change
    /// (<see cref="Run.FormatRevision"/>), or a tracked paragraph-formatting change
    /// (<see cref="Paragraph.ParagraphFormatRevision"/>).
    /// </summary>
    public static bool HasRevisions(TextDocument document)
    {
        if (BlocksHaveRevisions(document.Blocks))
            return true;

        foreach (var section in document.Sections)
        {
            var headersFooters = section.HeadersFooters;
            if (HeaderFooterHasRevisions(headersFooters.Header) ||
                HeaderFooterHasRevisions(headersFooters.Footer) ||
                HeaderFooterHasRevisions(headersFooters.EvenHeader) ||
                HeaderFooterHasRevisions(headersFooters.EvenFooter) ||
                HeaderFooterHasRevisions(headersFooters.FirstHeader) ||
                HeaderFooterHasRevisions(headersFooters.FirstFooter))
            {
                return true;
            }
        }

        if (document.Footnotes.Values.Any(footnote => footnote.OrderedStory is { } story ? HeaderFooterHasRevisions(story.Storage) : footnote.Content.Any(ParagraphHasRevisions)))
            return true;
        if (document.Endnotes.Values.Any(endnote => endnote.OrderedStory is { } story ? HeaderFooterHasRevisions(story.Storage) : endnote.Content.Any(ParagraphHasRevisions)))
            return true;

        return RevisionList.GroupedPropertiesOwners(document).Count != 0 || RevisionList.HasGroupedRunOrMarkRevision(document);
    }

    private static bool HeaderFooterHasRevisions(HeaderFooter? headerFooter) =>
        headerFooter is not null &&
        (headerFooter.HasOrderedBlocks ? BlocksHaveRevisions(headerFooter.OrderedBlocks!)
            : headerFooter.Paragraphs.Any(ParagraphHasRevisions) || (headerFooter.Table is { } table && TableHasRevisions(table)));

    /// <summary>
    /// Accept every tracked change: inserted runs/rows/paragraph marks become ordinary content (their
    /// revision mark cleared) and deleted runs/rows/paragraph marks are removed entirely (a deleted row
    /// disappears; a deleted paragraph mark merges this paragraph into the following one). The document
    /// is mutated in place.
    /// </summary>
    public static void AcceptAll(TextDocument document) => Resolve(document, accept: true);

    /// <summary>
    /// Reject every tracked change: inserted runs/rows/paragraph marks are removed entirely (an inserted
    /// row disappears; an inserted paragraph mark's split is undone, merging this paragraph into the
    /// following one) and deleted runs/rows/paragraph marks are restored to ordinary content (their
    /// revision mark cleared). The document is mutated in place.
    /// </summary>
    public static void RejectAll(TextDocument document) => Resolve(document, accept: false);

    // Pure availability for the public history coordinator. HasRevisions also sees refused marks;
    // those must not create an empty undo entry or invalidate an existing redo.
    internal static bool HasResolvableRevisions(TextDocument document, bool accept)
    {
        HeaderFooter.ValidateOrderedDocumentOwnership(document);
        var drop = accept ? RevisionKind.Deleted : RevisionKind.Inserted;
        ValidateTableControlResolution(document, drop);
        if (BlockChanges(document.Blocks)) return true;
        foreach (var section in document.Sections)
        foreach (var story in new[] { section.HeadersFooters.Header, section.HeadersFooters.Footer,
            section.HeadersFooters.EvenHeader, section.HeadersFooters.EvenFooter,
            section.HeadersFooters.FirstHeader, section.HeadersFooters.FirstFooter }.OfType<HeaderFooter>())
        {
            if (story.HasOrderedBlocks ? OrderedChanges(story, story.OrderedBlocks!)
                : story.Table is { } table ? TableChanges(table) : ParagraphChanges(story.Paragraphs, null)) return true;
        }
        return document.Footnotes.Values.Any(note => note.OrderedStory is { } story
                ? OrderedChanges(story.Storage, story.OrderedBlocks) : ParagraphChanges(note.Content, null))
            || document.Endnotes.Values.Any(note => note.OrderedStory is { } story
                ? OrderedChanges(story.Storage, story.OrderedBlocks) : ParagraphChanges(note.Content, null))
            || RevisionList.GroupedPropertiesOwners(document).Count != 0
            || RevisionList.GroupedRevisionShapes(document, drop).Any(shape => ParagraphChanges(shape.TextParagraphs, null, directShapes: false));

        bool OwnParagraph(Paragraph paragraph, bool directShapes = true) => paragraph.MarkRevision != RevisionKind.None
            || paragraph.ParagraphFormatRevision is not null || paragraph.Runs.Any(run => run.Revision != RevisionKind.None
                || run.FormatRevision is not null || directShapes && run.Shape is { } shape && ParagraphChanges(shape.TextParagraphs, null));
        bool BlockChanges(IList<Block> blocks)
        {
            for (var index = 0; index < blocks.Count; index++)
                if (blocks[index] is Paragraph paragraph)
                {
                    if (paragraph.MarkRevision == drop && index + 1 < blocks.Count && blocks[index + 1] is Paragraph next
                        && !ParagraphMarkResolution.CanMerge(paragraph, next)) continue;
                    if (OwnParagraph(paragraph)) return true;
                }
                else if (blocks[index] is Table table && TableChanges(table)) return true;
            return false;
        }
        bool ParagraphChanges(IList<Paragraph> paragraphs, TableCell? cell, bool directShapes = true)
        {
            for (var index = 0; index < paragraphs.Count; index++)
            {
                var paragraph = paragraphs[index];
                if (!CanResolveContainerMark(paragraphs, index, cell, drop)) continue;
                if (OwnParagraph(paragraph, directShapes)) return true;
            }
            return false;
        }
        bool TableChanges(Table table) => table.Rows.Any(row => row.RowRevision != RevisionKind.None
            || row.Cells.Any(cell => ParagraphChanges(cell.Paragraphs, cell) || cell.NestedTables.Any(TableChanges)));
        bool OrderedChanges(HeaderFooter story, IReadOnlyList<Block> blocks) => blocks.Any(block => block switch
        {
            Paragraph paragraph => OwnParagraph(paragraph),
            Table table => table.Rows.Any(row => row.RowRevision != RevisionKind.None || row.Cells.Any(cell =>
                OrderedChanges(story, story.GetContainerBlocks(story.ResolveCellContainer(cell))))),
            _ => false,
        });
    }

    // --- HasRevisions detection ---

    private static bool BlocksHaveRevisions(IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
        {
            if (block is Paragraph paragraph && ParagraphHasRevisions(paragraph))
                return true;
            if (block is Table table && TableHasRevisions(table))
                return true;
        }
        return false;
    }

    private static bool ParagraphHasRevisions(Paragraph paragraph) =>
        paragraph.ParagraphFormatRevision is not null ||
        paragraph.MarkRevision != RevisionKind.None ||
        paragraph.Runs.Any(r =>
            r.Revision != RevisionKind.None ||
            r.FormatRevision is not null ||
            (r.Shape is { } shape && shape.TextParagraphs.Any(ParagraphHasRevisions)));

    private static bool TableHasRevisions(Table table) =>
        table.Rows.Any(row =>
            row.RowRevision != RevisionKind.None ||
            row.Cells.Any(cell =>
                cell.Paragraphs.Any(ParagraphHasRevisions) ||
                cell.NestedTables.Any(TableHasRevisions)));

    // --- Accept/Reject resolution ---

    // Resolves the document body plus every header/footer slot of every section, every footnote and
    // every endnote — anywhere DocxReader can attach a Run.Revision/Paragraph.MarkRevision/
    // TableRow.RowRevision mark. Headers/footers and footnotes/endnotes are parsed through the same
    // ReadParagraph path as the body (DocxReader), so a tracked change can land in any of them; before
    // this, Accept All / Reject All (and Document Inspector's "Remove Revisions", which is this same
    // AcceptAll) silently left those revisions in the saved document while reporting "no revisions".
    internal static int Resolve(TextDocument document, bool accept)
    {
        HeaderFooter.ValidateOrderedDocumentOwnership(document);
        ValidateTableControlResolution(document, accept ? RevisionKind.Deleted : RevisionKind.Inserted);
        // Grouped properties and run/mark containers use their separately admitted physical owners;
        // the legacy direct-story walk below retains its established order and scope.
        var groupedProperties = RevisionList.GroupedPropertiesOwners(document);
        var resolved = 0;
        foreach (var owner in groupedProperties)
            if (ResolveParagraphProperties(owner.Paragraph, accept)) resolved++;
        foreach (var shape in RevisionList.GroupedRevisionShapes(document, accept ? RevisionKind.Deleted : RevisionKind.Inserted))
            resolved += ResolveParagraphContainer(shape.TextParagraphs, accept, resolveDirectShapes: false);
        resolved += ResolveBlockList(document.Blocks, accept);
        var orderedStories = new HashSet<HeaderFooter>(ReferenceEqualityComparer.Instance);

        foreach (var section in document.Sections)
        {
            var headersFooters = section.HeadersFooters;
            ResolveStory(headersFooters.Header);
            ResolveStory(headersFooters.Footer);
            ResolveStory(headersFooters.EvenHeader);
            ResolveStory(headersFooters.EvenFooter);
            ResolveStory(headersFooters.FirstHeader);
            ResolveStory(headersFooters.FirstFooter);
        }

        foreach (var footnote in document.Footnotes.Values)
            resolved += ResolveNote(footnote.OrderedStory, footnote.Content);
        foreach (var endnote in document.Endnotes.Values)
            resolved += ResolveNote(endnote.OrderedStory, endnote.Content);

        return resolved;

        int ResolveNote(NoteOrderedStory? story, List<Paragraph> content)
        {
            if (story is null) return ResolveParagraphContainer(content, accept);
            story.EnsureValidStructure();
            var count = ResolveHeaderFooter(story.Storage, accept);
            story.RefreshRevisionAliases();
            return count;
        }

        void ResolveStory(HeaderFooter? story)
        {
            if (story is not null && story.HasOrderedBlocks && !orderedStories.Add(story)) return;
            resolved += ResolveHeaderFooter(story, accept);
        }
    }

    // Validate every structural group before resolving even the first body run. A partially revised
    // row group has no lossless implicit split/unwrap policy; callers must resolve it as a whole group.
    private static void ValidateTableControlResolution(TextDocument document, RevisionKind drop)
    {
        var owners = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var work = new Stack<object>(document.Blocks);
        foreach (var section in document.Sections)
            foreach (var story in new[] { section.HeadersFooters.Header, section.HeadersFooters.Footer,
                section.HeadersFooters.EvenHeader, section.HeadersFooters.EvenFooter,
                section.HeadersFooters.FirstHeader, section.HeadersFooters.FirstFooter }.OfType<HeaderFooter>())
                if (story.HasOrderedBlocks) foreach (var block in story.OrderedBlocks!) work.Push(block);
                else if (story.Table is { } table) work.Push(table);
                else foreach (var paragraph in story.Paragraphs) work.Push(paragraph);
        foreach (var note in document.Footnotes.Values)
            if (note.OrderedStory is { } story) foreach (var block in story.OrderedBlocks) work.Push(block);
            else foreach (var paragraph in note.Content) work.Push(paragraph);
        foreach (var note in document.Endnotes.Values)
            if (note.OrderedStory is { } story) foreach (var block in story.OrderedBlocks) work.Push(block);
            else foreach (var paragraph in note.Content) work.Push(paragraph);
        while (work.TryPop(out var node))
        {
            if (!visited.Add(node)) continue;
            if (node is Paragraph paragraph)
            {
                foreach (var run in paragraph.Runs)
                    if (run.Shape is { } shape) foreach (var child in shape.TextParagraphs) work.Push(child);
            }
            else if (node is Table table)
            {
                TableContentControlGroups.Validate(table.Rows, row => row.RowContentControl, table, owners, "table/rows");
                for (var index = 0; index < table.Rows.Count; index++)
                {
                    var row = table.Rows[index];
                    if (row.RowRevision == drop)
                    {
                        var start = index;
                        while (index + 1 < table.Rows.Count && table.Rows[index + 1].RowRevision == drop) index++;
                        TableContentControlGroups.ValidateRange(table.Rows, item => item.RowContentControl, start, index - start + 1, table);
                    }
                }
                foreach (var row in table.Rows)
                {
                    TableContentControlGroups.Validate(row.Cells, cell => cell.CellContentControl, row, owners, "table/row/cells");
                    // A removed ancestor owns the entire detached subtree; no inner resolution runs.
                    if (row.RowRevision == drop) continue;
                    foreach (var cell in row.Cells)
                    {
                        foreach (var child in cell.Paragraphs) work.Push(child);
                        foreach (var child in cell.NestedTables) work.Push(child);
                    }
                }
            }
        }
    }

    // Resolves one header/footer slot. Most headers/footers are plain paragraph content
    // (HeaderFooter.Table is null), resolved exactly like a table cell's paragraph list. A minority carry
    // a preserved side-by-side layout table (HeaderFooter.Table set), whose cells hold the SAME Paragraph
    // instances flattened into HeaderFooter.Paragraphs (see HeaderFooterTableParagraphMap) — resolving the
    // table (which may merge/drop paragraphs within a cell, or drop a whole row) and then re-flattening
    // Paragraphs from it keeps that "same instances, same order" invariant intact for every other
    // header/footer editing command that relies on it.
    private static int ResolveHeaderFooter(HeaderFooter? headerFooter, bool accept)
    {
        if (headerFooter is null)
            return 0;

        if (headerFooter.HasOrderedBlocks)
        {
            return ResolveOrderedBlocks(headerFooter, headerFooter.OrderedBlocks!, accept);
        }
        if (headerFooter.Table is { } table)
        {
            var resolved = ResolveTable(table, accept, accept ? RevisionKind.Deleted : RevisionKind.Inserted);
            headerFooter.Paragraphs.Clear();
            foreach (var row in table.Rows)
                foreach (var cell in row.Cells)
                    headerFooter.Paragraphs.AddRange(cell.Paragraphs);
            return resolved;
        }

        return ResolveParagraphContainer(headerFooter.Paragraphs, accept);
    }

    // Ordered stories resolve actual block/cell owners. Flat Paragraphs is an alias projection,
    // never a mutable paragraph container; a nested table or wrapper boundary blocks a mark join.
    private static int ResolveOrderedBlocks(HeaderFooter story, IReadOnlyList<Block> blocks, bool accept)
    {
        var drop = accept ? RevisionKind.Deleted : RevisionKind.Inserted;
        var resolved = 0;
        foreach (var block in blocks.ToArray())
        {
            if (block is Paragraph paragraph)
            {
                if (!story.Paragraphs.Contains(paragraph)) continue;
                resolved += ResolveRunsAndFormat(paragraph, accept, drop);
                if (paragraph.MarkRevision != RevisionKind.None && ResolveOrderedHeaderFooterMark(story, paragraph, accept)) resolved++;
            }
            else if (block is Table table)
            {
                for (var index = table.Rows.Count - 1; index >= 0; index--)
                {
                    var row = table.Rows[index];
                    if (row.RowRevision == drop)
                    {
                        var end = index + 1;
                        while (index > 0 && table.Rows[index - 1].RowRevision == drop) index--;
                        story.PrepareRowsSplice(story.ResolveTable(table), index, end - index, Array.Empty<TableRow>()).Apply();
                        resolved++;
                        continue;
                    }
                    if (row.RowRevision != RevisionKind.None)
                    {
                        row.RowRevision = RevisionKind.None; row.RowRevisionAuthor = null; row.RowRevisionDateXml = null;
                        resolved++;
                    }
                    foreach (var cell in row.Cells.ToArray())
                        resolved += ResolveOrderedBlocks(story, story.GetContainerBlocks(story.ResolveCellContainer(cell)), accept);
                }
            }
        }
        return resolved;
    }

    internal static bool ResolveOrderedHeaderFooterMark(HeaderFooter story, Paragraph paragraph, bool accept, bool apply = true)
    {
        var index = story.Paragraphs.IndexOf(paragraph);
        if (index < 0 || paragraph.MarkRevision == RevisionKind.None) return false;
        var address = story.ResolveParagraph(index);
        var blocks = story.GetContainerBlocks(address.Container);
        var blockIndex = HeaderFooterStoryStructure.IndexOfReference(blocks, (Block)paragraph);
        if (paragraph.MarkRevision == (accept ? RevisionKind.Deleted : RevisionKind.Inserted))
        {
            // Ordered stories historically resolve a mark at a table/wrapper barrier by clearing
            // it in place. Only the join requires adjacent compatible canonical paragraph owners.
            if (story.CanSpliceParagraphs(index, 2)
                && blocks[blockIndex + 1] is Paragraph next
                && ParagraphMarkResolution.CanMerge(paragraph, next))
            {
                if (!apply) return true;
                story.PrepareParagraphSplice(address, 1, Array.Empty<Paragraph>()).Apply();
                ParagraphMarkResolution.MergeContent(paragraph, next);
                return true;
            }
            // Keep the final cell paragraph even when a preceding table is the only other block.
            if (IsEmptyUnanchoredParagraph(paragraph) && blocks.Count > 1
                && (address.Container.Cell is null || blockIndex < blocks.Count - 1))
            {
                if (!apply) return true;
                story.PrepareParagraphSplice(address, 1, Array.Empty<Paragraph>()).Apply();
                return true;
            }
        }
        if (!apply) return true;
        ClearMarkRevision(paragraph);
        return true;
    }

    // Walk a body's block list (top-level document blocks). Tables are resolved row-by-row (rows may be
    // removed); paragraphs are resolved for their runs/formatting and their paragraph-mark revision. A
    // paragraph whose mark revision resolves to "removed" (an accepted deletion or a rejected insertion)
    // merges into the following paragraph in the SAME list, if one exists — mirroring how deleting a
    // pilcrow in Word joins two paragraphs into one, taking the surviving (next) paragraph's formatting.
    //
    // When there is no following paragraph to merge into (the paragraph is the last block, or the next
    // block is a table — a pilcrow cannot merge text into a table cell), the drop still has to be
    // *decided*, not silently discarded: an empty paragraph (no runs left after ResolveRunsAndFormat, and
    // no bookmark anchored on it) was purely a separator, so dropping its mark removes the whole paragraph
    // outright — exactly what merging into an (absent) next paragraph would have done to it. A paragraph
    // that still carries visible text or a bookmark cannot be silently discarded, so it keeps its (now
    // resolved) mark cleared and stays in place — the safe, non-destructive fallback.
    private static int ResolveBlockList(IList<Block> blocks, bool accept)
    {
        var dropKind = accept ? RevisionKind.Deleted : RevisionKind.Inserted;
        var resolved = 0;
        var index = 0;
        while (index < blocks.Count)
        {
            switch (blocks[index])
            {
                case Paragraph paragraph:
                    if (paragraph.MarkRevision == dropKind && index + 1 < blocks.Count
                        && blocks[index + 1] is Paragraph candidate && !ParagraphMarkResolution.CanMerge(paragraph, candidate))
                    { index++; break; }
                    resolved += ResolveRunsAndFormat(paragraph, accept, dropKind);

                    if (paragraph.MarkRevision == RevisionKind.None)
                    {
                        index++;
                        break;
                    }

                    if (paragraph.MarkRevision == dropKind)
                    {
                        if (index + 1 < blocks.Count && blocks[index + 1] is Paragraph nextParagraph)
                        {
                            ParagraphMarkResolution.MergeContent(paragraph, nextParagraph);
                            blocks.RemoveAt(index); resolved++;
                            // blocks[index] is now the merged (former next) paragraph — re-visit it so
                            // its own runs/format/mark revision are resolved too.
                            break;
                        }

                        if (IsEmptyUnanchoredParagraph(paragraph) && blocks.Count > 1)
                        {
                            blocks.RemoveAt(index); resolved++;
                            break;
                        }
                    }

                    ClearMarkRevision(paragraph); resolved++;
                    index++;
                    break;

                case Table table:
                    resolved += ResolveTable(table, accept, dropKind);
                    index++;
                    break;

                default:
                    index++;
                    break;
            }
        }
        return resolved;
    }

    // A paragraph whose dropped mark can safely take the whole paragraph with it: no surviving run
    // content and no bookmark anchored on it (removing the paragraph would otherwise silently delete the
    // bookmark — the paragraph-mark resolution here must not widen into destroying that).
    private static bool IsEmptyUnanchoredParagraph(Paragraph paragraph) =>
        ParagraphMarkResolution.IsEmptyUnanchored(paragraph);

    // Resolve every row of a table: a row whose RowRevision resolves to "removed" (an accepted deletion
    // or a rejected insertion) is dropped entirely; a kept row has its revision mark cleared and its
    // cells' paragraphs resolved. Any table nested inside a cell (to any depth) is resolved the same way,
    // recursively — a tracked change inside a nested table must not survive Accept/Reject All.
    private static int ResolveTable(Table table, bool accept, RevisionKind dropKind)
    {
        var resolved = 0;
        for (var i = table.Rows.Count - 1; i >= 0; i--)
        {
            var row = table.Rows[i];
            if (row.RowRevision != RevisionKind.None)
            {
                if (row.RowRevision == dropKind)
                {
                    table.Rows.RemoveAt(i); resolved++;
                    continue;
                }
                row.RowRevision = RevisionKind.None;
                row.RowRevisionAuthor = null;
                row.RowRevisionDateXml = null; resolved++;
            }

            foreach (var cell in row.Cells)
            {
                resolved += ResolveParagraphContainer(cell.Paragraphs, accept, cell);
                foreach (var nestedTable in cell.NestedTables)
                    resolved += ResolveTable(nestedTable, accept, dropKind);
            }
        }
        return resolved;
    }

    // Resolve a self-contained paragraph list (a table cell's paragraphs) the same way as the top-level
    // body: runs/formatting per paragraph, plus paragraph-mark merges within the same cell. When the
    // paragraph is the cell's last one (nothing to merge into), an empty/unanchored paragraph is dropped
    // outright — unless it is the cell's only remaining paragraph, since every table cell must keep at
    // least one (see ResolveBlockList for the full rationale, shared with the top-level body walk).
    private static bool CanResolveContainerMark(IList<Paragraph> paragraphs, int index, TableCell? ownerCell, RevisionKind drop)
    {
        var paragraph = paragraphs[index];
        if (paragraph.MarkRevision != drop) return true;
        if (index + 1 < paragraphs.Count) return ParagraphMarkResolution.CanMerge(paragraphs, index, ownerCell);
        var willBeEmpty = paragraph.BookmarkNames.Count == 0 && paragraph.BookmarkBoundaries.Count == 0
            && paragraph.Runs.All(run => run.Revision == drop);
        return !willBeEmpty || paragraphs.Count <= 1
            || ParagraphMarkResolution.CanSplice(paragraphs, index, 1, 0, ownerCell, out _);
    }

    private static int ResolveParagraphContainer(IList<Paragraph> paragraphs, bool accept, TableCell? ownerCell = null, bool resolveDirectShapes = true)
    {
        var dropKind = accept ? RevisionKind.Deleted : RevisionKind.Inserted;
        var resolved = 0;
        var index = 0;
        while (index < paragraphs.Count)
        {
            var paragraph = paragraphs[index];
            // Validate the actual cell boundary before resolving even this paragraph's runs.
            // A refused mark remains pending; it is not an accepted no-op or a cleared mark.
            if (!CanResolveContainerMark(paragraphs, index, ownerCell, dropKind)) { index++; continue; }
            resolved += ResolveRunsAndFormat(paragraph, accept, dropKind, resolveDirectShapes);
            if (paragraph.MarkRevision == RevisionKind.None) { index++; continue; }
            if (paragraph.MarkRevision == dropKind)
            {
                if (index + 1 < paragraphs.Count)
                {
                    _ = ParagraphMarkResolution.CanSplice(paragraphs, index, 2, 1, ownerCell, out var offsets);
                    ParagraphMarkResolution.MergeContent(paragraph, paragraphs[index + 1]);
                    paragraphs.RemoveAt(index); ParagraphMarkResolution.PublishOffsets(ownerCell, offsets); resolved++;
                    continue;
                }
                if (IsEmptyUnanchoredParagraph(paragraph) && paragraphs.Count > 1)
                {
                    if (!ParagraphMarkResolution.CanSplice(paragraphs, index, 1, 0, ownerCell, out var offsets)) { index++; continue; }
                    paragraphs.RemoveAt(index); ParagraphMarkResolution.PublishOffsets(ownerCell, offsets); resolved++;
                    continue;
                }
            }
            ClearMarkRevision(paragraph); resolved++; index++;
        }
        return resolved;
    }

    private static void ClearMarkRevision(Paragraph paragraph)
    {
        paragraph.MarkRevision = RevisionKind.None;
        paragraph.MarkRevisionAuthor = null;
        paragraph.MarkRevisionDateXml = null;
    }

    // Resolves only pPr metadata. Selective review and bulk review share the same prior-style policy.
    internal static bool ResolveParagraphProperties(Paragraph paragraph, bool accept)
    {
        if (paragraph.ParagraphFormatRevision is not { } revision) return false;
        if (!accept)
        {
            paragraph.Formatting = revision.PreviousParagraphFormatting;
            if (revision.PreviousStyle is { } previousStyle) paragraph.StyleId = previousStyle.StyleId;
        }
        paragraph.ParagraphFormatRevision = null;
        return true;
    }

    // Resolve all run-level and paragraph-formatting revision marks in one paragraph. On accept,
    // deletions are dropped and insertions kept; on reject, insertions are dropped and deletions kept. A
    // tracked formatting change (FormatRevision on runs, ParagraphFormatRevision on the paragraph) is
    // resolved independently of any insert/delete mark: accept keeps the current formatting and clears
    // the mark; reject restores the previous formatting. Kept runs have their revision metadata cleared.
    private static int ResolveRunsAndFormat(Paragraph paragraph, bool accept, RevisionKind dropKind, bool resolveDirectShapes = true)
    {
        var resolved = 0;
        // Paragraph-level tracked formatting change (w:pPrChange): accept keeps current formatting,
        // reject restores the previous paragraph formatting captured in ParagraphFormatRevision.
        if (ResolveParagraphProperties(paragraph, accept)) resolved++;

        for (var i = paragraph.Runs.Count - 1; i >= 0; i--)
        {
            var run = paragraph.Runs[i];

            // Formatting change: on reject, restore the previous formatting; either way clear the mark.
            // A run dropped below (insertion rejected / deletion accepted) needs no formatting fix-up.
            if (run.FormatRevision is { } formatRevision)
            {
                if (!accept)
                {
                    run.Formatting = formatRevision.PreviousFormatting;
                    run.StyleId = formatRevision.PreviousStyleId;
                }
                run.FormatRevision = null; resolved++;
            }

            if (run.Revision == RevisionKind.None)
            {
                // The run itself carries no insert/delete mark, but it may still carry a text-box
                // (Run.Shape) whose own txbxContent paragraphs have independent tracked changes
                // (DocxReader parses w:txbxContent through the same ReadParagraph path as body text) —
                // resolve those recursively so Accept/Reject All reach revisions nested in shapes.
                if (resolveDirectShapes && run.Shape is { } unmarkedShape)
                {
                    var text = unmarkedShape.PlainText;
                    var changes = ResolveParagraphContainer(unmarkedShape.TextParagraphs, accept);
                    if (changes > 0 && unmarkedShape.PlainText != text) run.Text = unmarkedShape.PlainText;
                    resolved += changes;
                }
                continue;
            }
            if (run.Revision == dropKind)
            {
                ParagraphMarkResolution.RemoveRun(paragraph, i); resolved++;
            }
            else
            {
                run.Revision = RevisionKind.None;
                run.RevisionAuthor = null;
                run.RevisionDateXml = null;
                run.MoveRevisionId = null; resolved++;
                if (resolveDirectShapes && run.Shape is { } keptShape)
                {
                    var text = keptShape.PlainText;
                    var changes = ResolveParagraphContainer(keptShape.TextParagraphs, accept);
                    if (changes > 0 && keptShape.PlainText != text) run.Text = keptShape.PlainText;
                    resolved += changes;
                }
            }
        }
        return resolved;
    }
}
