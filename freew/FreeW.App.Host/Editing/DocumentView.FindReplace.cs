using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using WpfList = System.Windows.Documents.List;
using WpfParagraph = System.Windows.Documents.Paragraph;
using WpfRun = System.Windows.Documents.Run;
using WpfTable = System.Windows.Documents.Table;
using WpfTableCell = System.Windows.Documents.TableCell;

namespace FreeW.App.Host.Editing;

/// <summary>
/// The rendered body story projected for Find and Replace: the shared matcher's segmented haystack
/// (<see cref="Segments"/> / <see cref="Text"/>) plus the TextPointer range each stretch of it came
/// from, so a match span can be turned back into a selection.
/// </summary>
internal sealed class FindReplaceBodyProjection
{
    private readonly List<Entry> _entries = [];
    private readonly List<FindTextSegment> _segments = [];
    private readonly StringBuilder _text = new();
    private string? _cachedText;

    private readonly record struct Entry(int Offset, int Length, TextPointer Start, TextPointer End, bool IsText);

    public IReadOnlyList<FindTextSegment> Segments => _segments;

    public string Text => _cachedText ??= _text.ToString();

    public int Length => _text.Length;

    /// <summary>
    /// Whether each field is bracketed by <see cref="FindSpecialCodes.FieldStart"/> /
    /// <see cref="FindSpecialCodes.FieldEnd"/> (only when the search uses <c>^d</c>).
    /// </summary>
    public bool FieldMarks { get; init; }

    internal void AddText(WpfRun run, string text, RunFormatting formatting, string? styleId)
    {
        _entries.Add(new Entry(_text.Length, text.Length, run.ContentStart, run.ContentEnd, IsText: true));
        Append(new FindTextSegment(text, formatting, styleId));
    }

    internal void AddAtomic(
        string text,
        TextPointer start,
        TextPointer end,
        RunFormatting? formatting = null,
        string? styleId = null,
        bool structural = true)
    {
        _entries.Add(new Entry(_text.Length, text.Length, start, end, IsText: false));
        Append(new FindTextSegment(text, formatting ?? RunFormatting.Default, styleId, structural));
    }

    private void Append(FindTextSegment segment)
    {
        _segments.Add(segment);
        _text.Append(segment.Text);
        _cachedText = null;
    }

    /// <summary>The haystack offset of a document position (the first stretch at or after it).</summary>
    public int OffsetOf(TextPointer position)
    {
        foreach (var entry in _entries)
        {
            if (position.CompareTo(entry.Start) <= 0)
                return entry.Offset;
            if (position.CompareTo(entry.End) >= 0)
                continue;

            return entry.IsText
                ? entry.Offset + Math.Clamp(entry.Start.GetOffsetToPosition(position), 0, entry.Length)
                : entry.Offset + entry.Length;
        }

        return Length;
    }

    /// <summary>The document range covering haystack span [start, start + length).</summary>
    public bool TryGetRange(int start, int length, out TextPointer rangeStart, out TextPointer rangeEnd)
    {
        rangeStart = rangeEnd = null!;
        if (length <= 0 || start < 0 || start + length > Length)
            return false;

        var first = EntryContaining(start);
        var last = EntryContaining(start + length - 1);
        if (first is not { } firstEntry || last is not { } lastEntry)
            return false;

        var from = firstEntry.IsText
            ? firstEntry.Start.GetPositionAtOffset(start - firstEntry.Offset, LogicalDirection.Forward)
            : firstEntry.Start;
        var to = lastEntry.IsText
            ? lastEntry.Start.GetPositionAtOffset(start + length - lastEntry.Offset, LogicalDirection.Backward)
            : lastEntry.End;
        if (from is null || to is null)
            return false;

        rangeStart = from;
        rangeEnd = to;
        return true;
    }

    private Entry? EntryContaining(int offset)
    {
        var lo = 0;
        var hi = _entries.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            var entry = _entries[mid];
            if (offset < entry.Offset)
                hi = mid - 1;
            else if (offset >= entry.Offset + entry.Length)
                lo = mid + 1;
            else
                return entry;
        }

        return null;
    }
}

