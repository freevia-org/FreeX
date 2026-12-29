namespace FreeX.Core.Commands;

/// <summary>
/// A command that changes only how tall rows or how wide columns are drawn: their size, or whether
/// they are hidden (by Hide, a filter, a slicer or timeline, a collapsed outline group or a custom
/// view), along with any cell contents it rewrites in place (a sort, a pivot table refresh). It
/// inserts and deletes no rows or columns. Around such a command <see cref="CommandBus"/> keeps every
/// drawing object on the cells it covers, as Excel does (<see cref="DrawingCellAnchorKeeper"/>): a
/// chart moves with the cells under it and, if it moves and sizes with cells, takes their new size;
/// a shape, picture or text box that moves and sizes with cells does too; and a form control that
/// moves but doesn't size with cells keeps its size.
/// </summary>
public interface IRowColumnLayoutCommand
{
    /// <summary>
    /// True when the command already resizes shapes, pictures and text boxes itself
    /// (<see cref="DrawingAnchorResizeHelper"/>), so the bus leaves them alone.
    /// </summary>
    bool ResizesCellAnchoredDrawings => false;
}
