using System.Collections;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.GridInteraction;

public enum GridSelectionCycleKey
{
    Enter,
    Tab
}

public readonly record struct GridSelectionCyclePlan(
    CellAddress Target,
    int SourceAreaIndex,
    int TargetAreaIndex,
    bool WrappedWithinArea,
    bool MovedToAnotherArea,
    bool WrappedAcrossSelection);

public readonly record struct GridSelectionEditCommitMove(CellAddress Target, bool CycledWithinSelection);

/// <summary>
/// Portable selection policy for Enter/Tab cycling, whole-row/column construction, disjoint-area
/// accumulation, and the live Name Box projection shown during a drag. Native hosts retain key
/// conversion, focus, scrolling, redraw, and application of the resulting selection plan.
/// </summary>
public static class GridSelectionNavigationPlanner
{
    /// <summary>
    /// R139-freex-cell-editing-edit-commit-collapses-range-selection: Enter/Tab (and their Shift
    /// variants) that commit an in-cell/formula-bar edit must CYCLE the active cell within a
    /// pre-existing multi-cell selection -- wrapping at the far end back to the start -- exactly
    /// like Excel and like the ready-mode Enter/Tab handler. It must NOT collapse the selection to
    /// the plain <paramref name="fallbackTarget"/> move, which is what happened before this fix.
    /// Arrow-key commits (the inline editor's commit-on-arrow path, and the formula bar's
    /// Up/Down/PageUp/PageDown fallback) are ordinary navigation, not range-cycling, so this only
    /// cycles when <paramref name="cycleKey"/> is non-null (the physical key was Enter or Tab);
    /// every other key -- and any Enter/Tab where there is no eligible multi-cell selection to cycle
    /// within (a single selected cell, or a single selected merged region) -- returns the fallback
    /// unchanged. The host moves the active cell WITHIN the selection when
    /// <see cref="GridSelectionEditCommitMove.CycledWithinSelection"/> is true and otherwise applies
    /// its own plain active-cell move to <see cref="GridSelectionEditCommitMove.Target"/>.
    /// </summary>
    public static GridSelectionEditCommitMove PlanEditCommitMove(
        Sheet? sheet,
        GridRange? primaryRange,
        IReadOnlyList<GridRange>? selectedAreas,
        CellAddress current,
        GridSelectionCycleKey? cycleKey,
        bool forward,
        CellAddress fallbackTarget,
        Workbook? workbook = null)
    {
        var cyclePlan = cycleKey is { } key
            ? workbook is null
                ? PlanCycle(sheet, primaryRange, selectedAreas, current, key, forward)
                : PlanSelectableCycle(workbook, sheet, primaryRange, selectedAreas, current, key, forward)
            : null;

        return cyclePlan is { } cycle
            ? new GridSelectionEditCommitMove(cycle.Target, CycledWithinSelection: true)
            : new GridSelectionEditCommitMove(fallbackTarget, CycledWithinSelection: false);
    }

    public static GridSelectionCyclePlan? PlanCycle(
        Sheet? sheet,
        GridRange? primaryRange,
        IReadOnlyList<GridRange>? selectedAreas,
        CellAddress current,
        GridSelectionCycleKey key,
        bool forward)
    {
        var first = PlanCycleCore(sheet, primaryRange, selectedAreas, current, key, forward);
        if (first is not { } cycle || sheet is null || sheet.MergedRegions.Count == 0)
            return first;

        // A merged cell is visited once, at its top-left address. Traversing its covered
        // cells individually can leave the active cell inside the merge or repeatedly
        // normalize it back to the same anchor.
        var next = cycle;
        var visited = new HashSet<CellAddress>();
        while (sheet.GetMergeRegion(next.Target) is { } merge && next.Target != merge.Start)
        {
            if (!visited.Add(next.Target))
                return cycle with { Target = current };
            var area = selectedAreas is { Count: > 0 }
                ? selectedAreas[next.TargetAreaIndex]
                : primaryRange!.Value;
            var cursor = SkipCoveredMerge(next.Target, merge, area, key, forward);
            if (cursor == merge.Start && area.Contains(cursor))
                return next with { Target = cursor };
            if (PlanCycleCore(sheet, primaryRange, selectedAreas, cursor, key, forward) is not { } following)
                return cycle with { Target = current };
            next = following with
            {
                SourceAreaIndex = cycle.SourceAreaIndex,
                WrappedWithinArea = next.WrappedWithinArea || following.WrappedWithinArea,
                MovedToAnotherArea = following.TargetAreaIndex != cycle.SourceAreaIndex,
                WrappedAcrossSelection = next.WrappedAcrossSelection || following.WrappedAcrossSelection
            };
        }
        return next;
    }

