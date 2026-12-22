using System.Globalization;
using System.Text;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public sealed class RefreshStructuredTableTotalsCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly int _tableId;
    private readonly Dictionary<CellAddress, Cell?> _previousCells = [];

    public string Label => "Refresh Table Totals";

    public RefreshStructuredTableTotalsCommand(SheetId sheetId, int tableId)
    {
        _sheetId = sheetId;
        _tableId = tableId;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtected(sheet) is { } protectedOutcome)
            return protectedOutcome;

        if (!CommandGuards.TryFindStructuredTable(sheet, _tableId, out var table))
            return CommandGuards.RejectStructuredTableNotFound();
        if (!table.TotalsRowShown)
            return new CommandOutcome(false, "Table totals row is not shown.");
        if (table.Columns.Count == 0)
            return CommandGuards.RejectStructuredTableHasNoColumns();

        _previousCells.Clear();
        var totalsRow = table.Range.End.Row;
        var affectedCells = new List<CellAddress>(table.Columns.Count);
        for (var index = 0; index < table.Columns.Count; index++)
        {
            var address = new CellAddress(_sheetId, totalsRow, table.Range.Start.Col + (uint)index);
            affectedCells.Add(address);
            var oldCell = sheet.GetCell(address.Row, address.Col);
            _previousCells[address] = oldCell?.Clone();

            // R124: preserve the destination cell's pre-existing formatting (totals-row banding,
            // custom number format, bold, borders, ...) instead of silently resetting it to
            // StyleId.Default via Cell.FromFormula/Cell.FromValue's default construction --
            // matching PropagateCalculatedColumnCommand.Apply's fix for the identical bug class
            // (Commands.cs ~530-536) and EditCellsCommand.Apply's guard for a direct user edit
            // (Commands.cs ~110-117). Without this, growing a table (auto-expand, which relocates
            // the totals row via ResizeStructuredTableCommand with no restyle follow-up) or
            // re-showing a hidden totals row wipes any styling already sitting on that cell --
            // including formatting loaded straight from an Excel-authored totalsRowFunction table.
            var existingStyleId = oldCell?.StyleId ?? sheet.GetStyleOnly(address.Row, address.Col);

            if (ResolveTotalsCell(sheet, table, index) is { } cell)
            {
                if (existingStyleId is { } styleId)
                    cell.StyleId = styleId;
                sheet.SetCell(address, cell);
            }
            else if (existingStyleId is { } blankStyleId)
            {
                var blank = Cell.FromValue(BlankValue.Instance);
                blank.StyleId = blankStyleId;
                sheet.SetCell(address, blank);
            }
            else
            {
                sheet.SetCell(address, BlankValue.Instance);
            }
        }

        // r240: this command rewrites every totals cell from the current data, so refreshing
        // a table whose data has not moved writes back exactly what is there. _previousCells
        // is its only undo snapshot, so consulting it is the whole of the question.
        if (NothingChanged(sheet))
            return new CommandOutcome(true, IsNoOp: true);

        return new CommandOutcome(true, AffectedCells: affectedCells);
    }

    /// <summary>
    /// r240: whether the refresh left every totals cell as it found it. _previousCells is this
    /// command's only undo snapshot, so per the r237 invariant it is also the whole of what
    /// has to be compared.
    /// </summary>
    private bool NothingChanged(Sheet sheet) =>
        _previousCells.All(entry =>
            CellEditCompanionSnapshot.SameCellOrAbsent(sheet, entry.Key, entry.Value));

    public void Revert(ICommandContext ctx)
    {
        if (_previousCells.Count == 0)
            return;

        var sheet = ctx.GetSheet(_sheetId);
        foreach (var (address, cell) in _previousCells)
        {
            if (cell is null)
                sheet.ClearCell(address.Row, address.Col);
            else
                sheet.SetCell(address, cell);
        }
        _previousCells.Clear();
    }

    // P106: Excel's table totals row is always backed by a live =SUBTOTAL(10x,[Column]) formula for
    // every built-in totalsRowFunction (never a static constant) — the 100-series function numbers
    // make SUBTOTAL itself skip manually/filter/group-hidden rows at evaluation time, so no separate
    // hidden-row-aware aggregation is needed here anymore. Writing a formula (instead of a
    // precomputed NumberValue) also keeps the total live across future data edits and recalcs
    // correctly even when it is regenerated before FillGrownCalculatedColumns's newly written
    // formula cells have been recalculated (their cached Values are still blank at that point; a
    // static aggregate computed then would freeze at a wrong, stale number forever).
    private static readonly Dictionary<string, int> TotalsRowFunctionSubtotalNumbers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["average"] = 101,
        ["avg"] = 101,
        ["count"] = 103,
        ["countnums"] = 102,
        ["max"] = 104,
        ["min"] = 105,
        ["stddev"] = 107,
        ["sum"] = 109,
        ["var"] = 110,
    };

    private static Cell? ResolveTotalsCell(Sheet sheet, StructuredTableModel table, int columnIndex)
    {
        var column = table.Columns[columnIndex];
        if (!string.IsNullOrWhiteSpace(column.TotalsRowLabel))
            return Cell.FromValue(new TextValue(column.TotalsRowLabel));
        if (!string.IsNullOrWhiteSpace(column.TotalsRowFormula))
            return Cell.FromFormula(column.TotalsRowFormula);
        if (string.IsNullOrWhiteSpace(column.TotalsRowFunction))
            return null;

        var function = column.TotalsRowFunction.Trim();
        if (!TotalsRowFunctionSubtotalNumbers.TryGetValue(function, out var subtotalNumber))
            return null;

        // R94: an ordinary header-cell edit renames a table column in Excel semantics but only
        // ever updates the sheet cell text -- nothing syncs StructuredTableColumnModel.Name back
        // to match (see StructuredReferenceResolver.ColumnHeaderText for the same gap on the
        // resolve side). Regenerating this cell's own SUBTOTAL(...) reference against the
        // possibly-stale stored Name would silently write a formula that resolves to #NAME? the
        // moment it's recalculated, even though the header the user sees is fine. Mirror the
        // resolver's live-header-first lookup so a freshly (re)generated totals formula always
        // spells the column exactly as it currently reads on the sheet.
        var liveColumnName = ColumnHeaderText(sheet, table, columnIndex);

        // R151-fmlstructuredref-totals-duplicate-header: there is no dedicated "rename table
        // column" command -- an ordinary EditCellsCommand edit to a header cell is enough, and
        // nothing validates the new text against the table's other live header texts (unlike real
        // Excel, which refuses to create a duplicate column name). So the sheet can genuinely end
        // up with two columns sharing one live header. StructuredReferenceResolver.FindColumnIndex
        // then walks table.Columns in order and returns the FIRST column whose live header text
        // matches a selector -- it has no way to know which column a given formula actually lives
        // under -- so an unqualified SUBTOTAL(n,[<name>]) regenerated for a LATER column whose
        // header now duplicates an EARLIER column's would silently resolve back to that earlier
        // column and report its aggregate instead of this column's own.
        //
        // B4-fmlstructuredref-totals-formerowner-reclaim: FindColumnIndex is not a single
        // first-match-wins pass -- its R141 second pass lets a column reclaim a selector by its
        // STORED (pre-rename) Name even when no column's CURRENT live header text collides with
        // this one at all. E.g. column A was "Sales", live-renamed to "Revenue" (stored Name still
        // "Sales"); column B was "Region", live-renamed to reuse the text "Sales". No two columns'
        // live header texts match each other right now (A shows "Revenue", B shows "Sales"), so a
        // check that only compares live header text across columns sees nothing wrong. But
        // FindColumnIndex("Sales") does NOT return B: B is the liveMatch, yet B's own stored Name
        // ("Region") no longer equals its live text ("Sales"), so pass one's immediate-return
        // shortcut does not apply to B; pass two then finds A first, because A's stored Name
        // ("Sales") still equals the searched text while A's own live text differs from that stored
        // Name (a "former owner" by R141's rule) -- so B's regenerated SUBTOTAL(n,[Sales]) would
        // silently resolve to A's data at evaluation time. ResolvesToOwnColumn below mirrors BOTH
        // of FindColumnIndex's passes (not just its first) so this check agrees with what the
        // resolver will actually do, whether the collision comes from an earlier column's current
        // live text (pass one) or from a former owner's stored Name (pass two). A column that
        // FindColumnIndex would actually resolve back to itself is unaffected either way: its
        // formula must stay the plain structured reference (changing it would be an unrelated,
        // unrequested formula-text change). Only a column FindColumnIndex would NOT resolve back to
        // itself needs to address its data body directly by cell range instead of by
        // (ambiguous-for-it) name -- unambiguous regardless of the collision, and still fully live
        // (SUBTOTAL recalculates from the range's current cell values exactly as it would from a
        // structured reference).
        if (!ResolvesToOwnColumn(sheet, table, columnIndex, liveColumnName) &&
            ColumnDataBodyRange(sheet, table, columnIndex) is { } dataBodyRange)
        {
            return Cell.FromFormula($"SUBTOTAL({subtotalNumber.ToString(CultureInfo.InvariantCulture)},{dataBodyRange})");
        }

        var escapedColumnName = EscapeStructuredReferenceColumnName(liveColumnName);
        return Cell.FromFormula($"SUBTOTAL({subtotalNumber.ToString(CultureInfo.InvariantCulture)},[{escapedColumnName}])");
    }

    // Mirrors StructuredReferenceResolver.FindColumnIndex's two passes exactly (see that method's
    // own comments for the full rationale of each), so this predicate agrees with what the resolver
    // will actually do when this column's own regenerated formula is later evaluated:
    //   Pass 1 -- first column (in order) whose live header text equals liveColumnName wins
    //             immediately IF that column's own stored Name still equals its own live text
    //             (it was never renamed, so it is the unambiguous canonical owner).
    //   Pass 2 -- otherwise, the first column (in order, regardless of position relative to
    //             columnIndex) whose stored Name was renamed away from its own current live text
    //             AND whose stored Name equals liveColumnName reclaims the selector as its
    //             "former owner".
    //   Fallback -- the pass-1 liveMatch (possibly columnIndex itself) if neither above applies.
    private static bool ResolvesToOwnColumn(Sheet sheet, StructuredTableModel table, int columnIndex, string liveColumnName)
    {
        var liveMatch = -1;
        for (var index = 0; index < table.Columns.Count; index++)
        {
            if (string.Equals(ColumnHeaderText(sheet, table, index), liveColumnName, StringComparison.OrdinalIgnoreCase))
            {
                liveMatch = index;
                break;
            }
        }

        if (liveMatch >= 0 &&
            string.Equals(table.Columns[liveMatch].Name, ColumnHeaderText(sheet, table, liveMatch), StringComparison.OrdinalIgnoreCase))
        {
            return liveMatch == columnIndex;
        }

        for (var index = 0; index < table.Columns.Count; index++)
        {
            var storedName = table.Columns[index].Name;
            if (!string.Equals(storedName, ColumnHeaderText(sheet, table, index), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(storedName, liveColumnName, StringComparison.OrdinalIgnoreCase))
                return index == columnIndex;
        }

        return liveMatch == columnIndex;
    }

    // Mirrors StructuredReferenceResolver's private DataBodyRange, narrowed to a single column:
    // the data-body rows run from just below the header row through the row immediately above the
    // totals row. Callers only reach here when the totals row is shown (Apply already checked
    // table.TotalsRowShown), so the totals row itself is always table.Range.End.Row.
    private static GridRange? ColumnDataBodyRange(Sheet sheet, StructuredTableModel table, int columnIndex)
    {
        var headerRowCount = (uint)Math.Clamp(table.HeaderRowCount ?? 1, 0, checked((int)table.Range.RowCount));
        var startRow = table.Range.Start.Row + headerRowCount;
        var endRow = table.Range.End.Row - 1;
        if (startRow > endRow)
            return null;

        var col = table.Range.Start.Col + (uint)columnIndex;
        return new GridRange(new CellAddress(sheet.Id, startRow, col), new CellAddress(sheet.Id, endRow, col));
    }

    // Mirrors StructuredReferenceResolver.ColumnHeaderText: resolves the column's EFFECTIVE
    // name using the live header-row cell text when one exists, falling back to the stored
    // model name for a headerless table or a blank header cell.
    private static string ColumnHeaderText(Sheet sheet, StructuredTableModel table, int columnIndex)
    {
        var storedName = table.Columns[columnIndex].Name;
        if (table.HeaderRowCount is 0)
            return storedName;

        var headerCol = table.Range.Start.Col + (uint)columnIndex;
        return sheet.GetCell(table.Range.Start.Row, headerCol)?.Value is TextValue { Value.Length: > 0 } text
            ? text.Value
            : storedName;
    }

    // R12-xlsx-tables-3: a column header containing '[', ']', '#', or an apostrophe must have each
    // such character individually escaped with a leading apostrophe, or FreeX's own formula lexer
    // (see FreeX.Core.Formula.Lexer.ReadStructuredReferenceSelectorSlow) either mis-parses the
    // selector (an unescaped '[' opens a nested/combined-selector bracket group it can never close)
    // or StructuredReferenceResolver.FindColumnIndex simply fails to match the literal header text,
    // leaving the totals cell's SUBTOTAL formula resolving to #NAME?. Escaping only ']' (the
    // previous behavior) left '[' and '#' broken.
    private static readonly char[] StructuredReferenceEscapableChars = ['[', ']', '#', '\''];

    private static string EscapeStructuredReferenceColumnName(string columnName)
    {
        if (columnName.AsSpan().IndexOfAny(StructuredReferenceEscapableChars) < 0)
            return columnName;

        var builder = new StringBuilder(columnName.Length + 4);
        foreach (var ch in columnName)
        {
            if (ch is '[' or ']' or '#' or '\'')
                builder.Append('\'');
            builder.Append(ch);
        }

        return builder.ToString();
    }
}

