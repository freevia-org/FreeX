using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private IReadOnlyList<ParagraphFormattingTarget> SelectedParagraphFormattingTargets()
    {
        if (HasHeaderFooterShapeCaretDomain) return []; // Typed HF formatting follow-through is not implemented in this unit.
        if (IsEditingLocked || _shapeCaret is not null
            || _selectedInlineObject is not null || _selectedFloating is not null
            || _selectedFloatingGroupChild is not null || _selectedFloatingObjects.Count > 0
            || CurrentFindNestedCueIsActive()) return [];
        try
        {
            var targets = new List<ParagraphFormattingTarget>();
            if (_bodyNestedCaret is { } nested)
            {
                if (_bodySelectionWitness is { } observed && !BodySelectionWitnessCurrent(observed)) return [];
                if (TryGetBodySelection(out var selection)) targets.AddRange(selection.Paragraphs.Select(item => item.Target.Owner));
                else
                {
                    if (!BodyNestedCurrent(nested.Target) || _bodyNestedAnchor is { } anchor
                        && (!BodyNestedCurrent(anchor.Target) || !ReferenceEquals(anchor.Target.Source, nested.Target.Source))) return [];
                    targets.Add(nested.Target.Owner);
                }
            }
            else if (SelectedCellRange is { } rectangle)
            {
                if (rectangle.TableBlock < 0 || rectangle.TableBlock >= _doc.Blocks.Count
                    || _doc.Blocks[rectangle.TableBlock] is not Table table) return [];
                var seen = new HashSet<TableCell>(ReferenceEqualityComparer.Instance);
                for (var row = rectangle.MinRow; row <= rectangle.MaxRow && row < table.Rows.Count; row++)
                    for (var col = rectangle.MinCol; col <= rectangle.MaxCol; col++)
                    {
                        // The selection already expands merged boundaries. Resolve every grid slot
                        // to its real owning cell, including vertical-merge restart rows, only once.
                        if (CanonicalCellEntry(table, rectangle.TableBlock, row, col) is not { } entry) return [];
                        if (!seen.Add(entry.Cell)) continue;
                        if (!AddRectangleCellParagraphTargets(targets, rectangle.TableBlock, entry, [],
                                new HashSet<Table>(ReferenceEqualityComparer.Instance) { table })) return [];
                    }
            }
            else if (_hfCaret is { } hf)
            {
                // Canonicalize an ordered story's native caret before capturing source ownership.
                ResolveOrderedHfSelectionOwners();
                hf = _hfCaret!.Value;
                if (_hfSelectionAnchor is { } anchor && !SameHfStory(hf.Target, anchor.Target)) return [];
                var selection = NormalizedHfSelection();
                var first = selection?.Start.ParagraphIndex ?? hf.Target.ParaIdx;
                var last = selection?.End.ParagraphIndex ?? first;
                if (first < 0 || last < first) return [];
                for (var index = first; index <= last; index++)
                {
                    var address = ResolveOrderedHfTarget(HfTargetAt(hf.Target, index));
                    if (GetHfParagraph(address) is not { } source) return [];
                    targets.Add(ParagraphFormattingTarget.ForHeaderFooter(_doc, address.SectionIndex,
                        address.UseFinalSectionStore, HeaderFooterDialogPlanner.CommandSlotIndexFor(address.Slot),
                        address.ParaIdx, source));
                }
            }
            else if (_cellCaret is { } cell)
            {
                if (GetCellModel(cell.TableBlock, cell.Row, cell.Col) is not { } owner) return [];
                var first = cell.ParaIdx; var last = cell.ParaIdx;
                if (_cellAnchor is { } anchor)
                {
                    // A cross-cell drag or rectangular selection requires its own multi-cell policy.
                    if (anchor.TableBlock != cell.TableBlock || anchor.Row != cell.Row || anchor.Col != cell.Col) return [];
                    first = Math.Min(first, anchor.ParaIdx); last = Math.Max(last, anchor.ParaIdx);
                }
                if (first < 0 || last >= owner.Paragraphs.Count) return [];
                for (var index = first; index <= last; index++)
                    targets.Add(ParagraphFormattingTarget.ForCell(_doc, cell.TableBlock, cell.Row, cell.Col,
                        index, owner.Paragraphs[index]));
            }
            else
            {
                var selection = NormalizedSelection();
                var first = selection?.Start.Block ?? _caret.Block;
                var last = selection?.End.Block ?? _caret.Block;
                if (first < 0 || last < first || last >= _doc.Blocks.Count) return [];
                for (var index = first; index <= last; index++)
                    if (_doc.Blocks[index] is Paragraph source)
                        targets.Add(ParagraphFormattingTarget.ForBody(_doc, index, source));
            }
            return targets.Any(target => !IsParagraphFormattingEligible(target.Paragraph) || !target.CanFormat) ? [] : targets;
        }
        catch (InvalidOperationException)
        {
            // Availability and a delayed modal refuse stale/opaque story owners without repairing them.
            // Executed history commands still report an ownership violation rather than retargeting.
            return [];
        }
    }

    private bool AddRectangleCellParagraphTargets(List<ParagraphFormattingTarget> targets, int tableBlock,
        TableCellEntry entry, IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> ancestors,
        HashSet<Table> activeTables)
    {
        var cell = entry.Cell;
        if (ancestors.Count > 64) return false;
        var paragraphIndexes = new Dictionary<Paragraph, int>(ReferenceEqualityComparer.Instance);
        var childIndexes = new Dictionary<Table, int>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < cell.Paragraphs.Count; index++)
            if (!paragraphIndexes.TryAdd(cell.Paragraphs[index], index)) return false;
        for (var index = 0; index < cell.NestedTables.Count; index++)
            if (!childIndexes.TryAdd(cell.NestedTables[index], index)) return false;
        foreach (var block in BodyTableCellOrder.Blocks(cell))
        {
            // Public body hints are independent; ordering must agree with native/PDF and the
            // writer without rewriting the captured raw list or borrowing another child's address.
            if (block is Table nested)
            {
                if (!activeTables.Add(nested)) return false;
                var path = ancestors.Append((entry.Row, entry.Col, childIndexes[nested])).ToArray();
                foreach (var nestedCell in EnumerateLogicalCells(nested, tableBlock))
                    if (!AddRectangleCellParagraphTargets(targets, tableBlock, nestedCell, path, activeTables)) return false;
                activeTables.Remove(nested);
            }
            else if (block is Paragraph paragraph)
            {
                var paragraphIndex = paragraphIndexes[paragraph];
                targets.Add(ancestors.Count == 0
                    ? ParagraphFormattingTarget.ForCell(_doc, tableBlock, entry.Row, entry.Col, paragraphIndex, paragraph)
                    : ParagraphFormattingTarget.ForCellPath(_doc, tableBlock, ancestors, entry.Row, entry.Col, paragraphIndex, paragraph));
            }
        }
        return true;
    }

}
