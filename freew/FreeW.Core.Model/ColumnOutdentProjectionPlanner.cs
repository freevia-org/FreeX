namespace FreeW.Core.Model;

/// <summary>Horizontal coordinates in points, measured from the physical page's left edge.</summary>
public readonly record struct HorizontalSpan(double LeftPt, double RightPt)
{
    public double WidthPt => RightPt - LeftPt;
}

/// <summary>
/// Layout is independent of clipping. PaintClip includes a possible hanging first line and is
/// clipped to the physical page, not to the nominal column or half of the inter-column gap.
/// </summary>
public readonly record struct ColumnOutdentProjection(
    double PageWidthPt, HorizontalSpan Column, HorizontalSpan Layout, double FirstLineStartPt, HorizontalSpan PaintClip);

public readonly record struct AdjacentColumnPaintClips(HorizontalSpan Left, HorizontalSpan Right, bool HadOverlap);

public static class ColumnOutdentProjectionPlanner
{
    /// <summary>
    /// Projects already-resolved physical indents without moving the nominal column or reducing
    /// its text layout width to fit a paint clip. Resolve mirror parity with ParagraphIndentPlanner
    /// before calling. Coordinates and indents are in points, not device pixels. For RTL text,
    /// the first-line start is its right edge; a negative first-line indent extends it rightward.
    /// </summary>
    public static ColumnOutdentProjection Project(
        double pageWidthPt, double columnLeftPt, double columnWidthPt, ParagraphIndentGeometry indents, bool rightToLeft = false)
    {
        if (!double.IsFinite(pageWidthPt) || pageWidthPt <= 0)
            throw new ArgumentOutOfRangeException(nameof(pageWidthPt));
        if (!double.IsFinite(columnLeftPt) || columnLeftPt < 0 || columnLeftPt >= pageWidthPt)
            throw new ArgumentOutOfRangeException(nameof(columnLeftPt));
        if (!double.IsFinite(columnWidthPt) || columnWidthPt <= 0 || columnWidthPt > pageWidthPt - columnLeftPt)
            throw new ArgumentOutOfRangeException(nameof(columnWidthPt));
        if (!double.IsFinite(indents.LeftPt) || !double.IsFinite(indents.RightPt) || !double.IsFinite(indents.FirstLinePt))
            throw new ArgumentOutOfRangeException(nameof(indents));

        var column = new HorizontalSpan(columnLeftPt, columnLeftPt + columnWidthPt);
        var left = column.LeftPt + indents.LeftPt;
        // Excessive positive indents produce an empty layout rather than a reversed span.
        var right = Math.Max(left, column.RightPt - indents.RightPt);
        var firstLineStart = rightToLeft ? right - indents.FirstLinePt : left + indents.FirstLinePt;
        if (!double.IsFinite(left) || !double.IsFinite(right) || !double.IsFinite(firstLineStart))
            throw new ArgumentOutOfRangeException(nameof(indents));
        var paintLeft = rightToLeft ? left : Math.Min(left, firstLineStart);
        var paintRight = rightToLeft ? Math.Max(right, firstLineStart) : right;
        var clip = new HorizontalSpan(Math.Clamp(paintLeft, 0, pageWidthPt), Math.Clamp(paintRight, 0, pageWidthPt));
        return new(pageWidthPt, column, new(left, right), firstLineStart, clip);
    }

    /// <summary>
    /// Resolve paint overlap for two adjacent columns ONLY when their painted content overlaps
    /// vertically. The host owns that decision (and hit testing). Prefer the nominal gap midpoint,
    /// constrained to the actual intersection; layout and line breaking must remain unchanged.
    /// </summary>
    public static AdjacentColumnPaintClips ResolveAdjacentPaintClips(
        ColumnOutdentProjection left, ColumnOutdentProjection right)
    {
        if (left.PageWidthPt != right.PageWidthPt || left.Column.RightPt > right.Column.LeftPt)
            throw new ArgumentException("Columns must be ordered and on the same page.", nameof(right));
        var a = left.PaintClip;
        var b = right.PaintClip;
        var overlapLeft = Math.Max(a.LeftPt, b.LeftPt);
        var overlapRight = Math.Min(a.RightPt, b.RightPt);
        if (!MirrorColumnSafetyPlanner.PaintSpansOverlap(a, b))
            return new(a, b, false);

        var midpoint = left.Column.RightPt + (right.Column.LeftPt - left.Column.RightPt) / 2;
        var split = Math.Clamp(midpoint, overlapLeft, overlapRight);
        return new(new(a.LeftPt, split), new(split, b.RightPt), true);
    }
}
