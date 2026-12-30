using Free.Shared.Shell;
using FreeX.App.Presentation.FormulaBar;
using FreeX.App.Presentation.GridInteraction;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation;

public enum ExcelWorksheetNavigationKey
{
    None,
    System,
    Other,
    Up,
    Down,
    Left,
    Right,
    Home,
    End,
    PageUp,
    PageDown,
    Enter,
    Tab
}

/// <summary>
/// Host-supplied inputs for <see cref="ExcelWorksheetNavigationPlanner.ResolveTarget"/>. Everything
/// that depends on the native toolkit (key/modifier conversion, viewport-derived page sizes, the
/// user's "After pressing Enter, move selection" option) is flattened into this value so the
/// key-to-target decision itself is portable and identical for the WPF and Avalonia shells.
/// </summary>
/// <param name="Modifiers">Held modifiers (Meta is folded into Control by the Avalonia mapper).</param>
/// <param name="EndMode">Whether Excel's sticky End mode is armed (read BEFORE the host clears it).</param>
/// <param name="PageRows">Rows per Page Up/Down step (visible scrollable rows less one, at least 1).</param>
/// <param name="PageColumns">Columns per Alt+Page Up/Down step (visible scrollable columns less one, at least 1).</param>
/// <param name="MoveSelectionAfterEnter">The "After pressing Enter, move selection" option; when false ready-mode Enter does not move.</param>
/// <param name="EnterDirection">The configured Enter direction; Shift+Enter moves the opposite way.</param>
/// <param name="SystemKey">WPF's <c>e.SystemKey</c> (the real key when Alt is held and the key is reported as System).</param>
public readonly record struct ExcelWorksheetNavigationRequest(
    FreeKeyModifiers Modifiers,
    bool EndMode,
    int PageRows,
    int PageColumns,
    bool MoveSelectionAfterEnter = true,
    FormulaEditorEnterDirection EnterDirection = FormulaEditorEnterDirection.Down,
    ExcelWorksheetNavigationKey SystemKey = ExcelWorksheetNavigationKey.None,
    uint? FrozenRows = null,
    uint? FrozenColumns = null);

/// <summary>
/// Result of <see cref="ExcelWorksheetNavigationPlanner.ResolveTarget"/>.
/// <paramref name="CycleKey"/> is non-null exactly for Enter/Tab (which move the active cell, never
/// extend the selection) and is the key to hand to
/// <see cref="GridSelectionNavigationPlanner.PlanCycle"/> for those two.
/// </summary>
public readonly record struct ExcelWorksheetNavigationResolution(
    CellAddress Target,
    GridSelectionCycleKey? CycleKey);

public static class ExcelWorksheetNavigationPlanner
{
    /// <summary>
    /// Enter after a run of Tab presses moves to the next row in the column where the run started,
    /// as in Excel (typing B1 Tab C1 Tab D1 Enter lands on B2, not A2).
    /// </summary>
    public static CellAddress GetEnterAfterTabTarget(CellAddress current, uint tabRunStartColumn,
        bool moveSelectionAfterEnter = true, Sheet? sheet = null)
    {
        if (!moveSelectionAfterEnter)
            return current;

        var target = new CellAddress(current.Sheet,
            (uint)Math.Min((long)CellAddress.MaxRow, (long)current.Row + 1), Math.Max(1u, tabRunStartColumn));
        // Returning to the start column must still skip hidden or filtered rows,
        // just like an ordinary Enter step.
        return AdjustTargetToVisible(sheet, current, target);
    }

    /// <summary>
    /// Updates the start column of the current Tab run: a Tab keeps the run's start (or starts a run
    /// at <paramref name="current"/>), any other navigation key ends the run.
    /// </summary>
    public static uint? NextTabRunStartColumn(bool isTab, uint? tabRunStartColumn, CellAddress current) =>
        isTab ? tabRunStartColumn ?? current.Col : null;

