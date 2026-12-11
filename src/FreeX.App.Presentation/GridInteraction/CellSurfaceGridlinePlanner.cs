using FreeX.Core.Model;

namespace FreeX.App.Presentation.GridInteraction;

/// <summary>
/// Determines whether a cell surface covers the worksheet's default gridlines. Explicit authored
/// cell borders are rendered separately and are not affected by this policy.
/// </summary>
public static class CellSurfaceGridlinePlanner
{
    public static bool HasVisibleFill(CellStyle? style, WorkbookTheme theme) =>
        style is not null &&
        (style.ResolveFillColor(theme) is not null ||
         style.GradientFill is not null ||
         style.FillPatternStyle != CellFillPatternStyle.None);

    /// <summary>
    /// Excel hides the default vertical gridline wherever text spills from one cell into the
    /// blank cells beside it. A cell edge counts as crossed when the drawn text extends past it on
    /// both sides (<paramref name="textLeft"/> &lt; <paramref name="edgeX"/> &lt; <paramref name="textRight"/>).
    /// </summary>
    public static bool IsEdgeCrossedBySpilledText(double edgeX, double textLeft, double textRight) =>
        edgeX > textLeft + 0.5 && edgeX < textRight - 0.5;

    /// <summary>
    /// Whether the gridline between two horizontally adjacent cells may be hidden under spilled text:
    /// only plain edges, since a fill already covers the gridline and an authored border stays
    /// visible under the text in Excel.
    /// </summary>
    public static bool CanHideGridlineUnderSpilledText(CellStyle? leftCell, CellStyle? rightCell, WorkbookTheme theme) =>
        !HasVisibleFill(leftCell, theme) &&
        !HasVisibleFill(rightCell, theme) &&
        (leftCell?.BorderRight.Style ?? BorderStyle.None) == BorderStyle.None &&
        (rightCell?.BorderLeft.Style ?? BorderStyle.None) == BorderStyle.None;
}