public sealed partial class DocumentView
{
    /// <summary>
    /// Projects the live body FlowDocument for Find and Replace. The search itself is shared
    /// (<see cref="FindReplaceDialogPlanner.FindAllInSegments"/>); only this traversal is native,
    /// because a match has to come back as TextPointers the selection can take.
    /// </summary>
    /// <remarks>
    /// A paragraph mark between two consecutive paragraphs of one flow is a matchable
    /// <see cref="FindSpecialCodes.ParagraphMark"/> (or a <see cref="FindSpecialCodes.SectionBreakMark"/>
    /// for the paragraph that ends a section); the last paragraph of a cell, or one followed by a
    /// table, ends in a <see cref="FindSpecialCodes.CellMark"/> that nothing matches. Tabs (rendered
    /// as tab-stop elements) and manual page/column breaks are single matchable characters, and so are
    /// footnote / endnote / comment reference marks and inline graphics (one structural character each,
    /// found by <c>^f ^e ^a ^g</c>); other inline objects (an equation) and tracked-deleted text are
    /// placeholders that no search matches, so a match can neither span nor rewrite them. A field is
    /// bracketed by field marks only when the search uses <c>^d</c>.
    /// </remarks>
    internal FindReplaceBodyProjection BuildFindReplaceProjection(bool includeFormatting, bool fieldMarks = false)
    {
        FindReplaceProjectionBuildCount++;
        var projection = new FindReplaceBodyProjection { FieldMarks = fieldMarks };
        WpfParagraph? pending = null;
        ProjectFindBlocks(Document.Blocks, projection, includeFormatting, ref pending);
        EndFindFlow(projection, ref pending);
        return projection;
    }

    /// <summary>
    /// How many times the body has been projected for Find and Replace. Projecting is a full walk of
    /// the rendered document, so Replace All must not do it per replacement; tests bound it here.
    /// </summary>
    internal int FindReplaceProjectionBuildCount { get; private set; }

    /// <summary>
    /// The current selection as a model body range, or null when it cannot be expressed as one (for
    /// example a selection inside a table cell).
    /// </summary>
    internal DocumentTextRange? FindReplaceSelectionRange() =>
        TryGetCurrentBodyTextRange(out var range) ? range : null;

    /// <summary>
    /// Where a rendered span lies in the model when it is text of one cell of a top-level table: the
    /// table block, row, grid column and paragraph(s) with plain-text offsets, ready for
    /// <see cref="FindReplaceBodyPlanner.PlanReplaceMatch"/>. Null for anything else (body text, a nested
    /// table, text across cells), which the caller edits on the surface as before. A cell whose paragraphs
    /// carry list numbering is located like any other: the numbering is a view-only marker run that
    /// <see cref="PlainOffsetInParagraph"/> does not count. The body must have been committed to the
    /// model first.
    /// </summary>
    /// <remarks>
    /// Why the remaining cases stay on the surface path. A nested table is rendered inside a read-only
    /// hosted editor, so the outer editor can never select its text (and the Find projection does not
    /// walk into it): Find Next cannot produce a location there, and Replace All reaches it through the
    /// model. A <see cref="WpfList"/> physically inside a cell is a surface-only structure that a commit
    /// does not carry back into the model, so its paragraphs have no model address.
    /// </remarks>
    internal FindReplaceMatch? TryLocateTableCellFindMatch(TextPointer start, TextPointer end)
    {
        if (start.Paragraph is not { } startParagraph
            || end.Paragraph is not { } endParagraph
            || startParagraph.Parent is not WpfTableCell cell
            || !ReferenceEquals(endParagraph.Parent, cell)
            || cell.Blocks.Any(block => block is WpfList)
            || cell.Parent is not System.Windows.Documents.TableRow wpfRow
            || wpfRow.Parent is not System.Windows.Documents.TableRowGroup group
            || group.Parent is not WpfTable wpfTable
            || wpfTable.Parent is not FlowDocument)
        {
            return null;
        }

        var location = TableLocationOf(cell);
        if (location.BlockIndex < 0
            || location.BlockIndex >= _model.Blocks.Count
            || _model.Blocks[location.BlockIndex] is not FreeW.Core.Model.Table table
            || TableEdits.AddressFromCellIndex(location.BlockIndex, location.RowIndex, location.ColumnIndex) is not { } address)
        {
            return null;
        }

        var paragraphs = cell.Blocks.OfType<WpfParagraph>().ToList();
        var first = paragraphs.IndexOf(startParagraph);
        var last = paragraphs.IndexOf(endParagraph);
        if (first < 0 || last < first)
            return null;

        // The rendered paragraphs must be the model cell's paragraphs one for one, and each must measure
        // exactly as its model text does; otherwise the offsets cannot be trusted and the caller edits on
        // the surface instead.
        var modelParagraphs = address.RowIndex < table.Rows.Count
            ? TableGridProjection.StartingAt(table.Rows[address.RowIndex], address.GridColumn)?.Cell.Paragraphs
            : null;
        if (modelParagraphs is null
            || modelParagraphs.Count != paragraphs.Count
            || PlainOffsetInParagraph(startParagraph, startParagraph.ContentEnd) != modelParagraphs[first].PlainText.Length
            || PlainOffsetInParagraph(endParagraph, endParagraph.ContentEnd) != modelParagraphs[last].PlainText.Length)
        {
            return null;
        }

        var startOffset = PlainOffsetInParagraph(startParagraph, start);
        var endOffset = PlainOffsetInParagraph(endParagraph, end);
        return new FindReplaceMatch(
            address.BlockIndex,
            startOffset,
            Math.Max(0, endOffset - startOffset),
            address.RowIndex,
            address.GridColumn,
            first,
            EndParagraphIndex: last > first ? last : null,
            EndOffset: last > first ? endOffset : null);
    }