    /// <summary>
    /// The single "key -> target cell" decision shared by the WPF and Avalonia shells. Returns null
    /// when the key/modifier combination is not a worksheet navigation key (see
    /// <see cref="ShouldHandleWorksheetNavigationKey"/>). Plain arrow steps, Enter and Tab are all
    /// advanced past a merged block (<see cref="AdjustTargetPastMerge"/>) so the key press is never
    /// absorbed by a step that lands back inside the same merge (R51-render-merged-cell-edit-nav-3-1);
    /// Ctrl/End-mode data-boundary jumps, Home, Ctrl+End and paging are not. Ready-mode Enter honours
    /// the "After pressing Enter, move selection" option and direction (Shift reverses it), and does
    /// not move when the option is off, exactly like the in-edit commit path
    /// (<see cref="ExcelEditKeyPlanner.GetEnterTarget"/>; R82-app-keyboard-nav-5-1).
    /// Hosts keep selection cycling, protected-sheet skipping and the actual selection/scroll update
    /// because those depend on live selection state.
    /// </summary>
    public static ExcelWorksheetNavigationResolution? ResolveTarget(
        Sheet? sheet,
        SheetId sheetId,
        CellAddress current,
        ExcelWorksheetNavigationKey key,
        ExcelWorksheetNavigationRequest request)
    {
        var modifiers = request.Modifiers;
        if (!ShouldHandleWorksheetNavigationKey(key, request.SystemKey, modifiers, request.EndMode))
            return null;

        var effectiveKey = key is ExcelWorksheetNavigationKey.None or ExcelWorksheetNavigationKey.System
            ? request.SystemKey
            : key;
        var shiftHeld = (modifiers & FreeKeyModifiers.Shift) != 0;
        var ctrlHeld = (modifiers & FreeKeyModifiers.Control) != 0;
        // Arrow keys follow the displayed direction on a right-to-left worksheet.
        // Tab continues in worksheet column order.
        effectiveKey = ResolveSheetDirectionKey(sheet, effectiveKey);
        var useDataBoundary = ShouldUseDataBoundary(effectiveKey, modifiers, request.EndMode);
        var pageRows = Math.Max(1, request.PageRows);

        // Alt+PageUp/PageDown is a horizontal screen-page move; it wins over the vertical paging below.
        var target = GetHorizontalPageTarget(key, request.SystemKey, modifiers, current, request.PageColumns, sheet);

        target ??= effectiveKey switch
        {
            ExcelWorksheetNavigationKey.Up => useDataBoundary
                ? FindVerticalDataBoundary(sheet, current, -1)
                : AdjustTargetPastMerge(sheet, current, StepAddress(sheetId, current, -1, 0)),
            ExcelWorksheetNavigationKey.Down => useDataBoundary
                ? FindVerticalDataBoundary(sheet, current, +1)
                : AdjustTargetPastMerge(sheet, current, StepAddress(sheetId, current, 1, 0)),
            ExcelWorksheetNavigationKey.Left => useDataBoundary
                ? FindHorizontalDataBoundary(sheet, current, -1)
                : AdjustTargetPastMerge(sheet, current, StepAddress(sheetId, current, 0, -1)),
            ExcelWorksheetNavigationKey.Right => useDataBoundary
                ? FindHorizontalDataBoundary(sheet, current, +1)
                : AdjustTargetPastMerge(sheet, current, StepAddress(sheetId, current, 0, 1)),
            ExcelWorksheetNavigationKey.PageUp => StepVisiblePage(sheet, current, -pageRows, horizontal: false),
            ExcelWorksheetNavigationKey.PageDown => StepVisiblePage(sheet, current, pageRows, horizontal: false),
            // Includes the "End, Home" -> Ctrl+End jump and the frozen-pane origin for Ctrl+Home.
            ExcelWorksheetNavigationKey.Home => GetHomeTarget(sheet, sheetId, current, ctrlHeld, request.EndMode, request.FrozenRows, request.FrozenColumns),
            ExcelWorksheetNavigationKey.End => ctrlHeld ? GetCtrlEndCell(sheet, sheetId) : null,
            ExcelWorksheetNavigationKey.Enter => request.MoveSelectionAfterEnter
                ? AdjustTargetPastMerge(
                    sheet,
                    current,
                    ExcelEditKeyPlanner.GetEnterTarget(current, shiftHeld, request.EnterDirection))
                : current,
            ExcelWorksheetNavigationKey.Tab => AdjustTargetPastMerge(
                sheet,
                current,
                shiftHeld ? StepAddress(sheetId, current, 0, -1) : StepAddress(sheetId, current, 0, 1)),
            _ => null
        };

        if (target is not { } resolved)
            return null;

        // Plain steps and paging move across visible worksheet dimensions. Data-boundary
        // jumps and Home/End have their own destination rules.
        if (!useDataBoundary && effectiveKey is ExcelWorksheetNavigationKey.Up or ExcelWorksheetNavigationKey.Down or
            ExcelWorksheetNavigationKey.Left or ExcelWorksheetNavigationKey.Right or
            ExcelWorksheetNavigationKey.Enter or ExcelWorksheetNavigationKey.Tab or
            ExcelWorksheetNavigationKey.PageUp or ExcelWorksheetNavigationKey.PageDown)
        {
            resolved = AdjustTargetToVisible(sheet, current, resolved);
        }

        if (sheet is not null)
        {
            if (effectiveKey == ExcelWorksheetNavigationKey.Home && !request.EndMode)
                resolved = AdjustBoundaryToVisible(sheet, current, resolved, 1, ctrlHeld ? 1 : 0);
            else if (effectiveKey == ExcelWorksheetNavigationKey.End ||
                     (effectiveKey == ExcelWorksheetNavigationKey.Home && request.EndMode))
                resolved = AdjustBoundaryToVisible(sheet, current, resolved, -1, -1);
        }

        GridSelectionCycleKey? cycleKey = effectiveKey switch
        {
            ExcelWorksheetNavigationKey.Enter => GridSelectionCycleKey.Enter,
            ExcelWorksheetNavigationKey.Tab => GridSelectionCycleKey.Tab,
            _ => null
        };
        return new ExcelWorksheetNavigationResolution(resolved, cycleKey);
    }