    private static CellAddress SkipCoveredMerge(
        CellAddress target, GridRange merge, GridRange area, GridSelectionCycleKey key, bool forward)
    {
        var coversWidth = merge.Start.Col <= area.Start.Col && merge.End.Col >= area.End.Col;
        var coversHeight = merge.Start.Row <= area.Start.Row && merge.End.Row >= area.End.Row;
        if (key == GridSelectionCycleKey.Tab)
        {
            var row = coversWidth
                ? forward ? Math.Min(merge.End.Row, area.End.Row) : Math.Max(merge.Start.Row, area.Start.Row)
                : target.Row;
            var col = forward ? Math.Min(merge.End.Col, area.End.Col) : Math.Max(merge.Start.Col, area.Start.Col);
            return new CellAddress(target.Sheet, row, col);
        }

        var column = coversHeight
            ? forward ? Math.Min(merge.End.Col, area.End.Col) : Math.Max(merge.Start.Col, area.Start.Col)
            : target.Col;
        var r = forward ? Math.Min(merge.End.Row, area.End.Row) : Math.Max(merge.Start.Row, area.Start.Row);
        return new CellAddress(target.Sheet, r, column);
    }

    private static GridSelectionCyclePlan? PlanCycleCore(
        Sheet? sheet,
        GridRange? primaryRange,
        IReadOnlyList<GridRange>? selectedAreas,
        CellAddress current,
        GridSelectionCycleKey key,
        bool forward)
    {
        IReadOnlyList<GridRange>? areas = selectedAreas is { Count: > 0 }
            ? selectedAreas
            : primaryRange is { } range
                ? [range]
                : null;
        if (areas is null || !IsEligibleForCycle(sheet, areas))
            return null;

        var sourceAreaIndex = FindContainingAreaIndex(areas, current);
        if (sourceAreaIndex < 0)
            sourceAreaIndex = areas.Count - 1;

        if (sheet is not null &&
            (sheet.HiddenRows.Count > 0 || sheet.FilterHiddenRows.Count > 0 || sheet.GroupHiddenRows.Count > 0 ||
             sheet.HiddenCols.Count > 0 || sheet.GroupHiddenCols.Count > 0))
        {
            return PlanVisibleCycle(sheet, areas, sourceAreaIndex, current, key, forward);
        }

        var target = AdvanceWithinArea(
            areas[sourceAreaIndex],
            current,
            key,
            forward,
            out var wrappedWithinArea);
        var targetAreaIndex = sourceAreaIndex;
        var movedToAnotherArea = false;
        var wrappedAcrossSelection = false;

        if (wrappedWithinArea && areas.Count > 1)
        {
            targetAreaIndex = WrapIndex(sourceAreaIndex + (forward ? 1 : -1), areas.Count);
            target = forward ? areas[targetAreaIndex].Start : areas[targetAreaIndex].End;
            movedToAnotherArea = true;
            wrappedAcrossSelection = forward
                ? sourceAreaIndex == areas.Count - 1
                : sourceAreaIndex == 0;
        }

        return new GridSelectionCyclePlan(
            target,
            sourceAreaIndex,
            targetAreaIndex,
            wrappedWithinArea,
            movedToAnotherArea,
            wrappedAcrossSelection);
    }

