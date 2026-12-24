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
    ClearOutside,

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
    /// <summary>
    /// Excel's No Border also removes the matching edge from the cells just outside the selection
    /// (checked through COM: No Border on B2:C4 of a fully bordered A1:D5 clears A2's right, B1's
    /// bottom, B5's top and D3's left edges), because a shared edge shows either cell's border.
    /// Only neighbours that actually have that edge are returned, so blank cells stay unstyled.
    /// </summary>
    public static IReadOnlyList<(CellAddress Address, StyleDiff Diff)> PlanNoBorderNeighborClears(
        Workbook workbook,
        Sheet sheet,
        GridRange range)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);

        var clears = new List<(CellAddress, StyleDiff)>();
        void Check(uint row, uint col, Func<CellStyle, CellBorder> edge, StyleDiff diff)
        {
            if (edge(workbook.GetStyle(sheet.GetEffectiveStyleId(row, col))).Style != BorderStyle.None)
                clears.Add((new CellAddress(sheet.Id, row, col), diff));
        }

        var start = range.Start;
        var end = range.End;
        for (var col = start.Col; col <= end.Col && col <= CellAddress.MaxCol; col++)
        {
            if (start.Row > 1)
                Check(start.Row - 1, col, style => style.BorderBottom, new StyleDiff(BorderBottom: NoBorder));
            if (end.Row < CellAddress.MaxRow)
                Check(end.Row + 1, col, style => style.BorderTop, new StyleDiff(BorderTop: NoBorder));
        }

        // Whole-column selections have no row neighbours worth scanning beyond the used area.
        var lastRow = Math.Min(end.Row, Math.Max(start.Row, sheet.GetUsedRange()?.End.Row ?? start.Row));
        for (var row = start.Row; row <= lastRow; row++)
        {
            if (start.Col > 1)
                Check(row, start.Col - 1, style => style.BorderRight, new StyleDiff(BorderRight: NoBorder));
            if (end.Col < CellAddress.MaxCol)
                Check(row, end.Col + 1, style => style.BorderLeft, new StyleDiff(BorderLeft: NoBorder));
        }

        return clears;
    }

    private static readonly CellBorder NoBorder = new(BorderStyle.None);

    public static StyleDiff Plan(
        CellBorderPreset preset,
        GridRange range,
        CellAddress address,
        BorderStyle style = BorderStyle.Thin,
        CellColor? color = null,
        WorkbookThemeColorReference? themeColor = null)
    {
        var borderColor = color ?? CellColor.Black;
        var diff = preset switch
        {
            CellBorderPreset.All => BorderShortcutService.GetAllBorderDiff(style, borderColor),
            CellBorderPreset.Outside => BorderShortcutService.GetOutlineBorderDiff(range, address, style, borderColor),
            CellBorderPreset.Inside => BorderShortcutService.GetInsideBorderDiff(range, address, style, borderColor),
            CellBorderPreset.NoBorder => BorderShortcutService.GetClearBorderDiff(),
            CellBorderPreset.ClearOutside => new StyleDiff(
                BorderTop: address.Row == range.Start.Row ? NoBorder : null,
                BorderRight: address.Col == range.End.Col ? NoBorder : null,
                BorderBottom: address.Row == range.End.Row ? NoBorder : null,
                BorderLeft: address.Col == range.Start.Col ? NoBorder : null),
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
        if (themeColor is not { } link)
            return diff;

        CellBorder? Link(CellBorder? border) => border is { Style: not BorderStyle.None } value
            ? value with { ThemeColor = link } : border;
        return diff with
        {
            BorderTop = Link(diff.BorderTop),
            BorderRight = Link(diff.BorderRight),
            BorderBottom = Link(diff.BorderBottom),
            BorderLeft = Link(diff.BorderLeft)
        };
    }

    public static string GetDisplayName(CellBorderPreset preset) =>
        preset switch
        {
            CellBorderPreset.All => "All Borders",
            CellBorderPreset.Outside => "Outside Borders",
            CellBorderPreset.Inside => "Inside Borders",
            CellBorderPreset.NoBorder => "No Border",
            CellBorderPreset.ClearOutside => "Clear Outside Borders",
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
            or CellBorderPreset.ClearOutside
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
