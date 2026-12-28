using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.GridInteraction;

public readonly record struct SelectionAreaMove(GridRange Area, CellAddress Target);

/// <summary>Moves between the areas of a noncontiguous selection in selection order.</summary>
public static class SelectionAreaNavigator
{
    public static SelectionAreaMove? GetAdjacent(
        Workbook workbook, Sheet? sheet, GridRange primary, IReadOnlyList<GridRange>? areas,
        CellAddress current, bool forward)
    {
        if (areas is not { Count: > 1 })
            return null;

        var index = -1;
        for (var i = 0; i < areas.Count; i++)
        {
            if (areas[i] == primary && areas[i].Contains(current))
            {
                index = i;
                break;
            }
            if (index < 0 && areas[i].Contains(current))
                index = i;
        }
        if (index < 0)
            return null;

        for (var step = 1; step < areas.Count; step++)
        {
            var next = (index + (forward ? step : -step) + areas.Count) % areas.Count;
            var area = areas[next];
            var target = area.Start;
            // Moving to an area must not put the active cell in a hidden row or column.
            // Keep the entire area selected, including its hidden cells.
            if (sheet is not null)
            {
                var row = area.Start.Row;
                var col = area.Start.Col;
                while (row < area.End.Row && sheet.IsRowEffectivelyHidden(row)) row++;
                while (col < area.End.Col && sheet.IsColEffectivelyHidden(col)) col++;
                if (sheet.IsRowEffectivelyHidden(row) || sheet.IsColEffectivelyHidden(col))
                    continue;
                target = new CellAddress(area.Start.Sheet, row, col);
            }
            if (sheet is { IsProtected: true } && !CommandGuards.CanSelectCell(workbook, sheet, target))
            {
                var cycle = GridSelectionNavigationPlanner.PlanSelectableCycle(
                    workbook, sheet, area, [area], target, GridSelectionCycleKey.Tab, forward: true);
                if (cycle is not { } selectable || !CommandGuards.CanSelectCell(workbook, sheet, selectable.Target))
                    continue;
                target = selectable.Target;
            }
            return new SelectionAreaMove(area, target);
        }
        return null;
    }
}
