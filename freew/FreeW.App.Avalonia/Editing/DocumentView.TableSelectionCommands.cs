using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private enum TableSelectionCommand { Table, Row, Column, Cell }

    // Remember the table behind a ribbon selection so a replacement at the same
    // block index cannot redirect the next command to an unrelated table.
    private Table? _ribbonSelectionTable;
    private (int TableBlock, int Row, int Col)? _ribbonSelectionAnchor;
    private (int TableBlock, int Row, int Col)? _ribbonSelectionFocus;

    public void SelectTable() => SelectTableStructure(TableSelectionCommand.Table);
    public void SelectTableRow() => SelectTableStructure(TableSelectionCommand.Row);
    public void SelectTableColumn() => SelectTableStructure(TableSelectionCommand.Column);
    public void SelectTableCell() => SelectTableStructure(TableSelectionCommand.Cell);

    private void SelectTableStructure(TableSelectionCommand command)
    {
        if (_hfCaret is not null || _shapeCaret is not null)
            return;

        int block, row, column;
        if (_cellBlockAnchor is not null || _cellBlockFocus is not null)
        {
            if (_cellBlockAnchor is not { } start || _cellBlockFocus is not { } end
                || start.TableBlock != end.TableBlock
                || start.TableBlock < 0 || start.TableBlock >= _doc.Blocks.Count
                || _doc.Blocks[start.TableBlock] is not Table selectedTable)
                return;
            if (_ribbonSelectionAnchor == start && _ribbonSelectionFocus == end
                && _ribbonSelectionTable is not null && !ReferenceEquals(_ribbonSelectionTable, selectedTable))
                return;
            var (boundRow, boundColumn) = GetTableBounds(start.TableBlock);
            if (start.Row < 0 || start.Row > boundRow || end.Row < 0 || end.Row > boundRow
                || start.Col < 0 || start.Col > boundColumn || end.Col < 0 || end.Col > boundColumn)
                return;

            // Native selection starts at the first selected cell in document order.
            var range = SelectedCellRange;
            if (range is null)
                return;
            block = start.TableBlock;
            var bounds = range.Value;
            TableGridCellProjection? first = null;
            row = bounds.MinRow;
            for (; row <= bounds.MaxRow; row++)
            {
                first = TableGridProjection.ProjectRow(selectedTable.Rows[row])
                    .Where(cell => cell.StartColumn <= bounds.MaxCol && cell.EndColumnExclusive > bounds.MinCol)
                    .Select(cell => (TableGridCellProjection?)cell).FirstOrDefault();
                if (first is not null)
                    break;
            }
            if (first is null)
                return;
            column = first.Value.StartColumn;
        }
        else if (_cellCaret is { } caret)
        {
            block = caret.TableBlock;
            row = caret.Row;
            column = caret.Col;
        }
        else
            return;

        if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Table table
            || TableGridProjection.At(table, row, column) is not { } cell)
            return;

        column = cell.StartColumn;
        var (lastRow, lastColumn) = GetTableBounds(block);
        switch (command)
        {
            case TableSelectionCommand.Table:
                SetCellBlockSelection(block, 0, 0, lastRow, lastColumn);
                break;
            case TableSelectionCommand.Row:
                SetCellBlockSelection(block, row, 0, row, lastColumn);
                break;
            case TableSelectionCommand.Column:
                SetCellBlockSelection(block, 0, column, lastRow, column);
                break;
            case TableSelectionCommand.Cell:
                SetCellBlockSelection(block, row, column, row, column);
                break;
        }

        _ribbonSelectionTable = table;
        _ribbonSelectionAnchor = _cellBlockAnchor;
        _ribbonSelectionFocus = _cellBlockFocus;
    }
}