    private static GridSelectionCyclePlan PlanVisibleCycle(
        Sheet sheet, IReadOnlyList<GridRange> areas, int sourceIndex, CellAddress current,
        GridSelectionCycleKey key, bool forward)
    {
        var step = forward ? 1 : -1;
        for (var offset = 0; offset <= areas.Count; offset++)
        {
            var index = WrapIndex(sourceIndex + offset * step, areas.Count);
            var area = areas[index];
            var firstRow = FindVisibleIndex(area.Start.Row, area.End.Row, 1, sheet.IsRowEffectivelyHidden);
            var lastRow = FindVisibleIndex(area.End.Row, area.Start.Row, -1, sheet.IsRowEffectivelyHidden);
            var firstCol = FindVisibleIndex(area.Start.Col, area.End.Col, 1, sheet.IsColEffectivelyHidden);
            var lastCol = FindVisibleIndex(area.End.Col, area.Start.Col, -1, sheet.IsColEffectivelyHidden);
            if (firstRow is null || lastRow is null || firstCol is null || lastCol is null)
                continue;

            CellAddress? target = null;
            if (offset == 0 && area.Contains(current))
            {
                if (key == GridSelectionCycleKey.Tab)
                {
                    if (!sheet.IsRowEffectivelyHidden(current.Row))
                    {
                        var col = FindVisibleIndex((long)current.Col + step,
                            forward ? area.End.Col : area.Start.Col, step, sheet.IsColEffectivelyHidden);
                        if (col is not null) target = new CellAddress(sheet.Id, current.Row, col.Value);
                    }
                    if (target is null)
                    {
                        var row = FindVisibleIndex((long)current.Row + step,
                            forward ? area.End.Row : area.Start.Row, step, sheet.IsRowEffectivelyHidden);
                        if (row is not null) target = new CellAddress(sheet.Id, row.Value, (forward ? firstCol : lastCol).Value);
                    }
                }
                else
                {
                    if (!sheet.IsColEffectivelyHidden(current.Col))
                    {
                        var row = FindVisibleIndex((long)current.Row + step,
                            forward ? area.End.Row : area.Start.Row, step, sheet.IsRowEffectivelyHidden);
                        if (row is not null) target = new CellAddress(sheet.Id, row.Value, current.Col);
                    }
                    if (target is null)
                    {
                        var col = FindVisibleIndex((long)current.Col + step,
                            forward ? area.End.Col : area.Start.Col, step, sheet.IsColEffectivelyHidden);
                        if (col is not null) target = new CellAddress(sheet.Id, (forward ? firstRow : lastRow).Value, col.Value);
                    }
                }
                if (target is null) continue;
            }
            else
            {
                target = new CellAddress(sheet.Id, (forward ? firstRow : lastRow).Value, (forward ? firstCol : lastCol).Value);
            }

            var moved = index != sourceIndex;
            var wrapped = forward ? sourceIndex + offset >= areas.Count : sourceIndex - offset < 0;
            return new GridSelectionCyclePlan(target.Value, sourceIndex, index, offset > 0, moved, wrapped);
        }

        return new GridSelectionCyclePlan(current, sourceIndex, sourceIndex, true, false, true);
    }

    private static uint? FindVisibleIndex(long start, long end, int step, Func<uint, bool> isHidden)
    {
        for (var index = start; step > 0 ? index <= end : index >= end; index += step)
        {
            if (index is < 1 or > CellAddress.MaxRow)
                return null;
            if (!isHidden((uint)index))
                return (uint)index;
        }
        return null;
    }

