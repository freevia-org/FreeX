using System.Globalization;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private void ChangeTableSelectionCase(CaseKind kind)
    {
        if (IsEditingLocked) return;

        var nested = _nestedCaret is not null ? NestedFormattingRanges() : null;
        var cells = nested is null ? CellFormattingRanges() : [];
        if (nested is not null && _nestedCaret is { } active
            && nested.Any(r => !IsCaseTablePathUnlocked(active.Block, r.Address)))
            return;
        if (cells.Any(r => !IsCaseTablePathUnlocked(r.Block, null))) return;

        var commands = new List<IDocumentCommand>();
        var projections = new Dictionary<Paragraph, (int End, int Added)>();
        if (nested is not null && _nestedCaret is { } caret)
        {
            foreach (var range in nested)
            {
                if (!TryPlanCellCase(range.Paragraph, range.Start, range.End, kind, out var rebuild, out var added)) return;
                if (added > 0) projections[range.Paragraph] = (range.End, added);
                if (rebuild is not null)
                    commands.Add(new ReplaceTableCellParagraphRunsCommand(caret.Block, range.Address, rebuild));
            }
        }
        else
        {
            foreach (var range in cells)
            {
                if (!TryPlanCellCase(range.Paragraph, range.Start, range.End, kind, out var rebuild, out var added)) return;
                if (added > 0) projections[range.Paragraph] = (range.End, added);
                if (rebuild is not null)
                    commands.Add(new ReplaceCellParagraphRunsCommand(
                        range.Block, range.Row, range.Col, range.ParagraphIndex, rebuild));
            }
        }

        if (commands.Count == 0) return;
        DocumentUndoGroupExecutor.Execute(_bus, commands, "Change Case");

        // Tracked replacements retain the deleted text as well as the insertion.
        // Map the far endpoint through those extra model characters, preserving
        // selection direction for the next typing or formatting operation.
        int Project(Paragraph? paragraph, int offset) =>
            paragraph is not null && projections.TryGetValue(paragraph, out var projection)
                && offset >= projection.End ? offset + projection.Added : offset;

        if (_nestedBlockAnchor is null && _nestedCaret is { } deep && ResolveNestedTable(deep) is { } nestedTable)
        {
            var leaf = NestedLeaf(deep.Address);
            var paragraphs = nestedTable.Rows[leaf.RowIndex].Cells[leaf.CellIndex].Paragraphs;
            var anchorIndex = _nestedAnchorParagraph ?? leaf.ParagraphIndex;
            if (anchorIndex >= 0 && anchorIndex < paragraphs.Count)
                _nestedAnchor = Project(paragraphs[anchorIndex], _nestedAnchor);
            _nestedCaret = deep with { Offset = Project(deep.Paragraph, deep.Offset) };
        }
        else if (SelectedCellRange is null)
        {
            if (_cellAnchor is { } anchor)
                _cellAnchor = anchor with { Offset = Project(
                    GetCellParagraph(anchor.TableBlock, anchor.Row, anchor.Col, anchor.ParaIdx), anchor.Offset) };
            if (_cellCaret is { } cellFocus)
                _cellCaret = cellFocus with { Offset = Project(
                    GetCellParagraph(cellFocus.TableBlock, cellFocus.Row, cellFocus.Col, cellFocus.ParaIdx), cellFocus.Offset) };
        }
        InvalidateLayoutAndVisual();
    }

    private bool IsCaseTablePathUnlocked(int block, TableParagraphAddress? address)
    {
        if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Table table)
            return false;
        while (true)
        {
            if (ContentControlInteractionPlanner.IsBlockContentControlLocked(table.BlockContentControl))
                return false;
            if (address is null) return true;
            if (address.RowIndex < 0 || address.RowIndex >= table.Rows.Count
                || address.CellIndex < 0 || address.CellIndex >= table.Rows[address.RowIndex].Cells.Count)
                return false;
            if (address.NestedTableIndex is not { } index) return address.NestedParagraph is null;
            var cell = table.Rows[address.RowIndex].Cells[address.CellIndex];
            if (index < 0 || index >= cell.NestedTables.Count || address.NestedParagraph is null) return false;
            table = cell.NestedTables[index];
            address = address.NestedParagraph;
        }
    }

    private bool TryPlanCellCase(Paragraph paragraph, int start, int end, CaseKind kind,
        out Action<Paragraph>? rebuild, out int added)
    {
        rebuild = null;
        added = 0;
        if (!IsEditableCellParagraph(paragraph)) return false;
        var text = paragraph.PlainText;
        if (start < 0 || end < start || end > text.Length || !IsWellFormedUtf16(text)) return false;
        if (start == end) return true;
        var boundaries = StringInfo.ParseCombiningCharacters(text).ToHashSet();
        bool Boundary(int offset) => offset == text.Length || boundaries.Contains(offset);
        if (!Boundary(start) || !Boundary(end)) return false;

        // A changed run retains its style and link metadata. Refuse structures whose
        // text cannot safely be rewritten, including pre-existing revision ownership.
        var tracked = TrackChangesEnabled || RestrictEditingPolicy.ShouldForceTrackChanges;
        if (paragraph.Runs.Any(run => !IsTrackedCasePlainRun(run))
            || tracked && (paragraph.BlockContentControl is not null
                || paragraph.SpanningFieldStart is not null || paragraph.SpanningFieldOwner is not null
                || paragraph.EndsSpanningField || paragraph.BookmarkBoundaries.Count != 0
                || paragraph.BookmarkNames.Count != 0 || paragraph.PermissionBoundaries.Count != 0
                || paragraph.MarkRevision != RevisionKind.None))
            return false;

        var original = text[start..end];
        var transformed = ChangeCase.Apply(original, kind);
        if (transformed.Length != original.Length || !IsWellFormedUtf16(transformed)) return false;
        if (transformed == original) return true;
        var transformedBoundaries = StringInfo.ParseCombiningCharacters(transformed).ToHashSet();
        var edits = new List<(int Start, int Length, string Text, Run Source)>();
        var position = 0;
        foreach (var run in paragraph.Runs)
        {
            var runStart = position;
            var runEnd = position += run.Text.Length;
            var lo = Math.Max(start, runStart);
            var hi = Math.Min(end, runEnd);
            if (hi <= lo) continue;
            if (!Boundary(lo) || !Boundary(hi)
                || lo - start != transformed.Length && !transformedBoundaries.Contains(lo - start)
                || hi - start != transformed.Length && !transformedBoundaries.Contains(hi - start))
                return false;
            var replacement = transformed.Substring(lo - start, hi - lo);
            if (replacement != text.Substring(lo, hi - lo)) edits.Add((lo, hi - lo, replacement, run));
        }
        if (tracked)
            added = edits.Sum(edit => edit.Length);
        var author = string.IsNullOrWhiteSpace(RevisionAuthor) ? "FreeW User" : RevisionAuthor.Trim();
        var date = _editingSession.RevisionDateXmlForEdit();
        rebuild = target =>
        {
            // Clone first because undo retains the original run objects.
            var copies = target.Runs.Select(r => RevisionEditPlanner.CloneRunWithText(r, r.Text)).ToArray();
            target.Runs.Clear();
            target.Runs.AddRange(copies);
            for (var i = edits.Count - 1; i >= 0; i--)
            {
                var edit = edits[i];
                if (tracked)
                {
                    // The run at a boundary belongs to the following span. Capture it
                    // while planning, before revision splits can change the run list.
                    var insertion = RevisionEditPlanner.CloneRunWithText(edit.Source, edit.Text);
                    insertion.Revision = RevisionKind.Inserted;
                    insertion.RevisionAuthor = author;
                    insertion.RevisionDateXml = date;
                    RevisionEditPlanner.DeleteRangeAsRevision(target, edit.Start, edit.Start + edit.Length, author, date);
                    RevisionEditPlanner.InsertRunAtOffset(target, edit.Start, insertion);
                }
                else
                    RevisionEditPlanner.TryReplacePlainTextRange(target, edit.Start, edit.Length, edit.Text);
            }
        };
        return true;
    }
}
