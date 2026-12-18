using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// FreeX draws a table's style by painting it onto the cells (see
/// <see cref="StructuredTableStyleService"/>), but Excel keeps table cells unformatted and lets the
/// table style draw them. For the length of a save this scope takes the painted table look (band and
/// header fills, the style's thin borders, the header/totals font) back off the cells, so the file
/// carries the table style alone, exactly like a file Excel writes; disposing the scope puts the
/// painted styles back. Formatting that differs from the table style's own look is left in place.
/// </summary>
public sealed class StructuredTableStyleSaveScope : IDisposable
{
    private readonly List<(Cell Cell, StyleId Painted)> _restore = [];

    private StructuredTableStyleSaveScope()
    {
    }

    public static StructuredTableStyleSaveScope StripPaintedTableStyles(Workbook workbook)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        var scope = new StructuredTableStyleSaveScope();
        var cache = new Dictionary<(StyleId, int), StyleId>();
        foreach (var sheet in workbook.Sheets)
        {
            foreach (var table in sheet.StructuredTables)
            {
                if (string.IsNullOrWhiteSpace(table.StyleName) || IsCustomTableStyle(workbook, table.StyleName))
                    continue;

                scope.StripTable(workbook, sheet, table, cache);
            }
        }

        return scope;
    }

    public void Dispose()
    {
        foreach (var (cell, painted) in _restore)
            cell.StyleId = painted;
        _restore.Clear();
    }

    private void StripTable(Workbook workbook, Sheet sheet, StructuredTableModel table, Dictionary<(StyleId, int), StyleId> cache)
    {
        var range = table.Range;
        if (range.Start.Sheet != sheet.Id || range.End.Row < range.Start.Row || range.End.Col < range.Start.Col)
            return;

        var banding = StructuredTableStyleBandingResolver.Resolve(table.StyleName, workbook.Theme);
        var border = banding.Border is { } borderColor ? new CellBorder(BorderStyle.Thin, borderColor) : default;
        var hasHeaderRow = table.HeaderRowCount is null or > 0;
        var hasTotalsRow = table.TotalsRowShown && range.End.Row > range.Start.Row;
        var tableIndex = sheet.StructuredTables.IndexOf(table);

        for (var row = range.Start.Row; row <= range.End.Row; row++)
        {
            var isHeader = hasHeaderRow && row == range.Start.Row;
            var isTotals = hasTotalsRow && row == range.End.Row;
            for (var col = range.Start.Col; col <= range.End.Col; col++)
            {
                if (sheet.GetCell(row, col) is not { } cell || cell.StyleId == StyleId.Default)
                    continue;

                var emphasisColumn = (table.ShowFirstColumn && col == range.Start.Col) ||
                                     (table.ShowLastColumn && col == range.End.Col);
                var kind = (isHeader ? 1 : 0) | (isTotals ? 2 : 0) | (emphasisColumn ? 4 : 0) | (tableIndex << 3);
                if (!cache.TryGetValue((cell.StyleId, kind), out var plain))
                {
                    var painted = workbook.GetStyle(cell.StyleId);
                    var stripped = Strip(painted, banding, border, isHeader, isTotals, emphasisColumn);
                    plain = stripped is null ? cell.StyleId : workbook.RegisterStyle(stripped);
                    cache[(cell.StyleId, kind)] = plain;
                }

                if (plain == cell.StyleId)
                    continue;

                _restore.Add((cell, cell.StyleId));
                cell.StyleId = plain;
            }
        }
    }

    private static CellStyle? Strip(
        CellStyle painted,
        StructuredTableStyleBanding banding,
        CellBorder border,
        bool isHeader,
        bool isTotals,
        bool emphasisColumn)
    {
        var style = painted.Clone();
        var changed = false;

        if (style.FillThemeColor is null && style.FillColor is { } fill &&
            (fill == banding.OddRowFill || fill == banding.EvenRowFill || fill == banding.EffectiveBodyFill ||
             (isHeader && fill == banding.HeaderFill)))
        {
            style.FillColor = null;
            changed = true;
        }

        if (border.Style != BorderStyle.None)
        {
            if (style.BorderTop == border) { style.BorderTop = default; changed = true; }
            if (style.BorderRight == border) { style.BorderRight = default; changed = true; }
            if (style.BorderBottom == border) { style.BorderBottom = default; changed = true; }
            if (style.BorderLeft == border) { style.BorderLeft = default; changed = true; }
        }

        if (isHeader && style.FontThemeColor is null && style.FontColor == banding.HeaderFontColor && style.FontColor != CellColor.Black)
        {
            style.FontColor = CellColor.Black;
            changed = true;
        }

        if ((isHeader || isTotals || emphasisColumn) && style.Bold)
        {
            style.Bold = false;
            changed = true;
        }

        return changed ? style : null;
    }

    private static bool IsCustomTableStyle(Workbook workbook, string styleName)
    {
        foreach (var candidate in workbook.StructuredTableStyles)
        {
            if (candidate.AppliesToTables && string.Equals(candidate.Name, styleName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
