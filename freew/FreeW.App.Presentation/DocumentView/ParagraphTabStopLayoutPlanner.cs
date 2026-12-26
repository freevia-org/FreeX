using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public sealed record TabFollowingSegment(int EndIndex, double WidthDip, double? DecimalOffsetDip);

public sealed record ParagraphTabStopResolution(
    double StopPositionDip,
    TabStopAlignment Alignment,
    TabLeader Leader,
    bool IsExplicit);

public sealed record ParagraphTabStopPlacementPlan(
    double StopPositionDip,
    double SegmentStartDip,
    double AdvanceDip,
    TabStopAlignment Alignment,
    TabLeader Leader,
    bool IsExplicit)
{
    public bool HasLeader => Leader != TabLeader.None && AdvanceDip > ParagraphTabStopLayoutPlanner.SameStopToleranceDip;
}

public static class ParagraphTabStopLayoutPlanner
{
    public const double SameStopToleranceDip = 0.5;
    private const double SameStopTolerancePt = 0.01;
    public const double MinimumAdvanceDip = 1.0;

    // Choose the final separator inside the first numeric token, not punctuation in trailing prose.
    public static int FindDecimalSeparator(string text)
    {
        var index = 0;
        while (index < text.Length && !char.IsDigit(text[index]))
            index++;

        if (index == text.Length)
            return -1;

        var separator = index > 0 && text[index - 1] is '.' or ',' ? index - 1 : -1;
        while (index < text.Length)
        {
            if (char.IsDigit(text[index]))
                index++;
            else if (text[index] is '.' or ',' &&
                     ((index + 1 == text.Length && separator < 0) ||
                      (index + 1 < text.Length && char.IsDigit(text[index + 1]))))
                separator = index++;
            else
                break;
        }

        return separator;
    }

    // Scan the logical segment, not the current visual line. The caller supplies
    // native measured advances so formatting changes remain measurable.
    public static TabFollowingSegment MeasureFollowingSegment(
        int start, int end, Func<int, char> characterAt, Func<int, double> advanceAt,
        Func<int, bool>? isFlowBreak = null)
    {
        var width = 0.0;
        double? decimalOffset = null;
        var index = start;
        for (; index < end; index++)
        {
            var ch = characterAt(index);
            if (ch == '\t' || isFlowBreak?.Invoke(index) == true)
                break;
            width += Math.Max(0, advanceAt(index));
        }
        var text = new string(Enumerable.Range(start, index - start).Select(characterAt).ToArray());
        var separator = FindDecimalSeparator(text);
        if (separator >= 0)
        {
            decimalOffset = 0;
            for (var i = start; i < start + separator; i++)
                decimalOffset += Math.Max(0, advanceAt(i));
        }
        return new TabFollowingSegment(index, width, decimalOffset);
    }

    public static ParagraphTabStopPlacementPlan ConstrainToLine(
        ParagraphTabStopPlacementPlan plan, double penDip, double segmentWidthDip, double lineEndDip)
    {
        // Left tabs retain their stop even when the following text wraps.
        // A trailing empty tab may still be collapsed at the cell edge.
        if (plan.Alignment == TabStopAlignment.Left && segmentWidthDip > 0)
            return plan;

        var room = lineEndDip - penDip - Math.Max(0, segmentWidthDip);
        if (plan.AdvanceDip > room && room >= MinimumAdvanceDip)
            return plan with { AdvanceDip = room, SegmentStartDip = penDip + room };
        if (room < MinimumAdvanceDip && segmentWidthDip <= 0)
            return plan with { AdvanceDip = 0, SegmentStartDip = penDip };
        // The text itself cannot fit: retain the placement and allow normal wrapping.
        return plan;
    }