    private static CellAddress AdjustBoundaryToVisible(
        Sheet sheet, CellAddress current, CellAddress target, int columnStep, int rowStep)
    {
        var row = rowStep == 0 ? target.Row : FindVisibleIndex(target.Row, rowStep, CellAddress.MaxRow, sheet.IsRowEffectivelyHidden);
        var col = columnStep == 0 ? target.Col : FindVisibleIndex(target.Col, columnStep, CellAddress.MaxCol, sheet.IsColEffectivelyHidden);
        return row is { } visibleRow && col is { } visibleCol
            ? new CellAddress(target.Sheet, visibleRow, visibleCol)
            : current;
    }

    /// <summary>Skips hidden dimensions in the direction of a step, stopping at the current cell at a sheet edge.</summary>
    public static CellAddress AdjustTargetToVisible(Sheet? sheet, CellAddress current, CellAddress target)
    {
        if (sheet is null || target == current)
            return target;

        var row = (long)target.Row;
        var col = (long)target.Col;
        var rowStep = Math.Sign(row - current.Row);
        var colStep = Math.Sign(col - current.Col);
        while (rowStep != 0 && sheet.IsRowEffectivelyHidden((uint)row))
        {
            row += rowStep;
            if (row is < 1 or > CellAddress.MaxRow)
                return current;
        }
        while (colStep != 0 && sheet.IsColEffectivelyHidden((uint)col))
        {
            col += colStep;
            if (col is < 1 or > CellAddress.MaxCol)
                return current;
        }
        return new CellAddress(target.Sheet, (uint)row, (uint)col);
    }

    private static CellAddress StepAddress(SheetId sheetId, CellAddress current, int rowDelta, int colDelta) =>
        new(
            sheetId,
            (uint)Math.Clamp((long)current.Row + rowDelta, 1, CellAddress.MaxRow),
            (uint)Math.Clamp((long)current.Col + colDelta, 1, CellAddress.MaxCol));

    // Page size is measured in visible viewport rows/columns. Hidden dimensions between
    // the start and destination must not consume any of that distance.
    private static CellAddress StepVisiblePage(Sheet? sheet, CellAddress current, int count, bool horizontal)
    {
        if (sheet is null || (horizontal
                ? sheet.HiddenCols.Count == 0 && sheet.GroupHiddenCols.Count == 0
                : sheet.HiddenRows.Count == 0 && sheet.FilterHiddenRows.Count == 0 && sheet.GroupHiddenRows.Count == 0))
        {
            return StepAddress(current.Sheet, current, horizontal ? 0 : count, horizontal ? count : 0);
        }

        var direction = Math.Sign(count);
        var index = horizontal ? current.Col : current.Row;
        var maximum = horizontal ? CellAddress.MaxCol : CellAddress.MaxRow;
        for (long remaining = Math.Abs((long)count); remaining > 0; remaining--)
        {
            var next = FindVisibleIndex((long)index + direction, direction, maximum,
                horizontal ? sheet.IsColEffectivelyHidden : sheet.IsRowEffectivelyHidden);
            if (next is null)
                break;
            index = next.Value;
        }

        return horizontal
            ? new CellAddress(current.Sheet, current.Row, index)
            : new CellAddress(current.Sheet, index, current.Col);
    }