public sealed class SetStructuredTableTotalsRowCommand : IWorkbookCommand
{
    private readonly SheetId _sheetId;
    private readonly int _tableId;
    private readonly bool _showTotalsRow;
    private List<StructuredTableModel>? _previousTables;
    private IWorkbookCommand? _rowCommand;
    private RefreshStructuredTableTotalsCommand? _refreshCommand;

    public string Label => _showTotalsRow ? "Show Table Totals Row" : "Hide Table Totals Row";

    public SetStructuredTableTotalsRowCommand(SheetId sheetId, int tableId, bool showTotalsRow)
    {
        _sheetId = sheetId;
        _tableId = tableId;
        _showTotalsRow = showTotalsRow;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        _previousTables = null;
        _rowCommand = null;
        _refreshCommand = null;

        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectIfProtected(sheet) is { } protectedOutcome)
            return protectedOutcome;

        if (!CommandGuards.TryFindStructuredTable(sheet, _tableId, out var table))
            return CommandGuards.RejectStructuredTableNotFound();
        // r226: same correction as ApplyStructuredTableFiltersCommand. r208 recorded this as sound
        // because "the planner adds it only when the value differs, and both shells pass the
        // negation" -- which may well be true of today's callers, but the command also checks for
        // itself and then said nothing. The caller gate and the command's own check are two
        // defences; recording the first as the reason left the second silently useless.
        if (table.TotalsRowShown == _showTotalsRow)
            return new CommandOutcome(true, AffectedCells: [table.Range.End], IsNoOp: true);
        if (table.Columns.Count == 0)
            return CommandGuards.RejectStructuredTableHasNoColumns();

