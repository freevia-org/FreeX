using FreeX.Core.Model;

namespace FreeX.Core.Commands;

public enum BorderEdge
{
    Top,
    Right,
    Bottom,
    Left
}

public static class BorderShortcutService
{
    private static readonly CellBorder NoBorder = new(BorderStyle.None);

    public static StyleDiff GetAllBorderDiff() =>
        GetAllBorderDiff(BorderStyle.Thin, CellColor.Black);

    public static StyleDiff GetAllBorderDiff(BorderStyle style, CellColor color)
    {
        var border = CreateBorder(style, color);
        return new StyleDiff(BorderTop: border, BorderRight: border, BorderBottom: border, BorderLeft: border);
    }

    public static StyleDiff GetSingleBorderDiff(BorderEdge edge, BorderStyle style) =>
        GetSingleBorderDiff(edge, style, CellColor.Black);

    public static StyleDiff GetSingleBorderDiff(BorderEdge edge, BorderStyle style, CellColor color)
    {
        var border = CreateBorder(style, color);
        return edge switch
        {
            BorderEdge.Top => new StyleDiff(BorderTop: border),
            BorderEdge.Right => new StyleDiff(BorderRight: border),
            BorderEdge.Bottom => new StyleDiff(BorderBottom: border),
            BorderEdge.Left => new StyleDiff(BorderLeft: border),
            _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null)
        };
    }

    /// <summary>
    /// One edge of a multi-cell selection (Home > Borders > Top/Bottom/Left/Right Border): only the
    /// cells on that outer edge of <paramref name="range"/> get the border, as in Excel where the
    /// edge belongs to the selection, not to every cell in it.
    /// </summary>
    public static StyleDiff GetSelectionEdgeBorderDiff(
        BorderEdge edge,
        GridRange range,
        CellAddress address,
        BorderStyle style,
        CellColor color)
    {
        var border = CreateBorder(style, color);
        return edge switch
        {
            BorderEdge.Top => new StyleDiff(BorderTop: BorderWhen(address.Row == range.Start.Row, border)),
            BorderEdge.Right => new StyleDiff(BorderRight: BorderWhen(address.Col == range.End.Col, border)),
            BorderEdge.Bottom => new StyleDiff(BorderBottom: BorderWhen(address.Row == range.End.Row, border)),
            BorderEdge.Left => new StyleDiff(BorderLeft: BorderWhen(address.Col == range.Start.Col, border)),
            _ => throw new ArgumentOutOfRangeException(nameof(edge), edge, null)
        };
    }

    public static StyleDiff GetOutlineBorderDiff(GridRange range, CellAddress address) =>
        GetOutlineBorderDiff(range, address, BorderStyle.Thin);

    public static StyleDiff GetOutlineBorderDiff(GridRange range, CellAddress address, BorderStyle style) =>
        GetOutlineBorderDiff(range, address, style, CellColor.Black);

    public static StyleDiff GetOutlineBorderDiff(GridRange range, CellAddress address, BorderStyle style, CellColor color)
    {
        var border = CreateBorder(style, color);
        return new StyleDiff(
            BorderTop: BorderWhen(address.Row == range.Start.Row, border),
            BorderRight: BorderWhen(address.Col == range.End.Col, border),
            BorderBottom: BorderWhen(address.Row == range.End.Row, border),
            BorderLeft: BorderWhen(address.Col == range.Start.Col, border));
    }

    public static StyleDiff GetInsideBorderDiff(GridRange range, CellAddress address) =>
        GetInsideBorderDiff(range, address, BorderStyle.Thin, CellColor.Black);

    public static StyleDiff GetInsideBorderDiff(GridRange range, CellAddress address, BorderStyle style, CellColor color)
    {
        var border = CreateBorder(style, color);
        return new StyleDiff(
            BorderTop: BorderWhen(address.Row > range.Start.Row, border),
            BorderRight: BorderWhen(address.Col < range.End.Col, border),
            BorderBottom: BorderWhen(address.Row < range.End.Row, border),
            BorderLeft: BorderWhen(address.Col > range.Start.Col, border));
    }

    public static StyleDiff GetTopAndBottomBorderDiff(GridRange range, CellAddress address, BorderStyle bottomStyle) =>
        GetTopAndBottomBorderDiff(range, address, BorderStyle.Thin, bottomStyle, CellColor.Black);

    public static StyleDiff GetTopAndBottomBorderDiff(
        GridRange range,
        CellAddress address,
        BorderStyle topStyle,
        BorderStyle bottomStyle,
        CellColor color)
    {
        var topBorder = CreateBorder(topStyle, color);
        var bottomBorder = CreateBorder(bottomStyle, color);
        return new StyleDiff(
            BorderTop: BorderWhen(address.Row == range.Start.Row, topBorder),
            BorderBottom: BorderWhen(address.Row == range.End.Row, bottomBorder));
    }

    public static StyleDiff GetClearBorderDiff() => new(
        BorderTop: NoBorder,
        BorderRight: NoBorder,
        BorderBottom: NoBorder,
        BorderLeft: NoBorder);

    public static bool HasBorderChanges(StyleDiff diff) =>
        diff.BorderTop is not null ||
        diff.BorderRight is not null ||
        diff.BorderBottom is not null ||
        diff.BorderLeft is not null;

    private static CellBorder CreateBorder(BorderStyle style, CellColor color) => new(style, color);

    private static CellBorder? BorderWhen(bool condition, CellBorder border) =>
        condition ? border : null;
}