    public static bool TryToggleEndMode(
        ExcelWorksheetNavigationKey key,
        FreeKeyModifiers modifiers,
        bool current,
        out bool next)
    {
        next = current;
        if (key != ExcelWorksheetNavigationKey.End || modifiers != FreeKeyModifiers.None)
            return false;

        next = !current;
        return true;
    }

    public static bool ShouldUseDataBoundary(
        ExcelWorksheetNavigationKey key,
        FreeKeyModifiers modifiers,
        bool endMode) =>
        (key is ExcelWorksheetNavigationKey.Up or ExcelWorksheetNavigationKey.Down or
            ExcelWorksheetNavigationKey.Left or ExcelWorksheetNavigationKey.Right) &&
        (endMode
            ? modifiers is FreeKeyModifiers.None or FreeKeyModifiers.Shift
            : modifiers is FreeKeyModifiers.Control or
                (FreeKeyModifiers.Control | FreeKeyModifiers.Shift));

    public static bool ShouldHandleWorksheetNavigationKey(
        ExcelWorksheetNavigationKey key,
        ExcelWorksheetNavigationKey systemKey,
        FreeKeyModifiers modifiers,
        bool endMode)
    {
        var effectiveKey = key is ExcelWorksheetNavigationKey.None or ExcelWorksheetNavigationKey.System ? systemKey : key;
        return effectiveKey switch
        {
            ExcelWorksheetNavigationKey.Up or ExcelWorksheetNavigationKey.Down or
                ExcelWorksheetNavigationKey.Left or ExcelWorksheetNavigationKey.Right =>
                endMode
                    ? modifiers is FreeKeyModifiers.None or FreeKeyModifiers.Shift
                    : modifiers is FreeKeyModifiers.None or FreeKeyModifiers.Shift or
                        FreeKeyModifiers.Control or
                        (FreeKeyModifiers.Control | FreeKeyModifiers.Shift),
            ExcelWorksheetNavigationKey.Home =>
                modifiers is FreeKeyModifiers.None or FreeKeyModifiers.Shift or
                    FreeKeyModifiers.Control or
                    (FreeKeyModifiers.Control | FreeKeyModifiers.Shift),
            ExcelWorksheetNavigationKey.End =>
                modifiers is FreeKeyModifiers.Control or
                    (FreeKeyModifiers.Control | FreeKeyModifiers.Shift),
            ExcelWorksheetNavigationKey.PageUp or ExcelWorksheetNavigationKey.PageDown =>
                modifiers is FreeKeyModifiers.None or FreeKeyModifiers.Shift or
                    FreeKeyModifiers.Alt or
                    (FreeKeyModifiers.Alt | FreeKeyModifiers.Shift),
            ExcelWorksheetNavigationKey.Enter or ExcelWorksheetNavigationKey.Tab =>
                modifiers is FreeKeyModifiers.None or FreeKeyModifiers.Shift,
            _ => false
        };
    }

    public static CellAddress? GetHorizontalPageTarget(
        ExcelWorksheetNavigationKey key,
        ExcelWorksheetNavigationKey systemKey,
        FreeKeyModifiers modifiers,
        CellAddress current,
        int pageSize,
        Sheet? sheet = null)
    {
        if (modifiers is not FreeKeyModifiers.Alt and not
            (FreeKeyModifiers.Alt | FreeKeyModifiers.Shift))
        {
            return null;
        }

        var effectiveKey = key is ExcelWorksheetNavigationKey.None or ExcelWorksheetNavigationKey.System ? systemKey : key;
        return effectiveKey switch
        {
            ExcelWorksheetNavigationKey.PageDown => StepVisiblePage(sheet, current, Math.Max(1, pageSize), horizontal: true),
            ExcelWorksheetNavigationKey.PageUp => StepVisiblePage(sheet, current, -Math.Max(1, pageSize), horizontal: true),
            _ => null
        };
    }