    /// <summary>
    /// Where a rendered span lies in the model when it is body text (top-level paragraphs, list items
    /// included): the first paragraph's block index and plain-text offset, and, when the span runs on into
    /// later paragraphs, where it ends. A span with no text extent (a comment mark) comes back with length
    /// zero. Null for a table cell (see <see cref="TryLocateTableCellFindMatch"/>), a floater, or when a
    /// rendered paragraph does not measure as its model paragraph, so the caller never edits the model at
    /// offsets it cannot trust. The body must have been committed to the model first.
    /// </summary>
    internal FindReplaceMatch? TryLocateBodyFindMatch(TextPointer start, TextPointer end)
    {
        if (start.Paragraph is not { } startParagraph || end.Paragraph is not { } endParagraph)
            return null;

        var indexOf = new Dictionary<WpfParagraph, int>();
        var visibleIndex = 0;
        foreach (var block in Document.Blocks)
            NumberLeafBlocks(block, indexOf, ref visibleIndex);
        if (!indexOf.TryGetValue(startParagraph, out var startVisible)
            || !indexOf.TryGetValue(endParagraph, out var endVisible))
        {
            return null;
        }

        var startBlock = ModelIndexFromVisible(startVisible);
        var endBlock = ModelIndexFromVisible(endVisible);
        if (startBlock < 0
            || endBlock < startBlock
            || endBlock >= _model.Blocks.Count
            || _model.Blocks[startBlock] is not FreeW.Core.Model.Paragraph startModel
            || _model.Blocks[endBlock] is not FreeW.Core.Model.Paragraph endModel
            || PlainOffsetInParagraph(startParagraph, startParagraph.ContentEnd) != startModel.PlainText.Length
            || PlainOffsetInParagraph(endParagraph, endParagraph.ContentEnd) != endModel.PlainText.Length)
        {
            return null;
        }

        var startOffset = PlainOffsetInParagraph(startParagraph, start);
        var endOffset = PlainOffsetInParagraph(endParagraph, end);
        return endBlock == startBlock
            ? new FindReplaceMatch(startBlock, startOffset, Math.Max(0, endOffset - startOffset))
            : new FindReplaceMatch(startBlock, startOffset, 1, EndBlock: endBlock, EndOffset: endOffset);
    }

    /// <summary>An exact native upper bound for a canonical reverse match, without re-searching the body.</summary>
    internal TextPointer? FindReplaceCanonicalEnd(FindReplaceBodyPlanner.OrderedMatch match)
    {
        var block = match.Nested?.Block ?? match.Ordinary!.Value.Block;
        WpfParagraph? paragraph = null;
        if (match.Nested?.Path is { Count: 1 } path && _model.Blocks[block] is FreeW.Core.Model.Table root)
        {
            var step = path[0];
            var drawn = EnumerateRenderedTables(Document.Blocks).FirstOrDefault(table => table.Tag is WpfTableTag { SourceBlockIndex: var sourceIndex } && sourceIndex == block);
            if (drawn is null || step.Row < 0 || step.Row >= root.Rows.Count
                || step.Cell < 0 || step.Cell >= root.Rows[step.Row].Cells.Count) return null;
            var cell = root.Rows[step.Row].Cells[step.Cell]; var index = cell.Paragraphs.IndexOf(match.Last);
            var paragraphs = RenderedCellOf(drawn, root.Rows[step.Row], step.Row, step.Cell)?.Blocks.OfType<WpfParagraph>().ToArray();
            if (paragraphs is null || index < 0 || paragraphs.Length != cell.Paragraphs.Count) return null;
            paragraph = paragraphs[index];
        }
        else if (match.Ordinary is { IsInTableCell: true } ordinary && _model.Blocks[block] is FreeW.Core.Model.Table table)
        {
            var row = ordinary.TableRow!.Value; var column = ordinary.TableCol!.Value;
            if (row < 0 || row >= table.Rows.Count || TableGridProjection.StartingAt(table.Rows[row], column) is not { } cell) return null;
            var drawn = EnumerateRenderedTables(Document.Blocks).FirstOrDefault(item => item.Tag is WpfTableTag { SourceBlockIndex: var sourceIndex } && sourceIndex == block);
            if (drawn is null) return null;
            var paragraphs = RenderedCellOf(drawn, table.Rows[row], row, cell.CellIndex)?.Blocks.OfType<WpfParagraph>().ToArray();
            var index = cell.Cell.Paragraphs.IndexOf(match.Last);
            if (paragraphs is null || index < 0 || paragraphs.Length != cell.Cell.Paragraphs.Count) return null;
            paragraph = paragraphs[index];
        }
        else if (match.Ordinary is { } body)
        {
            var index = body.EndBlock ?? body.Block;
            if (index < 0 || index >= _model.Blocks.Count || !ReferenceEquals(_model.Blocks[index], match.Last)) return null;
            paragraph = LeafBlockAtModelIndex(index) as WpfParagraph;
        }
        if (paragraph is null) return null;
        // Textless marks share one raw offset. The match's recorded run ordinal disambiguates
        // them after projection; a raw-text pointer cannot itself represent that atomic side.
        if (match.FirstMarkRun >= 0 && match.Start == match.End) return paragraph.ContentEnd;
        var pointer = TextPointerAtParagraphOffset(paragraph, match.End);
        return PlainOffsetInParagraph(paragraph, pointer) == match.End ? pointer : null;
    }

