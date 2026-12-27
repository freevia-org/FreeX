using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Table Design ▸ Header Row. Measured against Excel: turning it off clears the header cells and
/// starts the table on its first data row (headerRowCount="0", no filter buttons); the column names
/// are kept. Turning it on writes the names back into the row above when that row is empty within
/// the table's columns, and otherwise inserts cells there, shifting the table's columns down.
/// </summary>
public sealed class SetStructuredTableHeaderRowCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly int _tableId;
    private readonly bool _showHeaderRow;
    private List<StructuredTableModel>? _previousTables;
    private Dictionary<CellAddress, Cell?>? _previousCells;
    private IWorkbookCommand? _insertCommand;

    public string Label => _showHeaderRow ? "Show Table Header Row" : "Hide Table Header Row";

    public SetStructuredTableHeaderRowCommand(SheetId sheetId, int tableId, bool showHeaderRow)
    {
        _sheetId = sheetId;
        _tableId = tableId;
        _showHeaderRow = showHeaderRow;
    }

    public static bool HasHeaderRow(StructuredTableModel table) => table.HeaderRowCount is null or > 0;

    public CommandOutcome Apply(ICommandContext ctx)
    {
        _previousTables = null;
        _previousCells = null;
        _insertCommand = null;

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtected(sheet) is { } protectedOutcome)
            return protectedOutcome;
        if (!CommandGuards.TryFindStructuredTable(sheet, _tableId, out var table))
            return CommandGuards.RejectStructuredTableNotFound();
        if (HasHeaderRow(table) == _showHeaderRow)
            return new CommandOutcome(true, AffectedCells: [table.Range.Start], IsNoOp: true);
        if (table.Columns.Count == 0)
            return CommandGuards.RejectStructuredTableHasNoColumns();

        return _showHeaderRow ? Show(ctx, sheet, table) : Hide(sheet, table);
    }

    public void Revert(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (_previousCells is not null)
        {
            foreach (var (address, cell) in _previousCells)
            {
                if (cell is null)
                    sheet.ClearCell(address);
                else
                    sheet.SetCell(address, cell);
            }
        }

        _insertCommand?.Revert(ctx);
        if (_previousTables is not null)
            ReplaceTables(sheet, _previousTables);

        _previousTables = null;
        _previousCells = null;
        _insertCommand = null;
    }

    private CommandOutcome Hide(Sheet sheet, StructuredTableModel table)
    {
        if (table.Range.RowCount <= 1)
            return new CommandOutcome(false, "Cannot hide the header row of a table with no data rows.");

        _previousTables = sheet.StructuredTables.ToList();
        _previousCells = [];
        var headerRow = table.Range.Start.Row;
        var cleared = new List<CellAddress>();
        for (var col = table.Range.Start.Col; col <= table.Range.End.Col; col++)
        {
            var address = new CellAddress(_sheetId, headerRow, col);
            _previousCells[address] = sheet.GetCell(headerRow, col)?.Clone();
            sheet.ClearCell(address);
            cleared.Add(address);
        }

        var range = new GridRange(
            new CellAddress(_sheetId, headerRow + 1, table.Range.Start.Col),
            table.Range.End);
        ReplaceTables(sheet, _previousTables.Select(t => t.Id == table.Id ? WithHeader(t, range, show: false) : t));
        return new CommandOutcome(true, AffectedCells: cleared);
    }

    private CommandOutcome Show(ICommandContext ctx, Sheet sheet, StructuredTableModel table)
    {
        _previousTables = sheet.StructuredTables.ToList();
        var start = table.Range.Start;
        var end = table.Range.End;
        uint headerRow;
        GridRange range;
        IEnumerable<StructuredTableModel> tables;

        if (start.Row > 1 && RowIsEmpty(sheet, start.Row - 1, start.Col, end.Col))
        {
            headerRow = start.Row - 1;
            range = new GridRange(new CellAddress(_sheetId, headerRow, start.Col), end);
            tables = _previousTables.Select(t => t.Id == table.Id ? WithHeader(t, range, show: true) : t);
        }
        else
        {
            if (end.Row >= CellAddress.MaxRow)
                return new CommandOutcome(false, "Cannot show the table header row below the last worksheet row.");

            headerRow = start.Row;
            var insertRange = new GridRange(
                new CellAddress(_sheetId, headerRow, start.Col),
                new CellAddress(_sheetId, headerRow, end.Col));
            _insertCommand = new InsertCellsCommand(_sheetId, insertRange, InsertCellsShiftDirection.Down)
            {
                AllowedStructuredTableId = table.Id,
                MoveContainedStructuredTables = true
            };
            var insertOutcome = _insertCommand.Apply(ctx);
            if (!insertOutcome.Success)
            {
                _insertCommand = null;
                _previousTables = null;
                return insertOutcome;
            }

            range = new GridRange(start, new CellAddress(_sheetId, end.Row + 1, end.Col));
            tables = _previousTables.Select(t =>
                t.Id == table.Id ? WithHeader(t, range, show: true)
                : IsWithinColumns(t, table) && t.Range.Start.Row >= headerRow ? WithRange(t, ShiftRows(t.Range, 1))
                : t);
        }

        _previousCells = [];
        var written = new List<CellAddress>();
        for (var index = 0; index < table.Columns.Count; index++)
        {
            var col = start.Col + (uint)index;
            var address = new CellAddress(_sheetId, headerRow, col);
            var existing = sheet.GetCell(headerRow, col);
            _previousCells[address] = existing?.Clone();
            var cell = Cell.FromValue(new TextValue(table.Columns[index].Name));
            if (existing?.StyleId is { } styleId)
                cell.StyleId = styleId;
            sheet.SetCell(address, cell);
            written.Add(address);
        }

        ReplaceTables(sheet, tables.ToList());
        return new CommandOutcome(true, AffectedCells: written);
    }

    private static bool RowIsEmpty(Sheet sheet, uint row, uint startCol, uint endCol)
    {
        for (var col = startCol; col <= endCol; col++)
        {
            if (sheet.GetValue(row, col) is not BlankValue)
                return false;
        }

        return true;
    }

    private static StructuredTableModel WithHeader(StructuredTableModel table, GridRange range, bool show) =>
        StructuredTableModel.FromCopyState(table.CaptureCopyState() with
        {
            Range = range,
            HeaderRowCount = show ? null : 0,
            // Excel hides the filter buttons with the header row and shows them again with it.
            HasAutoFilter = show,
            NativeAutoFilterAttributes = show ? table.NativeAutoFilterAttributes : null,
            NativeAutoFilterChildXmls = show ? table.NativeAutoFilterChildXmls : null,
            FilterColumns = show ? table.FilterColumns : []
        });

    private static StructuredTableModel WithRange(StructuredTableModel table, GridRange range) =>
        StructuredTableModel.FromCopyState(table.CaptureCopyState() with { Range = range });

    private static bool IsWithinColumns(StructuredTableModel table, StructuredTableModel target) =>
        table.Range.Start.Col >= target.Range.Start.Col && table.Range.End.Col <= target.Range.End.Col;

    private static GridRange ShiftRows(GridRange range, int offset) =>
        new(new CellAddress(range.Start.Sheet, (uint)(range.Start.Row + offset), range.Start.Col),
            new CellAddress(range.End.Sheet, (uint)(range.End.Row + offset), range.End.Col));

    private static void ReplaceTables(Sheet sheet, IEnumerable<StructuredTableModel> tables)
    {
        var list = tables.ToList();
        sheet.StructuredTables.Clear();
        sheet.StructuredTables.AddRange(list);
    }
}