    public static CellAddress FindVerticalDataBoundary(Sheet? sheet, CellAddress current, int rowDirection)
    {
        if (!CellHasData(sheet, current.Row, current.Col))
            return FindVerticalDataBoundaryFromBlank(sheet, current, rowDirection);

        var row = current.Row;
        while (true)
        {
            var next = FindVisibleIndex((long)row + rowDirection, rowDirection, CellAddress.MaxRow,
                sheet is null ? _ => false : sheet.IsRowEffectivelyHidden);
            if (next is null)
                break;
            if (!CellHasData(sheet, next.Value, current.Col))
                return row == current.Row
                    ? FindVerticalDataBoundaryFromBlank(sheet, new CellAddress(current.Sheet, next.Value, current.Col), rowDirection)
                    : new CellAddress(current.Sheet, row, current.Col);
            row = next.Value;
        }

        return new CellAddress(current.Sheet, row, current.Col);
    }

    public static CellAddress FindHorizontalDataBoundary(Sheet? sheet, CellAddress current, int columnDirection)
    {
        if (!CellHasData(sheet, current.Row, current.Col))
            return FindHorizontalDataBoundaryFromBlank(sheet, current, columnDirection);

        var col = current.Col;
        while (true)
        {
            var next = FindVisibleIndex((long)col + columnDirection, columnDirection, CellAddress.MaxCol,
                sheet is null ? _ => false : sheet.IsColEffectivelyHidden);
            if (next is null)
                break;
            if (!CellHasData(sheet, current.Row, next.Value))
                return col == current.Col
                    ? FindHorizontalDataBoundaryFromBlank(sheet, new CellAddress(current.Sheet, current.Row, next.Value), columnDirection)
                    : new CellAddress(current.Sheet, current.Row, col);
            col = next.Value;
        }

        return new CellAddress(current.Sheet, current.Row, col);
    }

    private static uint? FindVisibleIndex(long start, int direction, uint maximum, Func<uint, bool> isHidden)
    {
        if (direction is not (1 or -1))
            throw new ArgumentOutOfRangeException(nameof(direction));
        for (var index = start; index >= 1 && index <= maximum; index += direction)
            if (!isHidden((uint)index))
                return (uint)index;
        return null;
    }

    public static CellAddress GetCtrlEndCell(Sheet? sheet, SheetId sheetId)
    {
        var usedRangeEnd = sheet?.GetUsedRange()?.End;
        return usedRangeEnd ?? new CellAddress(sheetId, 1, 1);
    }

    /// <summary>
    /// Home's target cell. Excel's Ctrl+Home jumps to the top-left cell of the *scrollable*
    /// region -- the first unfrozen row/column -- rather than always to A1 once panes are frozen;
    /// plain Home (no Ctrl) moves to column A of the current row regardless of freeze
    /// (R52-render-scroll-viewport-nav-3-1). When End's sticky mode is active, "End, Home"
    /// reproduces Ctrl+End instead -- jumping to the last used cell on the worksheet -- matching
    /// how "End, &lt;arrow&gt;" reproduces Ctrl+&lt;arrow&gt; (R82-app-keyboard-nav-5-2).
    /// </summary>
    public static CellAddress GetHomeTarget(Sheet? sheet, SheetId sheetId, CellAddress current, bool ctrlHeld, bool endMode, uint? frozenRows = null, uint? frozenColumns = null)
    {
        if (endMode)
            return GetCtrlEndCell(sheet, sheetId);

        if (!ctrlHeld)
            return new CellAddress(sheetId, current.Row, 1u);

        var firstUnfrozenRow = (frozenRows ?? sheet?.FrozenRows ?? 0) + 1;
        var firstUnfrozenCol = (frozenColumns ?? sheet?.FrozenCols ?? 0) + 1;
        return new CellAddress(sheetId, firstUnfrozenRow, firstUnfrozenCol);
    }