    /// <summary>
    /// How many matches of <paramref name="matches"/> that come before <paramref name="match"/> are textless
    /// objects (a comment mark) sitting at the same model offset in the same rendered paragraph as it: the
    /// surface selects nothing for such a match, so this ordinal is the only thing that tells two adjacent
    /// marks apart (see <see cref="FindReplaceBodyPlanner.WithMarkRun"/>). Zero for a match with text.
    /// </summary>
    internal int CountEarlierObjectMatchesAtSameOffset(
        FindReplaceBodyProjection projection,
        IReadOnlyList<(int Start, int Length)> matches,
        (int Start, int Length) match)
    {
        if (!projection.TryGetRange(match.Start, match.Length, out var start, out var end)
            || start.Paragraph is not { } paragraph
            || end.Paragraph != paragraph)
        {
            return 0;
        }

        var offset = PlainOffsetInParagraph(paragraph, start);
        if (PlainOffsetInParagraph(paragraph, end) != offset)
            return 0;

        var ordinal = 0;
        for (var index = matches.Count - 1; index >= 0; index--)
        {
            var earlier = matches[index];
            if (earlier.Start >= match.Start)
                continue;
            if (!projection.TryGetRange(earlier.Start, earlier.Length, out var earlierStart, out var earlierEnd)
                || earlierStart.Paragraph != paragraph
                || earlierEnd.Paragraph != paragraph
                || PlainOffsetInParagraph(paragraph, earlierStart) != offset
                || PlainOffsetInParagraph(paragraph, earlierEnd) != offset)
            {
                break;
            }

            ordinal++;
        }

        return ordinal;
    }

    /// <summary>
    /// The model <see cref="FreeW.Core.Model.Paragraph.PlainText"/> offset of a rendered position:
    /// a tab (a tab-stop element on the surface) is one character, and the view-only list-numbering
    /// marker run / gap is none. Unlike a text range over the rendered paragraph it never counts that
    /// chrome. Position past the paragraph's end gives the paragraph's whole width.
    /// </summary>
    private static int PlainOffsetInParagraph(WpfParagraph paragraph, TextPointer position)
    {
        var total = 0;
        PlainOffsetInInlines(paragraph.Inlines, position, ref total);
        return total;
    }

    // Returns true once the position has been reached (the offset is final).
    private static bool PlainOffsetInInlines(InlineCollection inlines, TextPointer position, ref int total)
    {
        foreach (var inline in inlines)
        {
            if (position.CompareTo(inline.ElementStart) <= 0)
                return true;

            if (inline is Span span)
            {
                if (PlainOffsetInInlines(span.Inlines, position, ref total))
                    return true;
                continue;
            }

            var width = inline switch
            {
                WpfRun { Tag: MultiLevelMarker } => 0,
                WpfRun run => run.Text.Length,
                LineBreak => 1,
                InlineUIContainer { Child: FrameworkElement { Tag: RenderedTabStopSpan } } => 1,
                _ => 0,
            };
            if (position.CompareTo(inline.ElementEnd) >= 0)
            {
                total += width;
                continue;
            }

            if (inline is WpfRun { Tag: not MultiLevelMarker } inside)
                total += Math.Clamp(inside.ContentStart.GetOffsetToPosition(position), 0, inside.Text.Length);
            return true;
        }

        return false;
    }

    // ---- the visible cue for a match in a nested table ---------------------------------------------

