using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>Adds a user-defined named cell style, or replaces the one with the same name (Excel's New/Modify Cell Style).</summary>
public sealed class DefineCustomCellStyleCommand : IWorkbookCommand
{
    private readonly CustomCellStyle _style;
    private int _previousIndex = -1;
    private CustomCellStyle? _previous;
    private bool _applied;
    private List<(Cell Cell, StyleId StyleId)>? _updatedCells;
    private List<(Sheet Sheet, uint Row, uint Col, StyleId StyleId)>? _updatedStyleOnlyCells;
    private List<(Sheet Sheet, uint Row, StyleId StyleId)>? _updatedRows;
    private List<(Sheet Sheet, uint Col, StyleId StyleId)>? _updatedColumns;
    private List<CellAddress>? _affectedCells;

    public DefineCustomCellStyleCommand(CustomCellStyle style)
    {
        _style = style ?? throw new ArgumentNullException(nameof(style));
    }

    public string Label => "Define Cell Style";

    public CommandOutcome Apply(ICommandContext ctx)
    {
        _applied = false;
        _updatedCells = [];
        _updatedStyleOnlyCells = [];
        _updatedRows = [];
        _updatedColumns = [];
        _affectedCells = [];
        var name = _style.Name?.Trim() ?? "";
        if (name.Length == 0)
            return new CommandOutcome(false, "A cell style needs a name.");
        if (name.Length > CustomCellStyle.MaxNameLength)
            return new CommandOutcome(false, "The cell style name is too long.");

        var styles = ctx.Workbook.CustomCellStyles;
        _previousIndex = styles.FindIndex(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        _previous = _previousIndex >= 0 ? styles[_previousIndex] : null;
        var definition = _style with { Name = name };
        if (_previous is not null && _previous.Style.Equals(definition.Style) && _previous.Parts == definition.Parts &&
            string.Equals(_previous.Name, name, StringComparison.Ordinal))
            return new CommandOutcome(true, IsNoOp: true);

        if (_previousIndex >= 0)
            styles[_previousIndex] = definition;
        else
            styles.Add(definition);

        if (_previous is not null)
            PropagateModifiedStyle(ctx.Workbook, _previous, definition);

        _applied = true;
        return new CommandOutcome(true, AffectedCells: _affectedCells.Distinct().ToArray());
    }

    public void Revert(ICommandContext ctx)
    {
        if (!_applied)
            return;

        foreach (var (cell, styleId) in _updatedCells ?? [])
            cell.StyleId = styleId;
        foreach (var (sheet, row, col, styleId) in _updatedStyleOnlyCells ?? [])
            sheet.SetStyleOnly(row, col, styleId);
        foreach (var (sheet, row, styleId) in _updatedRows ?? [])
            sheet.RowStyles[row] = styleId;
        foreach (var (sheet, col, styleId) in _updatedColumns ?? [])
            sheet.ColumnStyles[col] = styleId;

        var styles = ctx.Workbook.CustomCellStyles;
        var name = _style.Name.Trim();
        var index = styles.FindIndex(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (_previous is not null)
        {
            if (index >= 0)
                styles[index] = _previous;
        }
        else if (index >= 0)
        {
            styles.RemoveAt(index);
        }
    }

    private void PropagateModifiedStyle(Workbook workbook, CustomCellStyle previous, CustomCellStyle updated)
    {
        foreach (var sheet in workbook.Sheets)
        {
            foreach (var (address, cell) in sheet.EnumerateCells())
            {
                if (TryUpdateStyle(workbook, cell.StyleId, previous, updated, out var newStyleId))
                {
                    _updatedCells!.Add((cell, cell.StyleId));
                    cell.StyleId = newStyleId;
                    _affectedCells!.Add(address);
                }
            }

            foreach (var ((row, col), styleId) in sheet.GetStyleOnlyEntries())
            {
                if (TryUpdateStyle(workbook, styleId, previous, updated, out var newStyleId))
                {
                    _updatedStyleOnlyCells!.Add((sheet, row, col, styleId));
                    sheet.SetStyleOnly(row, col, newStyleId);
                    _affectedCells!.Add(new CellAddress(sheet.Id, row, col));
                }
            }

            foreach (var (row, styleId) in sheet.RowStyles.ToArray())
            {
                if (TryUpdateStyle(workbook, styleId, previous, updated, out var newStyleId))
                {
                    _updatedRows!.Add((sheet, row, styleId));
                    sheet.RowStyles[row] = newStyleId;
                    _affectedCells!.Add(new CellAddress(sheet.Id, row, 1));
                    _affectedCells.Add(new CellAddress(sheet.Id, row, CellAddress.MaxCol));
                }
            }

            foreach (var (col, styleId) in sheet.ColumnStyles.ToArray())
            {
                if (TryUpdateStyle(workbook, styleId, previous, updated, out var newStyleId))
                {
                    _updatedColumns!.Add((sheet, col, styleId));
                    sheet.ColumnStyles[col] = newStyleId;
                    _affectedCells!.Add(new CellAddress(sheet.Id, 1, col));
                    _affectedCells.Add(new CellAddress(sheet.Id, CellAddress.MaxRow, col));
                }
            }
        }
    }

    private static bool TryUpdateStyle(
        Workbook workbook,
        StyleId styleId,
        CustomCellStyle previous,
        CustomCellStyle updated,
        out StyleId newStyleId)
    {
        var current = workbook.GetStyle(styleId);
        if (!string.Equals(current.NamedStyleName, previous.Name, StringComparison.OrdinalIgnoreCase))
        {
            newStyleId = styleId;
            return false;
        }

        var changed = current.Clone();
        var parts = previous.Parts & updated.Parts;
        var anyGroupApplied = false;

        if (parts.HasFlag(CustomCellStyleParts.NumberFormat) &&
            string.Equals(current.NumberFormat, previous.Style.NumberFormat, StringComparison.Ordinal))
        {
            changed.NumberFormat = updated.Style.NumberFormat;
            anyGroupApplied = true;
        }

        if (parts.HasFlag(CustomCellStyleParts.Alignment) && AlignmentEquals(current, previous.Style))
        {
            changed.HorizontalAlignment = updated.Style.HorizontalAlignment;
            changed.VerticalAlignment = updated.Style.VerticalAlignment;
            changed.WrapText = updated.Style.WrapText;
            changed.ShrinkToFit = updated.Style.ShrinkToFit;
            changed.IndentLevel = updated.Style.IndentLevel;
            changed.TextRotation = updated.Style.TextRotation;
            changed.ReadingOrder = updated.Style.ReadingOrder;
            anyGroupApplied = true;
        }

        if (parts.HasFlag(CustomCellStyleParts.Font) && FontEquals(current, previous.Style))
        {
            changed.FontName = updated.Style.FontName;
            changed.FontSize = updated.Style.FontSize;
            changed.Bold = updated.Style.Bold;
            changed.Italic = updated.Style.Italic;
            changed.Underline = updated.Style.Underline;
            changed.DoubleUnderline = updated.Style.DoubleUnderline;
            changed.Strikethrough = updated.Style.Strikethrough;
            changed.Superscript = updated.Style.Superscript;
            changed.Subscript = updated.Style.Subscript;
            changed.FontColor = updated.Style.FontColor;
            changed.FontThemeColor = updated.Style.FontThemeColor;
            changed.FontScheme = updated.Style.FontScheme;
            changed.Charset = updated.Style.Charset;
            changed.FontFamily = updated.Style.FontFamily;
            anyGroupApplied = true;
        }

        if (parts.HasFlag(CustomCellStyleParts.Border) && BorderEquals(current, previous.Style))
        {
            changed.BorderTop = updated.Style.BorderTop;
            changed.BorderRight = updated.Style.BorderRight;
            changed.BorderBottom = updated.Style.BorderBottom;
            changed.BorderLeft = updated.Style.BorderLeft;
            changed.BorderDiagonalDown = updated.Style.BorderDiagonalDown;
            changed.BorderDiagonalUp = updated.Style.BorderDiagonalUp;
            anyGroupApplied = true;
        }

        if (parts.HasFlag(CustomCellStyleParts.Fill) && FillEquals(current, previous.Style))
        {
            changed.FillColor = updated.Style.FillColor;
            changed.FillThemeColor = updated.Style.FillThemeColor;
            changed.FillPatternStyle = updated.Style.FillPatternStyle;
            changed.FillPatternColor = updated.Style.FillPatternColor;
            changed.FillPatternThemeColor = updated.Style.FillPatternThemeColor;
            changed.GradientFill = updated.Style.GradientFill?.Clone();
            anyGroupApplied = true;
        }

        if (parts.HasFlag(CustomCellStyleParts.Protection) &&
            current.Locked == previous.Style.Locked && current.Hidden == previous.Style.Hidden)
        {
            changed.Locked = updated.Style.Locked;
            changed.Hidden = updated.Style.Hidden;
            anyGroupApplied = true;
        }

        if (!anyGroupApplied || changed.Equals(current))
        {
            newStyleId = styleId;
            return false;
        }

        newStyleId = workbook.RegisterStyle(changed);
        return newStyleId != styleId;
    }

    private static bool AlignmentEquals(CellStyle left, CellStyle right) =>
        left.HorizontalAlignment == right.HorizontalAlignment &&
        left.VerticalAlignment == right.VerticalAlignment &&
        left.WrapText == right.WrapText &&
        left.ShrinkToFit == right.ShrinkToFit &&
        left.IndentLevel == right.IndentLevel &&
        left.TextRotation == right.TextRotation &&
        left.ReadingOrder == right.ReadingOrder;

    private static bool FontEquals(CellStyle left, CellStyle right) =>
        string.Equals(left.FontName, right.FontName, StringComparison.Ordinal) &&
        left.FontSize == right.FontSize &&
        left.Bold == right.Bold &&
        left.Italic == right.Italic &&
        left.Underline == right.Underline &&
        left.DoubleUnderline == right.DoubleUnderline &&
        left.Strikethrough == right.Strikethrough &&
        left.Superscript == right.Superscript &&
        left.Subscript == right.Subscript &&
        left.FontColor == right.FontColor &&
        Equals(left.FontThemeColor, right.FontThemeColor) &&
        left.FontScheme == right.FontScheme &&
        left.Charset == right.Charset &&
        left.FontFamily == right.FontFamily;

    private static bool BorderEquals(CellStyle left, CellStyle right) =>
        left.BorderTop == right.BorderTop &&
        left.BorderRight == right.BorderRight &&
        left.BorderBottom == right.BorderBottom &&
        left.BorderLeft == right.BorderLeft &&
        left.BorderDiagonalDown == right.BorderDiagonalDown &&
        left.BorderDiagonalUp == right.BorderDiagonalUp;

    private static bool FillEquals(CellStyle left, CellStyle right) =>
        left.FillColor == right.FillColor &&
        Equals(left.FillThemeColor, right.FillThemeColor) &&
        left.FillPatternStyle == right.FillPatternStyle &&
        left.FillPatternColor == right.FillPatternColor &&
        Equals(left.FillPatternThemeColor, right.FillPatternThemeColor) &&
        Equals(left.GradientFill, right.GradientFill);
}