    /// <summary>Cycles within the selection while respecting protected-sheet selection permissions.</summary>
    public static GridSelectionCyclePlan? PlanSelectableCycle(
        Workbook workbook, Sheet? sheet, GridRange? primaryRange, IReadOnlyList<GridRange>? selectedAreas,
        CellAddress current, GridSelectionCycleKey key, bool forward)
    {
        var first = PlanCycle(sheet, primaryRange, selectedAreas, current, key, forward);
        if (first is not { } cycle || sheet is not { IsProtected: true } ||
            CommandGuards.CanSelectCell(workbook, sheet, cycle.Target))
            return first;

        var areas = selectedAreas is { Count: > 0 } ? selectedAreas : [primaryRange!.Value];
        // When the default style cannot be selected, only explicitly styled cells can qualify.
        // Search those cells directly so a whole-column selection does not scan every row.
        var defaultLocked = workbook.GetStyle(StyleId.Default).Locked;
        var defaultSelectable = sheet.ProtectionPermissions.Contains(defaultLocked
            ? SheetProtectionPermission.SelectLockedCells : SheetProtectionPermission.SelectUnlockedCells);
        if (!defaultSelectable)
        {
            if (!sheet.ProtectionPermissions.Contains(SheetProtectionPermission.SelectLockedCells) &&
                !sheet.ProtectionPermissions.Contains(SheetProtectionPermission.SelectUnlockedCells))
                return cycle with { Target = current };
            (int Area, uint Major, uint Minor) Order(int area, CellAddress address) => key == GridSelectionCycleKey.Tab
                ? (area, address.Row, address.Col) : (area, address.Col, address.Row);
            var originArea = FindContainingAreaIndex(areas, current);
            var origin = Order(originArea < 0 ? areas.Count - 1 : originArea, current);
            CellAddress? best = null;
            (int Area, uint Major, uint Minor) bestOrder = default;
            var bestAfter = false;
            bool Consider(CellAddress address)
            {
                var area = FindContainingAreaIndex(areas, address);
                if (area < 0 || sheet.IsRowEffectivelyHidden(address.Row) || sheet.IsColEffectivelyHidden(address.Col) ||
                    sheet.GetMergeRegion(address) is { } merge && merge.Start != address ||
                    !CommandGuards.CanSelectCell(workbook, sheet, address)) return false;
                var order = Order(area, address);
                var after = forward ? order.CompareTo(origin) > 0 : order.CompareTo(origin) < 0;
                if (best is null || (after && !bestAfter) || (after == bestAfter &&
                    (forward ? order.CompareTo(bestOrder) < 0 : order.CompareTo(bestOrder) > 0)))
                {
                    best = address;
                    bestOrder = order;
                    bestAfter = after;
                }
                return true;
            }
            foreach (var (address, _) in sheet.EnumerateCells()) Consider(address);
            if (sheet.TryGetCompressedStyleOnlyRuns(out var runs))
            {
                foreach (var run in runs)
                foreach (var area in areas)
                {
                    if (run.Row < area.Start.Row || run.Row > area.End.Row) continue;
                    var start = Math.Max(run.StartCol, area.Start.Col);
                    var end = Math.Min(run.EndCol, area.End.Col);
                    if (start > end) continue;
                    if (sheet.IsRowEffectivelyHidden(run.Row)) continue;

                    // Endpoints and the current column can be hidden, covered by a merge,
                    // or overridden by a locked cell. Find the nearest selectable cells
                    // on both sides of the traversal boundary within this run.
                    void Find(long from, long to, int step)
                    {
                        for (var col = from; step > 0 ? col <= to : col >= to; col += step)
                            if (Consider(new CellAddress(sheet.Id, run.Row, (uint)col)))
                                break;
                    }
                    Find(start, end, 1);
                    Find(end, start, -1);
                    if (current.Col >= start && current.Col <= end)
                    {
                        if (current.Col < end) Find((long)current.Col + 1, end, 1);
                        if (current.Col > start) Find((long)current.Col - 1, start, -1);
                        Consider(new CellAddress(sheet.Id, run.Row, current.Col));
                    }
                }
            }
            else
            {
                foreach (var area in areas)
                    foreach (var (position, _) in sheet.GetStyleOnlyEntries(area))
                        Consider(new CellAddress(sheet.Id, position.Row, position.Col));
            }
            // Row and column styles can unlock cells without any cell-level entries.
            // Search each inherited line near the traversal boundary and at its ends.
            // Cell styles and row styles take precedence, so resolve every candidate
            // through Consider rather than assuming the inherited style applies.
            bool StyleSelectable(StyleId style) => sheet.ProtectionPermissions.Contains(
                workbook.GetStyle(style).Locked
                    ? SheetProtectionPermission.SelectLockedCells
                    : SheetProtectionPermission.SelectUnlockedCells);

            void FindInheritedLine(GridRange area, uint fixedIndex, bool rowLine)
            {
                var start = rowLine ? area.Start.Col : area.Start.Row;
                var end = rowLine ? area.End.Col : area.End.Row;
                var pivot = rowLine ? current.Col : current.Row;
                void Find(long from, long to, int step)
                {
                    for (var index = from; step > 0 ? index <= to : index >= to; index += step)
                    {
                        var i = (uint)index;
                        if (!rowLine && sheet.RowStyles.ContainsKey(i))
                            continue; // Row styles are searched separately.
                        var address = rowLine
                            ? new CellAddress(sheet.Id, fixedIndex, i)
                            : new CellAddress(sheet.Id, i, fixedIndex);
                        if (Consider(address)) break;
                    }
                }
                Find(start, end, 1);
                Find(end, start, -1);
                if (pivot >= start && pivot <= end)
                {
                    Find(pivot, end, 1);
                    Find(pivot, start, -1);
                    if (pivot < end) Find((long)pivot + 1, end, 1);
                    if (pivot > start) Find((long)pivot - 1, start, -1);
                }
            }

            foreach (var (row, style) in sheet.RowStyles)
            {
                if (sheet.IsRowEffectivelyHidden(row) || !StyleSelectable(style)) continue;
                foreach (var area in areas)
                    if (row >= area.Start.Row && row <= area.End.Row)
                        FindInheritedLine(area, row, rowLine: true);
            }
            foreach (var (col, style) in sheet.ColumnStyles)
            {
                if (sheet.IsColEffectivelyHidden(col) || !StyleSelectable(style)) continue;
                foreach (var area in areas)
                    if (col >= area.Start.Col && col <= area.End.Col)
                        FindInheritedLine(area, col, rowLine: false);
            }

            return best is { } target
                ? cycle with { Target = target, TargetAreaIndex = bestOrder.Area,
                    MovedToAnotherArea = bestOrder.Area != originArea, WrappedAcrossSelection = !bestAfter }
                : cycle with { Target = current };
        }

        var next = cycle;
        var visited = new HashSet<CellAddress> { cycle.Target };
        while (true)
        {
            var following = PlanCycle(sheet, primaryRange, selectedAreas, next.Target, key, forward)!.Value;
            if (!visited.Add(following.Target)) return cycle with { Target = current };
            next = following with
            {
                SourceAreaIndex = cycle.SourceAreaIndex,
                WrappedWithinArea = next.WrappedWithinArea || following.WrappedWithinArea,
                MovedToAnotherArea = following.TargetAreaIndex != cycle.SourceAreaIndex,
                WrappedAcrossSelection = next.WrappedAcrossSelection || following.WrappedAcrossSelection
            };
            if (CommandGuards.CanSelectCell(workbook, sheet, next.Target)) return next;
        }
    }