    // The read-only editor hosting the nested table a Find Next match was last revealed in; its selection
    // is the cue and is cleared when the caret moves, the document is edited or the walk moves on.
    private System.Windows.Controls.RichTextBox? _nestedFindCueHost;

    /// <summary>
    /// Reveals a match <see cref="FindReplaceBodyPlanner.FindNextNested"/> reported: the read-only editor
    /// hosting the nested table takes the match as its (inactive-highlighted) selection and is scrolled into
    /// view, the way a found match shows in Word. The body editor's own selection and focus are untouched, so
    /// the walk carries on from where it was. False when the rendered table cannot be matched to the model
    /// (a table nested deeper than the surface renders, or cells that do not line up), in which case the
    /// status line is the only cue. The body must have been committed to the model first.
    /// </summary>
    internal bool RevealNestedFindMatch(FindReplaceNestedMatch match)
    {
        ClearNestedFindCue();
        if (ResolveNestedFindRange(match) is not { } target)
            return false;

        var (host, start, end) = target;
        host.IsInactiveSelectionHighlightEnabled = true;
        host.Selection.Select(start, end);
        _nestedFindCueHost = host;

        // The hosted editor sizes to its table, so the match is revealed by bringing its own rectangle
        // (and with it the hosting editor) into view in the editor that scrolls.
        host.UpdateLayout();
        var rect = start.GetCharacterRect(LogicalDirection.Forward);
        if (rect.IsEmpty)
            host.BringIntoView();
        else
            host.BringIntoView(rect);
        return true;
    }

    /// <summary>The text the nested-table match cue currently selects (null when there is no cue).</summary>
    internal string? NestedFindCueText => _nestedFindCueHost?.Selection.Text;

    /// <summary>Ends the nested-table match cue (a no-op when there is none).</summary>
    internal void ClearNestedFindCue()
    {
        if (_nestedFindCueHost is not { } host)
            return;

        _nestedFindCueHost = null;
        var origin = host.Document.ContentStart;
        host.Selection.Select(origin, origin);
    }

    protected override void OnSelectionChanged(RoutedEventArgs e)
    {
        // The caret moved: the match Find Next showed in a nested table is no longer "the selection".
        ClearNestedFindCue();
        base.OnSelectionChanged(e);
    }

    private (System.Windows.Controls.RichTextBox Host, TextPointer Start, TextPointer End)? ResolveNestedFindRange(
        FindReplaceNestedMatch match)
    {
        if (match.Path is not { Count: >= 2 } path
            || match.Block < 0
            || match.Block >= _model.Blocks.Count
            || _model.Blocks[match.Block] is not FreeW.Core.Model.Table modelTable)
        {
            return null;
        }

        var wpfTable = EnumerateRenderedTables(Document.Blocks).FirstOrDefault(table =>
            table.Tag is WpfTableTag { SourceBlockIndex: var source } && source == match.Block);
        System.Windows.Controls.RichTextBox? host = null;
        foreach (var step in path)
        {
            if (wpfTable is null
                || step.Row < 0
                || step.Row >= modelTable.Rows.Count
                || step.Cell < 0
                || step.Cell >= modelTable.Rows[step.Row].Cells.Count
                || RenderedCellOf(wpfTable, modelTable.Rows[step.Row], step.Row, step.Cell) is not { } wpfCell)
            {
                return null;
            }

            var modelCell = modelTable.Rows[step.Row].Cells[step.Cell];
            if (step.NestedIndex >= 0)
            {
                var hosts = wpfCell.Blocks.OfType<BlockUIContainer>()
                    .Select(container => container.Child as System.Windows.Controls.RichTextBox)
                    .Where(editor => editor is not null)
                    .ToList();
                if (step.NestedIndex >= hosts.Count || step.NestedIndex >= modelCell.NestedTables.Count)
                    return null;

                host = hosts[step.NestedIndex];
                wpfTable = host!.Document.Blocks.OfType<WpfTable>().FirstOrDefault();
                modelTable = modelCell.NestedTables[step.NestedIndex];
                continue;
            }

            // The cell that holds the match: its rendered paragraphs are the model cell's one for one.
            var paragraphs = wpfCell.Blocks.OfType<WpfParagraph>().ToList();
            if (host is null
                || paragraphs.Count != modelCell.Paragraphs.Count
                || match.FirstParagraph < 0
                || match.LastParagraph < match.FirstParagraph
                || match.LastParagraph >= paragraphs.Count)
            {
                return null;
            }

            return (
                host,
                TextPointerAtParagraphOffset(paragraphs[match.FirstParagraph], match.Start),
                TextPointerAtParagraphOffset(paragraphs[match.LastParagraph], match.EndOffset));
        }

        return null;
    }

