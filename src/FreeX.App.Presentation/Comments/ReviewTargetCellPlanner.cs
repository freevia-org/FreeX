using FreeX.Core.Model;

namespace FreeX.App.Presentation.Comments;

/// <summary>
/// The cell a note or comment command acts on. Excel puts a new note or comment on the active
/// cell, which need not be the selection's top-left corner (select B2:D4 with C3 active and New
/// Note goes on C3), so the command gets that cell as a one-cell range.
/// </summary>
public static class ReviewTargetCellPlanner
{
    public static GridRange? Resolve(GridRange? selection, CellAddress? activeCell) =>
        selection is { } range ? Resolve(range, activeCell) : null;

    public static GridRange Resolve(GridRange selection, CellAddress? activeCell) =>
        activeCell is { } active && selection.Contains(active) ? new GridRange(active, active) : selection;
}
