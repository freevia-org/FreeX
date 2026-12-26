using Avalonia;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed class ColumnPaintLine(int page, int column, double top, double bottom,
        ColumnOutdentProjection projection, int firstGlyph, int endGlyph, int firstHyphen, int endHyphen)
    {
        public int Page { get; } = page;
        public int Column { get; } = column;
        public double Top { get; } = top;
        public double Bottom { get; } = bottom;
        public ColumnOutdentProjection Projection { get; } = projection;
        public HorizontalSpan Clip { get; set; } = new(0, projection.PageWidthPt);
        public int FirstGlyph { get; } = firstGlyph;
        public int EndGlyph { get; } = endGlyph;
        public int FirstHyphen { get; } = firstHyphen;
        public int EndHyphen { get; } = endHyphen;
    }

    private readonly Dictionary<int, List<ColumnPaintLine>> _columnPaintLines = new();

    // Wrapping has already used the nominal column width. Only paint and hit bounds
    // are projected here; the page's physical edge is the outer clipping boundary.
    private void ApplyColumnOutdentProjection(double y, double height, double columnLeft, double leftInset,
        ParagraphFormatting formatting, int column, int firstGlyph, int firstHyphen)
    {
        if (!_surfacePlan.IsPrintLayout || _colCount <= 1 || _wrapExclusions.Count > 0)
            return;
        var page = PageIndexFromPageSpaceY(y);
        if (page < 0)
            return;
        var pageWidth = LayoutPaperSizeAt(page).Width / PxPerPoint;
        var left = (columnLeft - _pageLeft) / PxPerPoint;
        var width = _columnPlan.WidthAt(column) / PxPerPoint;
        if (!double.IsFinite(pageWidth) || !double.IsFinite(left) || !double.IsFinite(width)
            || pageWidth <= 0 || left < 0 || width <= 0 || width > pageWidth - left)
            return;

        // leftInset already includes list and first-line offsets for this emitted line.
        var physical = ParagraphIndentPlanner.Resolve(formatting, page + 1,
            swapMirrorIndents: _doc.DoNotFlipMirrorIndents == true);
        var projection = ColumnOutdentProjectionPlanner.Project(pageWidth, left, width,
            new ParagraphIndentGeometry(leftInset / PxPerPoint, physical.RightPt, 0), formatting.Rtl);
        // Layout edges are not ink bounds: italic overhang and ruby guides can extend
        // beyond them. Keep the physical page clip unless neighboring ink collides.
        var ink = ColumnLineInkSpan(firstGlyph, _placed.Count, pageWidth);
        projection = projection with { PaintClip = ink };
        var line = new ColumnPaintLine(page, column, y, y + height, projection,
            firstGlyph, _placed.Count, firstHyphen, _automaticHyphenGlyphs.Count);
        if (!_columnPaintLines.TryGetValue(page, out var lines))
            _columnPaintLines[page] = lines = new();
        foreach (var other in lines)
        {
            if (other.Page != page || Math.Abs(other.Column - column) != 1 || other.Bottom <= y || other.Top >= y + height)
                continue;
            var leftLine = other.Column < column ? other : line;
            var rightLine = other.Column < column ? line : other;
            if (leftLine.Projection.Column.RightPt > rightLine.Projection.Column.LeftPt)
                continue; // Different section column grids on the same physical page.
            var clips = ColumnOutdentProjectionPlanner.ResolveAdjacentPaintClips(leftLine.Projection, rightLine.Projection);
            if (!clips.HadOverlap)
                continue;
            leftLine.Clip = new(leftLine.Clip.LeftPt, Math.Max(leftLine.Clip.LeftPt, Math.Min(leftLine.Clip.RightPt, clips.Left.RightPt)));
            rightLine.Clip = new(Math.Min(rightLine.Clip.RightPt, Math.Max(rightLine.Clip.LeftPt, clips.Right.LeftPt)), rightLine.Clip.RightPt);
            ClipColumnPaintLine(other);
        }
        lines.Add(line);
        ClipColumnPaintLine(line);
    }

    private HorizontalSpan ColumnLineInkSpan(int start, int end, double pageWidth)
    {
        var left = double.PositiveInfinity;
        var right = double.NegativeInfinity;
        void Include(double x, double width, bool italic)
        {
            // Text metrics do not include italic ink overhang; retain a small allowance.
            var overhang = italic ? 3.0 : 1.0;
            left = Math.Min(left, x - overhang);
            right = Math.Max(right, x + width + overhang);
        }
        for (var i = start; i < end; i++)
        {
            var glyph = _placed[i];
            if (glyph.Sentinel || glyph.IsTextElementContinuation || IsTextHiddenInCurrentView(glyph.Fmt)
                || !CurrentReviewDisplayPolicy.RevisionDecision(glyph.Revision).IsTextVisible)
                continue;
            Include(glyph.X, glyph.W, glyph.Fmt.Italic);
            if (glyph.SourceRun?.Ruby is null)
                continue;
            var baseLeft = glyph.X;
            var baseRight = glyph.X + glyph.W;
            var j = i + 1;
            while (j < end && ReferenceEquals(_placed[j].SourceRun, glyph.SourceRun)
                && !_placed[j].Sentinel && !_placed[j].IsCell && _placed[j].Block == glyph.Block
                && _placed[j].CellTextClip == glyph.CellTextClip && Math.Abs(_placed[j].Y - glyph.Y) < 0.01)
            {
                baseLeft = Math.Min(baseLeft, _placed[j].X);
                baseRight = Math.Max(baseRight, _placed[j].X + _placed[j].W);
                var part = _placed[j];
                if (!part.IsTextElementContinuation && !IsTextHiddenInCurrentView(part.Fmt)
                    && CurrentReviewDisplayPolicy.RevisionDecision(part.Revision).IsTextVisible)
                    Include(part.X, part.W, part.Fmt.Italic);
                j++;
            }
            var parts = BuildRubyGuide(glyph.SourceRun, glyph.Fmt, baseRight - baseLeft, out _);
            foreach (var part in parts)
                Include(baseLeft + part.X, BuildForLayout(part.Text, part.Format).WidthIncludingTrailingWhitespace, part.Format.Italic);
            i = j - 1;
        }
        if (!double.IsFinite(left) || !double.IsFinite(right))
            return new(0, 0);
        return new(Math.Clamp((left - _pageLeft) / PxPerPoint, 0, pageWidth),
            Math.Clamp((right - _pageLeft) / PxPerPoint, 0, pageWidth));
    }

    private void ClipColumnPaintLine(ColumnPaintLine line)
    {
        var top = _surfacePlan.PageTopDip(line.Page);
        var clip = new Rect(_pageLeft + line.Clip.LeftPt * PxPerPoint, top,
            Math.Max(0, line.Clip.WidthPt * PxPerPoint), LayoutPaperSizeAt(line.Page).Height);
        static Rect Intersect(Rect a, Rect b)
        {
            var left = Math.Max(a.Left, b.Left);
            var top = Math.Max(a.Top, b.Top);
            return new Rect(left, top, Math.Max(0, Math.Min(a.Right, b.Right) - left),
                Math.Max(0, Math.Min(a.Bottom, b.Bottom) - top));
        }
        for (var i = line.FirstGlyph; i < line.EndGlyph; i++)
        {
            var glyph = _placed[i];
            _placed[i] = glyph with { CellTextClip = glyph.CellTextClip is { } existing ? Intersect(existing, clip) : clip };
        }
        for (var i = line.FirstHyphen; i < line.EndHyphen; i++)
        {
            var glyph = _automaticHyphenGlyphs[i];
            _automaticHyphenGlyphs[i] = glyph with { CellTextClip = glyph.CellTextClip is { } existing ? Intersect(existing, clip) : clip };
        }
    }
}