    /// <summary>
    /// The rendered cell of a model cell: the row that renders the model row (a repeated header copy never
    /// counts), then the cell at the position the model cell has among the cells the surface draws (a cell
    /// that continues a vertical merge is not drawn; grid-gap fillers are not model cells).
    /// </summary>
    private static WpfTableCell? RenderedCellOf(
        WpfTable wpfTable,
        FreeW.Core.Model.TableRow modelRow,
        int modelRowIndex,
        int cellIndex)
    {
        if (modelRow.Cells[cellIndex].VerticalMerge == VerticalMergeState.Continue)
            return null;

        var ordinal = modelRow.Cells.Take(cellIndex).Count(cell => cell.VerticalMerge != VerticalMergeState.Continue);
        foreach (var group in wpfTable.RowGroups)
        {
            foreach (var row in group.Rows)
            {
                if (IsRepeatedHeaderRenderRow(row) || ModelRowIndexOfRenderedRow(group, row) != modelRowIndex)
                    continue;

                var drawn = row.Cells.Where(cell => cell.Tag is not WpfTableGridGapTag).ToList();
                return ordinal < drawn.Count ? drawn[ordinal] : null;
            }
        }

        return null;
    }

    private static void ProjectFindBlocks(
        BlockCollection blocks,
        FindReplaceBodyProjection projection,
        bool includeFormatting,
        ref WpfParagraph? pending)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case WpfParagraph paragraph:
                    if (pending is not null)
                    {
                        projection.AddAtomic(
                            FindEndMark(pending, FindSpecialCodes.ParagraphMark).ToString(),
                            pending.ContentEnd,
                            paragraph.ContentStart.GetInsertionPosition(LogicalDirection.Forward) ?? paragraph.ContentStart);
                    }

                    ProjectFindInlines(
                        paragraph.Inlines,
                        projection,
                        includeFormatting,
                        (paragraph.Tag as ParagraphTag)?.StyleId);
                    pending = paragraph;
                    break;
                case WpfList list:
                    foreach (var item in list.ListItems)
                        ProjectFindBlocks(item.Blocks, projection, includeFormatting, ref pending);
                    break;
                case System.Windows.Documents.Section section:
                    ProjectFindBlocks(section.Blocks, projection, includeFormatting, ref pending);
                    break;
                case WpfTable table:
                    EndFindFlow(projection, ref pending);
                    foreach (var group in table.RowGroups)
                    {
                        foreach (var row in group.Rows)
                        {
                            foreach (var cell in row.Cells)
                            {
                                WpfParagraph? cellPending = null;
                                ProjectFindBlocks(cell.Blocks, projection, includeFormatting, ref cellPending);
                                EndFindFlow(projection, ref cellPending);
                            }
                        }
                    }

