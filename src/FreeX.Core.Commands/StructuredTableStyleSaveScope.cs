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
    private readonly List<(Sheet Sheet, uint Row, uint Col, StyleOnlyCellState State)> _restoreStyleOnly = [];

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
        foreach (var (sheet, row, col, state) in _restoreStyleOnly)
            sheet.RestoreStyleOnlyState(row, col, state);
        _restoreStyleOnly.Clear();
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
                var cell = sheet.GetCell(row, col);
                StyleId current;
                if (cell is not null)
                {
                    current = cell.StyleId;
                }
                else
                {
                    // An empty table cell keeps its painted look as a style-only entry (an inserted
                    // table column, for one); strip that too, or the save writes it as a real format.
                    if (sheet.GetStyleOnly(row, col) is not { } styleOnly ||
                        (sheet.CaptureStyleOnlyState(row, col).Overlay is null && IsRowOrColumnDefault(sheet, row, col, styleOnly)))
                    {
                        continue;
                    }

                    current = styleOnly;
                }

                if (current == StyleId.Default)
                    continue;

                var emphasisColumn = (table.ShowFirstColumn && col == range.Start.Col) ||
                                     (table.ShowLastColumn && col == range.End.Col);
                var kind = (isHeader ? 1 : 0) | (isTotals ? 2 : 0) | (emphasisColumn ? 4 : 0) | (tableIndex << 3);
                if (!cache.TryGetValue((current, kind), out var plain))
                {
                    var painted = workbook.GetStyle(current);
                    var stripped = Strip(painted, banding, border, isHeader, isTotals, emphasisColumn);
                    plain = stripped is null ? current : workbook.RegisterStyle(stripped);
                    cache[(current, kind)] = plain;
                }

                if (plain == current)
                    continue;

                if (cell is not null)
                {
                    _restore.Add((cell, cell.StyleId));
                    cell.StyleId = plain;
                    continue;
                }

                _restoreStyleOnly.Add((sheet, row, col, sheet.CaptureStyleOnlyState(row, col)));
                if (plain == StyleId.Default && !sheet.RowStyles.ContainsKey(row) && !sheet.ColumnStyles.ContainsKey(col))
                    sheet.ClearStyleOnly(row, col);
                else
                    sheet.SetStyleOnly(row, col, plain);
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

    private static bool IsRowOrColumnDefault(Sheet sheet, uint row, uint col, StyleId style) =>
        (sheet.RowStyles.TryGetValue(row, out var rowStyle) && rowStyle == style) ||
        (!sheet.RowStyles.ContainsKey(row) && sheet.ColumnStyles.TryGetValue(col, out var columnStyle) && columnStyle == style);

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