    public static ParagraphTabStopResolution ResolveNextStop(
        double penPositionDip,
        IEnumerable<TabStop> tabStops,
        double defaultTabStopPt,
        double dipPerPoint)
    {
        var safeDipPerPoint = Math.Max(0.01, dipPerPoint);
        foreach (var stop in ResolveEffectiveStops(tabStops))
        {
            if (stop.Alignment == TabStopAlignment.Bar)
                continue;
            var stopDip = stop.PositionPt * safeDipPerPoint;
            if (stopDip > penPositionDip + SameStopToleranceDip)
                return new ParagraphTabStopResolution(stopDip, stop.Alignment, stop.Leader, IsExplicit: true);
        }

        var interval = Math.Max(MinimumAdvanceDip, defaultTabStopPt * safeDipPerPoint);
        var next = (Math.Floor(penPositionDip / interval) + 1) * interval;
        return new ParagraphTabStopResolution(next, TabStopAlignment.Left, TabLeader.None, IsExplicit: false);
    }

    // Bar stops paint a rule at the margin-relative position; they never advance a tab.
    public static IReadOnlyList<double> BarPositionsDip(IEnumerable<TabStop> tabStops, double dipPerPoint) =>
        !tabStops.Any(stop => stop.Alignment == TabStopAlignment.Bar) ? [] : ResolveEffectiveStops(tabStops)
            .Where(stop => stop.Alignment == TabStopAlignment.Bar)
            .Select(stop => stop.PositionPt * Math.Max(0.01, dipPerPoint))
            .ToArray();

    private static IReadOnlyList<TabStop> ResolveEffectiveStops(IEnumerable<TabStop> tabStops)
    {
        var effective = new List<TabStop>();
        foreach (var stop in tabStops)
        {
            effective.RemoveAll(candidate =>
                Math.Abs(candidate.PositionPt - stop.PositionPt) <= SameStopTolerancePt);
            if (!stop.IsClear)
                effective.Add(stop);
        }

        effective.Sort((left, right) => left.PositionPt.CompareTo(right.PositionPt));
        return effective;
    }

    public static ParagraphTabStopPlacementPlan BuildPlacementPlan(
        double penPositionDip,
        double followingSegmentWidthDip,
        IEnumerable<TabStop> tabStops,
        double defaultTabStopPt,
        double dipPerPoint,
        double? decimalAlignmentOffsetDip = null)
    {
        var resolution = ResolveNextStop(penPositionDip, tabStops, defaultTabStopPt, dipPerPoint);
        var segmentWidth = Math.Max(0, followingSegmentWidthDip);
        var decimalOffset = decimalAlignmentOffsetDip is { } offset
            ? Math.Clamp(offset, 0, segmentWidth)
            : segmentWidth;
        var desiredSegmentStart = AlignedSegmentStart(
            resolution.StopPositionDip, resolution.Alignment, segmentWidth, decimalOffset);
        var segmentStart = Math.Max(penPositionDip + MinimumAdvanceDip, desiredSegmentStart);
        return new ParagraphTabStopPlacementPlan(
            resolution.StopPositionDip,
            segmentStart,
            segmentStart - penPositionDip,
            resolution.Alignment,
            resolution.Leader,
            resolution.IsExplicit);
    }

    public static double AlignedSegmentStart(
        double stopDip, TabStopAlignment alignment, double segmentWidthDip, double? decimalOffsetDip)
    {
        var width = Math.Max(0, segmentWidthDip);
        var decimalOffset = decimalOffsetDip is { } offset ? Math.Clamp(offset, 0, width) : width;
        return alignment switch
        {
            TabStopAlignment.Center => stopDip - width / 2,
            TabStopAlignment.Right => stopDip - width,
            TabStopAlignment.Decimal => stopDip - decimalOffset,
            _ => stopDip
        };
    }

    public static double ComputeTabAdvance(
        double penPositionDip,
        IEnumerable<TabStop> tabStops,
        double defaultTabStopPt,
        double dipPerPoint)
    {
        var stop = ResolveNextStop(penPositionDip, tabStops, defaultTabStopPt, dipPerPoint);
        return Math.Max(MinimumAdvanceDip, stop.StopPositionDip - penPositionDip);
    }
}