                    break;
                default:
                    EndFindFlow(projection, ref pending);
                    break;
            }
        }
    }

    private static void EndFindFlow(FindReplaceBodyProjection projection, ref WpfParagraph? pending)
    {
        if (pending is null)
            return;

        projection.AddAtomic(
            FindEndMark(pending, FindSpecialCodes.CellMark).ToString(), pending.ContentEnd, pending.ContentEnd);
        pending = null;
    }

    /// <summary>
    /// The character that ends a paragraph in the haystack: the section break for the paragraph that
    /// ends a section (the break terminates it, as in a Word document), otherwise <paramref name="plain"/>.
    /// </summary>
    private static char FindEndMark(WpfParagraph paragraph, char plain) =>
        (paragraph.Tag as ParagraphTag)?.SectionBreak is not null ? FindSpecialCodes.SectionBreakMark : plain;

    private static void ProjectFindInlines(
        InlineCollection inlines,
        FindReplaceBodyProjection projection,
        bool includeFormatting,
        string? styleId)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case WpfRun { Tag: MultiLevelMarker }:
                    // Synthetic list-number chrome; never part of the document text.
                    break;
                case WpfRun { Tag: PageBreakMarker } pageBreak:
                    projection.AddAtomic(
                        FindSpecialCodes.ManualPageBreak.ToString(), pageBreak.ElementStart, pageBreak.ElementEnd);
                    break;
                case WpfRun { Tag: ColumnBreakMarker } columnBreak:
                    projection.AddAtomic(
                        FindSpecialCodes.ColumnBreak.ToString(), columnBreak.ElementStart, columnBreak.ElementEnd);
                    break;
                case WpfRun { Tag: FootnoteMarker } footnote:
                    projection.AddAtomic(
                        FindSpecialCodes.FootnoteMark.ToString(), footnote.ElementStart, footnote.ElementEnd);
                    break;
                case WpfRun { Tag: EndnoteMarker } endnote:
                    projection.AddAtomic(
                        FindSpecialCodes.EndnoteMark.ToString(), endnote.ElementStart, endnote.ElementEnd);
                    break;
                case WpfRun { Tag: RunMarkers { Comment: { IsReference: true } } } comment:
                    // The comment reference run is textless; its mark is still one matchable character.
                    projection.AddAtomic(
                        FindSpecialCodes.CommentMark.ToString(), comment.ElementStart, comment.ElementEnd);
                    break;
                case WpfRun { Tag: CitationMarker } citation when projection.FieldMarks:
                    // A hidden Mark Citation (TA) field has no result text but is still a field.
                    projection.AddAtomic(
                        FindSpecialCodes.FieldStart.ToString(), citation.ElementStart, citation.ElementStart);
                    projection.AddAtomic(
                        FindSpecialCodes.FieldEnd.ToString(), citation.ElementEnd, citation.ElementEnd);
                    break;
                case WpfRun { Tag: FieldMarker or ComplexFieldMarker or CrossReferenceMarker or TableFormulaMarker } field
                    when projection.FieldMarks:
                    projection.AddAtomic(
                        FindSpecialCodes.FieldStart.ToString(), field.ElementStart, field.ElementStart);
                    if (field.Text.Length > 0)
                    {
                        projection.AddText(
                            field,
                            field.Text,
                            includeFormatting ? EffectiveFindFormatting(field) : RunFormatting.Default,
                            styleId);
                    }

                    projection.AddAtomic(
                        FindSpecialCodes.FieldEnd.ToString(), field.ElementEnd, field.ElementEnd);
                    break;
                case WpfRun run when run.Text.Length > 0:
                    if (IsFindableRun(run))
                    {
                        projection.AddText(
                            run,
                            run.Text,
                            includeFormatting ? EffectiveFindFormatting(run) : RunFormatting.Default,
                            styleId);
                    }
                    else
                    {
                        projection.AddAtomic(
                            new string(FindSpecialCodes.ObjectPlaceholder, run.Text.Length),
                            run.ElementStart,
                            run.ElementEnd);
                    }

                    break;
                case LineBreak lineBreak:
                    projection.AddAtomic(
                        FindSpecialCodes.ManualLineBreak.ToString(),
                        lineBreak.ElementStart,
                        lineBreak.ElementEnd,
                        styleId: styleId,
                        structural: false);
                    break;
                case InlineUIContainer { Child: FrameworkElement { Tag: RenderedTabStopSpan tab } } tabHost:
                    projection.AddAtomic(
                        FindSpecialCodes.Tab.ToString(),
                        tabHost.ElementStart,
                        tabHost.ElementEnd,
                        includeFormatting ? tab.Formatting : null,
                        styleId,
                        structural: !includeFormatting);
                    break;
                case InlineUIContainer { Child: FrameworkElement { Tag: RenderedBookmarkBoundary } }:
                    break;
                case InlineUIContainer container:
                    // An inline graphic is one matchable character (^g); any other inline object (an
                    // equation) stays a placeholder nothing matches.
                    projection.AddAtomic(
                        (IsInlineGraphicHost((container.Child as FrameworkElement)?.Tag)
                            ? FindSpecialCodes.GraphicMark
                            : FindSpecialCodes.ObjectPlaceholder).ToString(),
                        container.ElementStart,
                        container.ElementEnd);
                    break;
                case AnchoredBlock anchored:
                    // A floater/figure is its own little flow (for example a floating table); text
                    // must not match across its edge.
                    projection.AddAtomic(
                        FindSpecialCodes.CellMark.ToString(), anchored.ElementStart, anchored.ContentStart);
                    WpfParagraph? anchoredPending = null;
                    ProjectFindBlocks(anchored.Blocks, projection, includeFormatting, ref anchoredPending);
                    EndFindFlow(projection, ref anchoredPending);
                    break;
                case Span span:
                    ProjectFindInlines(span.Inlines, projection, includeFormatting, styleId);
                    break;
            }
        }
    }

    /// <summary>
    /// True when the model object an inline host element carries is a graphic that sits in the text
    /// (a picture, shape, WordArt, chart, SmartArt, embedded or preserved drawing), as opposed to an
    /// equation or a floating object.
    /// </summary>
    private static bool IsInlineGraphicHost(object? modelObject) => modelObject switch
    {
        InlineImage image => !image.IsFloating,
        Shape shape => !shape.IsFloating,
        WordArt wordArt => !wordArt.IsFloating,
        Chart chart => !chart.IsFloating,
        SmartArt smartArt => !smartArt.IsFloating,
        EmbeddedObject => true,
        PreservedDrawing => true,
        _ => false,
    };

    /// <summary>
    /// Ordinary text and field results can be found. Note and comment reference marks and other
    /// tagged marker runs are not document text, and tracked-deleted text is skipped so a tracked
    /// Replace All cannot re-find the original it has just struck through.
    /// </summary>
    private static bool IsFindableRun(WpfRun run) => run.Tag switch
    {
        null => true,
        RunMarkers markers => markers.Comment is not { IsReference: true }
            && markers.Revision is not { Kind: RevisionKind.Deleted },
        FieldMarker or ComplexFieldMarker or CrossReferenceMarker or TableFormulaMarker => true,
        _ => false,
    };

    /// <summary>
    /// The formatting a run is actually displayed with (its own plus whatever its style gives it),
    /// with review chrome removed so a tracked insertion's underline or a comment's highlight is not
    /// mistaken for real formatting.
    /// </summary>
    private static RunFormatting EffectiveFindFormatting(WpfRun run)
    {
        var markers = run.Tag as RunMarkers;
        var scaled = run.BaselineAlignment is BaselineAlignment.Superscript or BaselineAlignment.Subscript;
        var hasChromeBackground = markers?.Comment is not null || markers?.Control is not null;
        var formatting = new RunFormatting
        {
            Bold = run.FontWeight >= FontWeights.Bold,
            Italic = run.FontStyle == FontStyles.Italic,
            Underline = run.TextDecorations?.Contains(TextDecorations.Underline[0]) == true,
            FontFamily = run.FontFamily?.Source is { Length: > 0 } source ? source.Split(',')[0].Trim() : null,
            FontSizePt = Math.Round(run.FontSize / PxPerPoint / (scaled ? SuperSubScale : 1), 2),
            ColorHex = run.Foreground is SolidColorBrush foreground ? ToHex(foreground.Color) : null,
            HighlightColorHex = !hasChromeBackground
                && run.ReadLocalValue(TextElement.BackgroundProperty) is SolidColorBrush background
                    ? ToHex(background.Color)
                    : null,
        };

        if (markers?.Revision is { } revision)
            formatting = StripRevisionChrome(formatting, revision.Kind, revision.RenderedColorHex);
        if (markers?.FormatRevision is { } formatRevision)
            formatting = StripFormatRevisionChrome(formatting, formatRevision.RenderedColorHex);
        return formatting;
    }

    /// <summary>
    /// Replaces the current selection with Find and Replace replacement text: empty text deletes the
    /// selection, and each <see cref="FindSpecialCodes.ParagraphMark"/> becomes a real paragraph break.
    /// </summary>
    internal void ReplaceSelectionForFind(string text)
    {
        if (!AllowsRestrictEditingOperation(RestrictEditingOperationKind.BodyTextEdit))
            return;

        Focus();
        if (string.IsNullOrEmpty(text))
        {
            if (!Selection.IsEmpty && !TryApplyBodyDeletion(backward: true))
                RunNativeFindEdit(() => Selection.Text = string.Empty);
            return;
        }

        var pieces = text.Split(FindSpecialCodes.ParagraphMark);
        for (var i = 0; i < pieces.Length; i++)
        {
            if (i > 0 && !TryApplyBodyParagraphBreak())
                RunNativeFindEdit(() => EditingCommands.EnterParagraphBreak.Execute(null, this));
            if (pieces[i].Length > 0)
                InsertText(pieces[i]);
        }
    }

    /// <summary>
    /// Applies the character part of Replace-with formatting to the current selection. The paragraph
    /// style part is <see cref="SetParagraphStyle"/>; the caller applies it separately because every
    /// edit re-renders and drops the selection.
    /// </summary>
    internal void ApplyFindCharacterFormatToSelection(FindFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (!format.HasCharacterFormatting || Selection.IsEmpty)
            return;

        TrySetSelectedRunFormatting(formatting => format.ApplyTo(formatting) == formatting, format.ApplyTo);
    }

    /// <summary>
    /// Runs an edit the portable body session declined (for example inside a table cell) directly on
    /// the FlowDocument, captured as one command-bus entry exactly as <see cref="InsertText"/>'s
    /// structural fallback does -- WPF's own undo does not survive the re-render.
    /// </summary>
    private void RunNativeFindEdit(Action edit)
    {
        if (!TryPrepareNativeFallback(out var restoreReadOnly))
            return;

        try
        {
            CommitToModel();
            var before = _model.Blocks.ToList();
            edit();
            CommitToModel();
            var after = _model.Blocks.ToList();
            _commands.Execute(new ReplaceAllBlocksCommand(before, after, "Replace"));
        }
        finally
        {
            if (restoreReadOnly)
                IsReadOnly = true;
        }
    }
}
