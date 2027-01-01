using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Paragraph-list commands must use cell coordinates. The body caret is only a projection
    // while a table is active and cannot identify the selected cell paragraphs.
    private bool TryToggleTableList(ListKind kind)
    {
        if (_nestedCaret is null && !HasCellParagraphTarget)
            return false;
        if (IsEditingLocked)
            return true;
        if (kind == ListKind.None)
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "A concrete list kind is required.");

        var nested = _nestedCaret is not null ? NestedFormattingRanges() : null;
        var cells = nested is null ? CellListParagraphTargets() : [];
        var paragraphs = nested is not null
            ? nested.Select(t => t.Paragraph).ToList()
            : cells.Select(t => t.Paragraph).ToList();
        if (paragraphs.Count == 0 || paragraphs.Any(p => !IsEditableCellParagraph(p)))
            return true;

        // A cell paragraph can be inside several table-level content controls. The paragraph
        // does not inherit those controls in the model, so validate the entire table path.
        if (nested is not null && _nestedCaret is { } caret
            && nested.Any(t => !IsTableListPathUnlocked(caret.Block, t.Address)))
            return true;
        if (cells.Any(t => !IsTableListPathUnlocked(t.Block, null)))
            return true;

        ListKind EffectiveKind(Paragraph p) => DocumentParagraphFormattingResolver.Resolve(_doc, p).ListKind;
        var enable = paragraphs.Any(p => EffectiveKind(p) != kind);
        var first = paragraphs[0];
        var continues = false;
        if (nested is not null && _nestedCaret is { } active && ResolveNestedTable(active) is { } nestedTable)
        {
            var preceding = nestedTable.Rows.SelectMany(row => row.Cells)
                .SelectMany(cell => cell.Paragraphs).TakeWhile(p => !ReferenceEquals(p, first)).LastOrDefault();
            continues = preceding is not null && EffectiveKind(preceding) == ListKind.Number;
        }
        else if (cells.Count > 0 && _doc.Blocks[cells[0].Block] is Table table)
        {
            var preceding = EnumerateLogicalCells(table, cells[0].Block)
                .SelectMany(cell => cell.Cell.Paragraphs)
                .TakeWhile(p => !ReferenceEquals(p, first)).LastOrDefault();
            if (preceding is null && cells[0].Block > 0)
                preceding = _doc.Blocks[cells[0].Block - 1] as Paragraph;
            continues = preceding is not null && EffectiveKind(preceding) == ListKind.Number;
        }

        ParagraphFormatting Format(Paragraph paragraph)
        {
            var f = paragraph.Formatting;
            if (!enable)
                return f with { ListKind = ListKind.None, ListKindIsSet = true, ListLevel = 0, ListStartOverride = null };
            return f with
            {
                ListKind = kind,
                ListKindIsSet = false,
                ListStartOverride = f.ListKind == kind ? f.ListStartOverride
                    : kind == ListKind.Number && ReferenceEquals(paragraph, first) && !continues ? 1 : null
            };
        }

        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            if (nested is not null && _nestedCaret is { } nestedTarget)
            {
                foreach (var target in nested)
                    MutationBus.Execute(new SetTableParagraphFormattingCommand(
                        nestedTarget.Block, target.Address, Format(target.Paragraph)));
            }
            else
            {
                foreach (var target in cells)
                    MutationBus.Execute(new SetCellParagraphFormattingCommand(
                        target.Block, target.Row, target.Col, target.Index, Format(target.Paragraph)));
            }
            if (ownsGroup) MutationBus.CommitUndoGroup("Toggle table list");
        }
        catch
        {
            if (ownsGroup) MutationBus.RollbackUndoGroup();
            throw;
        }
        InvalidateLayoutAndVisual();
        return true;
    }

    private bool IsTableListPathUnlocked(int block, TableParagraphAddress? address)
    {
        if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Table table)
            return false;

        while (true)
        {
            if (ContentControlInteractionPlanner.IsBlockContentControlLocked(table.BlockContentControl))
                return false;
            if (address is null)
                return true;
            if (address.RowIndex < 0 || address.RowIndex >= table.Rows.Count
                || address.CellIndex < 0 || address.CellIndex >= table.Rows[address.RowIndex].Cells.Count)
                return false;
            if (address.NestedTableIndex is not { } nested)
                return address.NestedParagraph is null;
            var cell = table.Rows[address.RowIndex].Cells[address.CellIndex];
            if (nested < 0 || nested >= cell.NestedTables.Count || address.NestedParagraph is null)
                return false;
            table = cell.NestedTables[nested];
            address = address.NestedParagraph;
        }
    }

    private List<CellParagraphTarget> CellListParagraphTargets()
    {
        if (SelectedCellRange is not null || !HasCellTextSelection())
            return CellParagraphTargets();
        var targets = new List<CellParagraphTarget>();
        if (_cellAnchor is not { } anchor || _cellCaret is not { } caret
            || anchor.TableBlock != caret.TableBlock || caret.TableBlock < 0
            || caret.TableBlock >= _doc.Blocks.Count || _doc.Blocks[caret.TableBlock] is not Table table)
            return targets;

        var (start, end) = CompareCellEndpoints(anchor, caret) <= 0 ? (anchor, caret) : (caret, anchor);
        var first = CanonicalCellEntry(table, caret.TableBlock, start.Row, start.Col);
        var last = CanonicalCellEntry(table, caret.TableBlock, end.Row, end.Col);
        if (first is null || last is null) return targets;
        var cells = EnumerateLogicalCells(table, caret.TableBlock).ToList();
        var firstIndex = cells.FindIndex(c => ReferenceEquals(c.Cell, first.Value.Cell));
        var lastIndex = cells.FindIndex(c => ReferenceEquals(c.Cell, last.Value.Cell));
        if (firstIndex < 0 || lastIndex < firstIndex) return targets;
        for (var i = firstIndex; i <= lastIndex; i++)
        {
            var cell = cells[i];
            for (var j = 0; j < cell.Cell.Paragraphs.Count; j++)
            {
                if (i == firstIndex && j < start.ParaIdx || i == lastIndex && j > end.ParaIdx)
                    continue;
                if (i == lastIndex && j == end.ParaIdx && end.Offset == 0
                    && (i != firstIndex || j != start.ParaIdx))
                    continue;
                targets.Add(new(cell.TableBlock, cell.Row, cell.Col, j, cell.Cell.Paragraphs[j]));
            }
        }
        return targets;
    }
}