        return _showTotalsRow
            ? ShowTotalsRow(ctx, sheet, table)
            : HideTotalsRow(ctx, sheet, table);
    }

    public void Revert(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        _refreshCommand?.Revert(ctx);
        _rowCommand?.Revert(ctx);

        if (_previousTables is not null)
            RestoreStructuredTables(sheet, _previousTables);

        _refreshCommand = null;
        _rowCommand = null;
        _previousTables = null;
    }

    private CommandOutcome ShowTotalsRow(ICommandContext ctx, Sheet sheet, StructuredTableModel table)
    {
        if (table.Range.End.Row >= CellAddress.MaxRow)
            return new CommandOutcome(false, "Cannot show table totals row below the last worksheet row.");

        var insertRow = table.Range.End.Row + 1;
        if (sheet.StructuredTables.Any(candidate => candidate.Id != table.Id &&
            IsWithinShiftedColumns(candidate, table) && candidate.Range.Start.Row >= insertRow &&
            candidate.Range.End.Row == CellAddress.MaxRow))
            return new CommandOutcome(false, "Cannot show table totals row: another table would move past the last worksheet row.");

        _previousTables = sheet.StructuredTables.ToList();
        // Excel shifts cells in the table's columns when showing totals. Cells beside
        // the table, including those on the same worksheet rows, stay in place.
        var totalsRange = new GridRange(
            new CellAddress(_sheetId, insertRow, table.Range.Start.Col),
            new CellAddress(_sheetId, insertRow, table.Range.End.Col));
        _rowCommand = new InsertCellsCommand(_sheetId, totalsRange, InsertCellsShiftDirection.Down)
        {
            AllowedStructuredTableId = table.Id,
            MoveContainedStructuredTables = true
        };
        var insertOutcome = _rowCommand.Apply(ctx);
        if (!insertOutcome.Success)
            return insertOutcome;

        ReplaceStructuredTables(sheet, BuildTablesAfterInsert(_previousTables, table, insertRow, DefaultTotalsColumns(sheet, table)));

        _refreshCommand = new RefreshStructuredTableTotalsCommand(_sheetId, table.Id);
        var refreshOutcome = _refreshCommand.Apply(ctx);
        if (!refreshOutcome.Success)
        {
            Revert(ctx);
            return refreshOutcome;
        }

        // Report the whole new row: the SUBTOTAL formulas sit in later columns and would otherwise
        // keep showing 0 until the next full recalculation.
        var totalsRowCells = new List<CellAddress>();
        for (var col = table.Range.Start.Col; col <= table.Range.End.Col; col++)
            totalsRowCells.Add(new CellAddress(_sheetId, insertRow, col));
        return new CommandOutcome(true, AffectedCells: totalsRowCells);
    }

    private CommandOutcome HideTotalsRow(ICommandContext ctx, Sheet sheet, StructuredTableModel table)
    {
        if (table.Range.End.Row <= table.Range.Start.Row)
            return new CommandOutcome(false, "Cannot hide the only row in a table.");

        var totalsRow = table.Range.End.Row;
        _previousTables = sheet.StructuredTables.ToList();

        // Real Excel captures whatever is actually in the totals-row cell (a recognized SUBTOTAL
        // aggregate, a custom formula, a label, or blank) back into the column's totals definition
        // before hiding the row, so re-showing it later reproduces the user's last edit instead of
        // reverting to a stale totalsRowFunction. Capture from the live sheet cells here, while the
        // totals row still exists, and use the reconciled columns only for what re-appears after
        // delete — _previousTables (used by Revert) stays the untouched pre-hide snapshot.
        var reconciledColumns = CaptureManualTotalsEdits(sheet, table);
        var tablesForDelete = _previousTables
            .Select(t => t.Id == table.Id ? CopyWith(t, t.Range, columnsOverride: reconciledColumns) : t)
            .ToList();

        var totalsRange = new GridRange(
            new CellAddress(_sheetId, totalsRow, table.Range.Start.Col),
            new CellAddress(_sheetId, totalsRow, table.Range.End.Col));
        _rowCommand = new DeleteCellsCommand(_sheetId, totalsRange, DeleteCellsShiftDirection.Up)
        {
            AllowedStructuredTableId = table.Id,
            MoveContainedStructuredTables = true
        };
        var deleteOutcome = _rowCommand.Apply(ctx);
        if (!deleteOutcome.Success)
            return deleteOutcome;

        ReplaceStructuredTables(sheet, BuildTablesAfterDelete(tablesForDelete, table, totalsRow));
        return new CommandOutcome(true, AffectedCells: [new CellAddress(_sheetId, totalsRow, table.Range.Start.Col)]);
    }

    private static List<StructuredTableColumnModel> CaptureManualTotalsEdits(Sheet sheet, StructuredTableModel table)
    {
        var totalsRow = table.Range.End.Row;
        var columns = new List<StructuredTableColumnModel>(table.Columns.Count);
        for (var index = 0; index < table.Columns.Count; index++)
        {
            var column = table.Columns[index];
            var cell = sheet.GetCell(totalsRow, table.Range.Start.Col + (uint)index);
            columns.Add(ReconcileColumnFromTotalsCell(column, cell));
        }
        return columns;
    }

    private static readonly Dictionary<int, string> SubtotalNumberToTotalsRowFunction = new()
    {
        [101] = "average",
        [102] = "countNums",
        [103] = "count",
        [104] = "max",
        [105] = "min",
        [107] = "stdDev",
        [109] = "sum",
        [110] = "var",
    };

    private static readonly System.Text.RegularExpressions.Regex SubtotalTotalsFormulaPattern = new(
        @"^SUBTOTAL\(\s*(\d+)\s*,\s*\[.*\]\s*\)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Reconciles a column's persisted totals definition against what is actually sitting in the
    /// totals-row cell right now: a recognized <c>SUBTOTAL(n,[Column])</c> aggregate maps back to the
    /// matching <see cref="StructuredTableColumnModel.TotalsRowFunction"/>, any other formula becomes
    /// a custom <see cref="StructuredTableColumnModel.TotalsRowFormula"/>, plain text becomes
    /// <see cref="StructuredTableColumnModel.TotalsRowLabel"/>, and a blank cell clears all three —
    /// matching Excel's behavior of updating the column's totals kind immediately when the totals
    /// cell is edited directly.
    /// </summary>
    private static StructuredTableColumnModel ReconcileColumnFromTotalsCell(StructuredTableColumnModel column, Cell? cell)
    {
        if (cell is null || (!cell.HasFormula && cell.Value is BlankValue))
            return column with { TotalsRowLabel = null, TotalsRowFunction = null, TotalsRowFormula = null };

        if (cell.HasFormula)
        {
            var formulaText = cell.FormulaText!;
            var match = SubtotalTotalsFormulaPattern.Match(formulaText.Trim());
            if (match.Success
                && int.TryParse(match.Groups[1].Value, out var subtotalNumber)
                && SubtotalNumberToTotalsRowFunction.TryGetValue(subtotalNumber, out var functionName))
            {
                return column with { TotalsRowFunction = functionName, TotalsRowFormula = null, TotalsRowLabel = null };
            }

            // ECMA-376 18.3.1.90: a totals-row formula that isn't one of the recognized built-in
            // SUBTOTAL(n,[Column]) aggregates gets totalsRowFunction="custom" written alongside
            // totalsRowFormula, the same way real Excel always serializes a directly-typed custom
            // total. Leaving TotalsRowFunction null here produced a <totalsRowFormula> with no
            // totalsRowFunction attribute at all -- a shape Excel itself never writes.
            return column with { TotalsRowFormula = formulaText, TotalsRowFunction = "custom", TotalsRowLabel = null };
        }

        if (cell.Value is TextValue text)
            return column with { TotalsRowLabel = text.Value, TotalsRowFunction = null, TotalsRowFormula = null };

        // R78-io-table-listobject-5-2: a literal, non-text scalar (a plain number, boolean, date
        // serial, or error) typed directly into the totals cell has no OOXML totals-row slot of its
        // own -- totalsRowLabel is string-only (ECMA-376 18.3.1.90) and totalsRowFunction only covers
        // the built-in SUBTOTAL aggregates plus "custom" for an explicit formula. Round it through the
        // same custom-formula slot the non-SUBTOTAL formula branch above uses, storing the literal's
        // own text as a trivial constant formula, so ResolveTotalsCell's Cell.FromFormula(...)
        // reconstructs the identical value on re-show instead of silently discarding it via the
        // all-null fallback below (previously the only outcome for every scalar but text).
        if (cell.Value is not BlankValue && FormatLiteralTotalsFormula(cell.Value) is { } literalFormula)
            return column with { TotalsRowFormula = literalFormula, TotalsRowFunction = "custom", TotalsRowLabel = null };

        return column with { TotalsRowLabel = null, TotalsRowFunction = null, TotalsRowFormula = null };
    }

    private static string? FormatLiteralTotalsFormula(ScalarValue value) =>
        value switch
        {
            NumberValue number => number.Value.ToString(CultureInfo.InvariantCulture),
            DateTimeValue dateTime => dateTime.Value.ToString(CultureInfo.InvariantCulture),
            BoolValue boolean => boolean.Value ? "TRUE" : "FALSE",
            ErrorValue error => error.Code,
            _ => null
        };

    private static IEnumerable<StructuredTableModel> BuildTablesAfterInsert(
        IReadOnlyList<StructuredTableModel> tables,
        StructuredTableModel target,
        uint insertRow,
        IReadOnlyList<StructuredTableColumnModel>? targetColumns = null)
    {
        foreach (var table in tables)
        {
            if (table.Id == target.Id)
            {
                yield return CopyWith(
                    table,
                    new GridRange(
                        table.Range.Start,
                        new CellAddress(table.Range.End.Sheet, table.Range.End.Row + 1, table.Range.End.Col)),
                    totalsRowShown: true,
                    totalsRowCount: 1,
                    updateTotalsRowCount: true,
                    columnsOverride: targetColumns);
                continue;
            }

            yield return IsWithinShiftedColumns(table, target) && table.Range.Start.Row >= insertRow
                ? CopyWith(table, ShiftTableRows(table.Range, 1))
                : table;
        }
    }

    private static IEnumerable<StructuredTableModel> BuildTablesAfterDelete(
        IReadOnlyList<StructuredTableModel> tables,
        StructuredTableModel target,
        uint deletedRow)
    {
        foreach (var table in tables)
        {
            if (table.Id == target.Id)
            {
                yield return CopyWith(
                    table,
                    new GridRange(
                        table.Range.Start,
                        new CellAddress(table.Range.End.Sheet, table.Range.End.Row - 1, table.Range.End.Col)),
                    totalsRowShown: false,
                    totalsRowCount: 0,
                    updateTotalsRowCount: true);
                continue;
            }

            yield return IsWithinShiftedColumns(table, target) && table.Range.Start.Row > deletedRow
                ? CopyWith(table, ShiftTableRows(table.Range, -1))
                : table;
        }
    }

    private static bool IsWithinShiftedColumns(StructuredTableModel table, StructuredTableModel target) =>
        table.Range.Start.Col >= target.Range.Start.Col && table.Range.End.Col <= target.Range.End.Col;

    private static GridRange ShiftTableRows(GridRange range, int offset) =>
        new(new CellAddress(range.Start.Sheet, (uint)(range.Start.Row + offset), range.Start.Col),
            new CellAddress(range.End.Sheet, (uint)(range.End.Row + offset), range.End.Col));

    /// <summary>
    /// Measured against Excel: turning the totals row on for a table that has never had one puts the
    /// label "Total" in the first column and, in the last column, SUBTOTAL(109) when that column's data
    /// is numeric (numbers, dates, numeric formulas) or SUBTOTAL(103) otherwise (text, booleans, mixed
    /// or empty). A one-column table gets just the function. A table whose columns already carry any
    /// totals definition (e.g. re-showing a hidden row, or one loaded from a file) is left alone.
    /// </summary>
    private static IReadOnlyList<StructuredTableColumnModel>? DefaultTotalsColumns(Sheet sheet, StructuredTableModel table)
    {
        if (table.Columns.Count == 0 ||
            table.Columns.Any(c => !string.IsNullOrWhiteSpace(c.TotalsRowLabel) ||
                                   !string.IsNullOrWhiteSpace(c.TotalsRowFunction) ||
                                   !string.IsNullOrWhiteSpace(c.TotalsRowFormula)))
        {
            return null;
        }

        var columns = table.Columns.ToList();
        var last = columns.Count - 1;
        var headerRows = (uint)Math.Clamp(table.HeaderRowCount ?? 1, 0, checked((int)table.Range.RowCount));
        var anyNumber = false;
        var anyOther = false;
        var col = table.Range.Start.Col + (uint)last;
        for (var row = table.Range.Start.Row + headerRows; row <= table.Range.End.Row; row++)
        {
            switch (sheet.GetValue(row, col))
            {
                case NumberValue:
                    anyNumber = true;
                    break;
                case BlankValue:
                    break;
                default:
                    anyOther = true;
                    break;
            }
        }

        columns[last] = columns[last] with { TotalsRowFunction = anyNumber && !anyOther ? "sum" : "count" };
        if (last > 0)
            columns[0] = columns[0] with { TotalsRowLabel = "Total" };
        return columns;
    }

    private static StructuredTableModel CopyWith(
        StructuredTableModel table,
        GridRange range,
        bool? totalsRowShown = null,
        int? totalsRowCount = null,
        bool updateTotalsRowCount = false,
        IReadOnlyList<StructuredTableColumnModel>? columnsOverride = null)
    {
        var state = table.CaptureCopyState() with
        {
            Range = range,
            TotalsRowShown = totalsRowShown ?? table.TotalsRowShown,
            TotalsRowCount = updateTotalsRowCount ? totalsRowCount : table.TotalsRowCount,
            Columns = columnsOverride ?? table.Columns
        };
        return StructuredTableModel.FromCopyState(state);
    }

    private static void ReplaceStructuredTables(Sheet sheet, IEnumerable<StructuredTableModel> tables)
    {
        sheet.StructuredTables.Clear();
        sheet.StructuredTables.AddRange(tables);
    }

    private static void RestoreStructuredTables(Sheet sheet, IReadOnlyList<StructuredTableModel> tables)
    {
        sheet.StructuredTables.Clear();
        sheet.StructuredTables.AddRange(tables);
    }
}