    /// <summary>
    /// When <paramref name="from"/> (the cell that was just being edited) belongs to a merged
    /// region and the plain +1/-1 step in <paramref name="next"/> still lands inside that same
    /// merge, advances past the merge's far edge in the direction of travel instead. Without this,
    /// Enter/Tab from inside a merge spanning more than one row/column recomputes "next" from the
    /// merge's own top-left anchor (selecting a cell always collapses the selection to the merge's
    /// bounds), so a plain current+1 still falls inside the same merge and the cursor never
    /// advances -- unlike Excel, which always steps past the whole merged block.
    /// </summary>
    public static CellAddress AdjustTargetPastMerge(Sheet? sheet, CellAddress from, CellAddress next)
    {
        if (sheet is not { MergedRegions.Count: > 0 } || sheet.GetMergeRegion(from) is not { } merge)
            return next;

        if (!merge.Contains(next))
            return next;

        var row = next.Row;
        var col = next.Col;
        if (next.Row != from.Row)
        {
            row = next.Row > from.Row
                ? Math.Min(merge.End.Row + 1, CellAddress.MaxRow)
                : (merge.Start.Row > 1 ? merge.Start.Row - 1 : 1u);
        }
        else if (next.Col != from.Col)
        {
            col = next.Col > from.Col
                ? Math.Min(merge.End.Col + 1, CellAddress.MaxCol)
                : (merge.Start.Col > 1 ? merge.Start.Col - 1 : 1u);
        }

        return new CellAddress(next.Sheet, row, col);
    }

