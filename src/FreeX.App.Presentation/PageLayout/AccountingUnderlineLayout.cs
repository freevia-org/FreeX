using Free.Shared.Drawing;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>Places accounting underline strokes inside the cell's lower edge.</summary>
public static class AccountingUnderlineLayout
{
    public static IReadOnlyList<PrintedCellTextDecoration> Plan(LayoutRect cell, bool doubleLine, double scale)
    {
        if (!double.IsFinite(scale) || scale <= 0 || cell.Width <= 4 * scale || cell.Height < 5 * scale)
            return [];

        var inset = 2 * scale;
        var thickness = Math.Min(scale, cell.Height / 8);
        var y = cell.Bottom - inset - thickness / 2;
        var first = new PrintedCellTextDecoration(cell.Left + inset, cell.Right - inset, y, thickness);
        return doubleLine
            ? [first with { Y = y - 2 * scale }, first]
            : [first];
    }
}