    public static GridRange CreateWholeRowsRange(SheetId sheetId, uint anchorRow, uint targetRow) =>
        new(
            new CellAddress(sheetId, Math.Min(anchorRow, targetRow), 1),
            new CellAddress(sheetId, Math.Max(anchorRow, targetRow), CellAddress.MaxCol));

    public static GridRange CreateWholeColumnsRange(SheetId sheetId, uint anchorCol, uint targetCol) =>
        new(
            new CellAddress(sheetId, 1, Math.Min(anchorCol, targetCol)),
            new CellAddress(sheetId, CellAddress.MaxRow, Math.Max(anchorCol, targetCol)));

    public static GridRange CreateWholeGridRange(SheetId sheetId) =>
        new(
            new CellAddress(sheetId, 1, 1),
            new CellAddress(sheetId, CellAddress.MaxRow, CellAddress.MaxCol));

    public static IReadOnlyList<GridRange> AppendDisjointSelectionArea(
        IReadOnlyList<GridRange>? selectedAreas,
        GridRange? currentPrimaryRange,
        GridRange newArea) =>
        UpdateDisjointSelectionAreas(selectedAreas, currentPrimaryRange, newArea, startNewArea: true);

    /// <summary>
    /// Starts a fresh disjoint area or replaces the last area while a Ctrl+drag continues. The
    /// returned list remains mutable behind its read-only contract so repeated drag updates avoid
    /// allocating and copying the complete area list on every pointer move.
    /// </summary>
    public static IReadOnlyList<GridRange> UpdateDisjointSelectionAreas(
        IReadOnlyList<GridRange>? selectedAreas,
        GridRange? currentPrimaryRange,
        GridRange activeArea,
        bool startNewArea)
    {
        var areas = selectedAreas as MutableSelectionAreas ??
            (selectedAreas is { Count: > 0 }
                ? new MutableSelectionAreas(selectedAreas)
                : currentPrimaryRange is { } seed
                    ? new MutableSelectionAreas(seed)
                    : new MutableSelectionAreas([]));

        if (!startNewArea && areas.Count > 0)
            areas.ReplaceLast(activeArea);
        else
            areas.Add(activeArea);

        return areas;
    }