    /// <summary>
    /// Resolves an Arrow, Enter, Tab, Home, End, Page Up, or Page Down target on a protected
    /// sheet, skipping cells that the workbook protection policy does not allow the user to
    /// select. Other navigation keys retain their original target. Returns null when no
    /// selectable cell remains before the sheet edge.
    /// </summary>
    public static CellAddress? ResolveProtectedSheetTarget(
        Workbook workbook,
        Sheet sheet,
        CellAddress target,
        ExcelWorksheetNavigationKey key,
        bool shiftHeld,
        FormulaEditorEnterDirection enterDirection = FormulaEditorEnterDirection.Down)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);

        if (!sheet.IsProtected ||
            GetProtectedNavigationStep(ResolveSheetDirectionKey(sheet, key), shiftHeld, enterDirection) is not { } step ||
            (!sheet.IsRowEffectivelyHidden(target.Row) && !sheet.IsColEffectivelyHidden(target.Col) &&
             CommandGuards.CanSelectCell(workbook, sheet, target)))
        {
            return target;
        }

        var candidate = target;
        // The direction of travel cannot escape a hidden perpendicular dimension.
        if ((step.RowStep == 0 && sheet.IsRowEffectivelyHidden(candidate.Row)) ||
            (step.ColStep == 0 && sheet.IsColEffectivelyHidden(candidate.Col)))
            return null;

        // A locked cell can be followed by an unlocked cell in a hidden or filtered
        // dimension. Such a cell is still unreachable by keyboard navigation.
        while (sheet.IsRowEffectivelyHidden(candidate.Row) || sheet.IsColEffectivelyHidden(candidate.Col) ||
               !CommandGuards.CanSelectCell(workbook, sheet, candidate))
        {
            var nextRow = (long)candidate.Row + step.RowStep;
            var nextCol = (long)candidate.Col + step.ColStep;
            if (nextRow is < 1 or > CellAddress.MaxRow || nextCol is < 1 or > CellAddress.MaxCol)
                return null;

            candidate = new CellAddress(candidate.Sheet, (uint)nextRow, (uint)nextCol);
        }

        return candidate;
    }

    private static bool CellHasData(Sheet? sheet, uint row, uint col)
    {
        if (sheet is null)
            return false;

        // A formula occupies the cell even before its cached result is calculated.
        if (sheet.GetCell(row, col)?.HasFormula == true)
            return true;

        var value = sheet.GetValue(new CellAddress(sheet.Id, row, col));
        return value is not null and not BlankValue;
    }

    private static ExcelWorksheetNavigationKey ResolveSheetDirectionKey(
        Sheet? sheet, ExcelWorksheetNavigationKey key) =>
        sheet?.IsRightToLeft == true
            ? key switch
            {
                ExcelWorksheetNavigationKey.Left => ExcelWorksheetNavigationKey.Right,
                ExcelWorksheetNavigationKey.Right => ExcelWorksheetNavigationKey.Left,
                _ => key
            }
            : key;

    private static (int RowStep, int ColStep)? GetProtectedNavigationStep(
        ExcelWorksheetNavigationKey key,
        bool shiftHeld,
        FormulaEditorEnterDirection enterDirection) =>
        key switch
        {
            ExcelWorksheetNavigationKey.Up => (-1, 0),
            ExcelWorksheetNavigationKey.Down => (1, 0),
            ExcelWorksheetNavigationKey.Left => (0, -1),
            ExcelWorksheetNavigationKey.Right => (0, 1),
            ExcelWorksheetNavigationKey.Enter => EnterStep(enterDirection, shiftHeld),
            ExcelWorksheetNavigationKey.Tab => shiftHeld ? (0, -1) : (0, 1),
            // Home/Ctrl+Home land at the leftmost (and, with Ctrl, topmost) reachable cell, so a
            // locked landing cell is skipped by continuing rightward -- away from the left edge
            // the jump aimed for and back toward the rest of the row -- mirroring how Right
            // already skips a locked cell in that same direction.
            ExcelWorksheetNavigationKey.Home => (0, 1),
            // Ctrl+End (the only End variant reaching protected navigation -- plain End only
            // arms sticky End-mode) lands at the bottom-right of the used range, so a locked
            // landing cell is skipped by continuing leftward, the mirror image of Home.
            ExcelWorksheetNavigationKey.End => (0, -1),
            ExcelWorksheetNavigationKey.PageUp => (-1, 0),
            ExcelWorksheetNavigationKey.PageDown => (1, 0),
            _ => null
        };

    private static (int RowStep, int ColStep) EnterStep(FormulaEditorEnterDirection direction, bool reverse)
    {
        var (row, col) = direction switch
        {
            FormulaEditorEnterDirection.Up => (-1, 0),
            FormulaEditorEnterDirection.Right => (0, 1),
            FormulaEditorEnterDirection.Left => (0, -1),
            _ => (1, 0)
        };
        return reverse ? (-row, -col) : (row, col);
    }

    private static CellAddress FindVerticalDataBoundaryFromBlank(Sheet? sheet, CellAddress current, int rowDirection)
    {
        if (sheet is null)
        {
            return new CellAddress(
                current.Sheet,
                rowDirection > 0 ? CellAddress.MaxRow : 1,
                current.Col);
        }

        uint? targetRow = null;
        foreach (var address in sheet.EnumerateValueBearingCells().Concat(sheet.EnumerateFormulaCells()))
        {
            if (address.Col != current.Col || sheet.IsRowEffectivelyHidden(address.Row))
                continue;

            if (rowDirection > 0)
            {
                if (address.Row <= current.Row)
                    continue;

                if (targetRow is null || address.Row < targetRow.Value)
                    targetRow = address.Row;
            }
            else
            {
                if (address.Row >= current.Row)
                    continue;

                if (targetRow is null || address.Row > targetRow.Value)
                    targetRow = address.Row;
            }
        }

        return new CellAddress(
            current.Sheet,
            targetRow ?? FindVisibleIndex(rowDirection > 0 ? CellAddress.MaxRow : 1, -rowDirection,
                CellAddress.MaxRow, sheet.IsRowEffectivelyHidden) ?? current.Row,
            current.Col);
    }

    private static CellAddress FindHorizontalDataBoundaryFromBlank(Sheet? sheet, CellAddress current, int columnDirection)
    {
        if (sheet is null)
        {
            return new CellAddress(
                current.Sheet,
                current.Row,
                columnDirection > 0 ? CellAddress.MaxCol : 1);
        }

        uint? targetColumn = null;
        foreach (var address in sheet.EnumerateValueBearingCells().Concat(sheet.EnumerateFormulaCells()))
        {
            if (address.Row != current.Row || sheet.IsColEffectivelyHidden(address.Col))
                continue;

            if (columnDirection > 0)
            {
                if (address.Col <= current.Col)
                    continue;

                if (targetColumn is null || address.Col < targetColumn.Value)
                    targetColumn = address.Col;
            }
            else
            {
                if (address.Col >= current.Col)
                    continue;

                if (targetColumn is null || address.Col > targetColumn.Value)
                    targetColumn = address.Col;
            }
        }

        return new CellAddress(
            current.Sheet,
            current.Row,
            targetColumn ?? FindVisibleIndex(columnDirection > 0 ? CellAddress.MaxCol : 1, -columnDirection,
                CellAddress.MaxCol, sheet.IsColEffectivelyHidden) ?? current.Col);
    }
}
