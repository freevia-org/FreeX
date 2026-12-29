namespace FreeX.Core.Model;

/// <summary>
/// Hidden rows and columns at a cell-anchored object's far edge that the object still spans.
/// A hidden column is zero pixels wide, so one at an object's right edge could belong to it or to
/// the cells after it; Excel tells them apart by the object's <c>to</c> marker, and an object that
/// spans the column grows back when the column is shown again. These counts carry that marker
/// through the model: how many of the hidden columns (rows) starting at the object's right (bottom)
/// edge it spans.
/// </summary>
public interface IDrawingHiddenEdgeSpan
{
    /// <summary>Whether the object moves and sizes with cells (two-cell), moves only (one-cell), or neither.</summary>
    ChartDrawingAnchorKind DrawingAnchorKind { get; }

    /// <summary>How many hidden columns at the object's right edge it spans.</summary>
    uint HiddenColumnsAtRightEdge { get; set; }

    /// <summary>How many hidden rows at the object's bottom edge it spans.</summary>
    uint HiddenRowsAtBottomEdge { get; set; }
}
