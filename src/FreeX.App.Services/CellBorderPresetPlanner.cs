using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public enum CellBorderPreset
{
    All,
    Outside,
    Inside,
    NoBorder,
    Top,
    Right,
    Bottom,
    Left,

    // Compound / thick / double presets (parity with the Home ▸ Borders dropdown). These reuse the
    // same BorderShortcutService diff builders as the basic presets, only with a thicker/doubled
    // BorderStyle or a top+bottom combination.
    ThickBottom,
    DoubleBottom,
    ThickOutside,
    TopAndBottom,
    TopAndThickBottom,
    TopAndDoubleBottom
}

public static class CellBorderPresetPlanner
{
    public static StyleDiff Plan(
        CellBorderPreset preset,
        GridRange range,
        CellAddress address,
        BorderStyle style = BorderStyle.Thin,
        CellColor? color = null)
    {
        var borderColor = color ?? CellColor.Black;
        return preset switch
        {
            CellBorderPreset.All => BorderShortcutService.GetAllBorderDiff(style, borderColor),
            CellBorderPreset.Outside => BorderShortcutService.GetOutlineBorderDiff(range, address, style, borderColor),
            CellBorderPreset.Inside => BorderShortcutService.GetInsideBorderDiff(range, address, style, borderColor),
            CellBorderPreset.NoBorder => BorderShortcutService.GetClearBorderDiff(),
            CellBorderPreset.Top => BorderShortcutService.GetEdgeBorderDiff(range, address, BorderEdge.Top, style, borderColor),
            CellBorderPreset.Right => BorderShortcutService.GetEdgeBorderDiff(range, address, BorderEdge.Right, style, borderColor),
            CellBorderPreset.Bottom => BorderShortcutService.GetEdgeBorderDiff(range, address, BorderEdge.Bottom, style, borderColor),
            CellBorderPreset.Left => BorderShortcutService.GetEdgeBorderDiff(range, address, BorderEdge.Left, style, borderColor),
            // Excel's "Thick" border presets draw its medium-weight line (xlMedium), checked via COM.
            CellBorderPreset.ThickBottom =>
                BorderShortcutService.GetEdgeBorderDiff(range, address, BorderEdge.Bottom, BorderStyle.Medium, borderColor),
            CellBorderPreset.DoubleBottom =>
                BorderShortcutService.GetEdgeBorderDiff(range, address, BorderEdge.Bottom, BorderStyle.Double, borderColor),
            CellBorderPreset.ThickOutside =>
                BorderShortcutService.GetOutlineBorderDiff(range, address, BorderStyle.Medium, borderColor),
            CellBorderPreset.TopAndBottom =>
                BorderShortcutService.GetTopAndBottomBorderDiff(range, address, style, style, borderColor),
            CellBorderPreset.TopAndThickBottom =>
                BorderShortcutService.GetTopAndBottomBorderDiff(range, address, style, BorderStyle.Medium, borderColor),
            CellBorderPreset.TopAndDoubleBottom =>
                BorderShortcutService.GetTopAndBottomBorderDiff(range, address, style, BorderStyle.Double, borderColor),
            _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, null)
        };
    }

    public static string GetDisplayName(CellBorderPreset preset) =>
        preset switch
        {
            CellBorderPreset.All => "All Borders",
            CellBorderPreset.Outside => "Outside Borders",
            CellBorderPreset.Inside => "Inside Borders",
            CellBorderPreset.NoBorder => "No Border",
            CellBorderPreset.Top => "Top Border",
            CellBorderPreset.Right => "Right Border",
            CellBorderPreset.Bottom => "Bottom Border",
            CellBorderPreset.Left => "Left Border",
            CellBorderPreset.ThickBottom => "Thick Bottom Border",
            CellBorderPreset.DoubleBottom => "Bottom Double Border",
            CellBorderPreset.ThickOutside => "Thick Outside Borders",
            CellBorderPreset.TopAndBottom => "Top and Bottom Border",
            CellBorderPreset.TopAndThickBottom => "Top and Thick Bottom Border",
            CellBorderPreset.TopAndDoubleBottom => "Top and Double Bottom Border",
            _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, null)
        };

    public static bool RequiresPerCellPlanning(CellBorderPreset preset) =>
        preset is CellBorderPreset.Outside
            or CellBorderPreset.Inside
            or CellBorderPreset.Top
            or CellBorderPreset.Right
            or CellBorderPreset.Bottom
            or CellBorderPreset.Left
            or CellBorderPreset.ThickBottom
            or CellBorderPreset.DoubleBottom
            or CellBorderPreset.ThickOutside
            or CellBorderPreset.TopAndBottom
            or CellBorderPreset.TopAndThickBottom
            or CellBorderPreset.TopAndDoubleBottom;
}