    public static string FormatDragDimensionText(GridRange range)
    {
        var rowCount = range.End.Row - range.Start.Row + 1;
        var colCount = range.End.Col - range.Start.Col + 1;
        return $"{rowCount}R x {colCount}C";
    }

    private static bool IsEligibleForCycle(Sheet? sheet, IReadOnlyList<GridRange> areas) =>
        areas.Count > 1 ||
        (areas.Count == 1 &&
         areas[0].Start != areas[0].End &&
         !IsSingleMergedCellRange(sheet, areas[0]));

    private static bool IsSingleMergedCellRange(Sheet? sheet, GridRange range) =>
        sheet is { MergedRegions.Count: > 0 } &&
        sheet.GetMergeRegion(range.Start) is { } merge &&
        merge.Start == range.Start &&
        merge.End == range.End;

    private static int FindContainingAreaIndex(IReadOnlyList<GridRange> areas, CellAddress cell)
    {
        for (var index = 0; index < areas.Count; index++)
        {
            if (areas[index].Contains(cell))
                return index;
        }

        return -1;
    }

    private static CellAddress AdvanceWithinArea(
        GridRange range,
        CellAddress current,
        GridSelectionCycleKey key,
        bool forward,
        out bool wrappedPastEnd)
    {
        var minRow = range.Start.Row;
        var maxRow = range.End.Row;
        var minCol = range.Start.Col;
        var maxCol = range.End.Col;
        var row = Math.Clamp(current.Row, minRow, maxRow);
        var col = Math.Clamp(current.Col, minCol, maxCol);

        wrappedPastEnd = forward
            ? row == maxRow && col == maxCol
            : row == minRow && col == minCol;

        if (key == GridSelectionCycleKey.Tab)
        {
            if (forward)
            {
                if (col < maxCol)
                    col++;
                else
                {
                    col = minCol;
                    row = row < maxRow ? row + 1 : minRow;
                }
            }
            else if (col > minCol)
            {
                col--;
            }
            else
            {
                col = maxCol;
                row = row > minRow ? row - 1 : maxRow;
            }
        }
        else if (forward)
        {
            if (row < maxRow)
                row++;
            else
            {
                row = minRow;
                col = col < maxCol ? col + 1 : minCol;
            }
        }
        else if (row > minRow)
        {
            row--;
        }
        else
        {
            row = maxRow;
            col = col > minCol ? col - 1 : maxCol;
        }

        return new CellAddress(range.Start.Sheet, row, col);
    }

    private static int WrapIndex(int index, int count) => ((index % count) + count) % count;

    private sealed class MutableSelectionAreas : IReadOnlyList<GridRange>
    {
        private GridRange[] _areas;

        public MutableSelectionAreas(GridRange area)
        {
            _areas = [area];
            Count = 1;
        }

        public MutableSelectionAreas(IReadOnlyList<GridRange> areas)
        {
            Count = areas.Count;
            _areas = new GridRange[Math.Max(Count, 1)];
            for (var index = 0; index < Count; index++)
                _areas[index] = areas[index];
        }

        public int Count { get; private set; }

        public GridRange this[int index] => _areas[index];

        public void ReplaceLast(GridRange area)
        {
            if (Count == 0)
            {
                Add(area);
                return;
            }

            _areas[Count - 1] = area;
        }

        public void Add(GridRange area)
        {
            if (Count == _areas.Length)
                Array.Resize(ref _areas, Math.Max(Count * 2, 1));

            _areas[Count++] = area;
        }

        public IEnumerator<GridRange> GetEnumerator()
        {
            for (var index = 0; index < Count; index++)
                yield return _areas[index];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
