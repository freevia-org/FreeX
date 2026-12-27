using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Placement of a Word positional tab in margin-relative coordinates.</summary>
public sealed record PositionalTabPlacement(double AnchorDip, double SegmentStartDip, double AdvanceDip,
    TabLeader Leader, bool RequiresNextLine);

public static class PositionalTabLayoutPlanner
{
    /// <summary>
    /// Positional tabs ignore custom and default tab stops. The alignment point is measured against
    /// the text margins or paragraph indents, and moves to the next line if already passed.
    /// </summary>
    public static PositionalTabPlacement Build(PositionalTab tab, double penDip, double followingWidthDip,
        double marginWidthDip, double leftIndentDip, double rightIndentDip)
    {
        var left = tab.RelativeTo == PositionalTabRelativeTo.Indent ? leftIndentDip : 0;
        var right = tab.RelativeTo == PositionalTabRelativeTo.Indent ? marginWidthDip - rightIndentDip : marginWidthDip;
        var anchor = tab.Alignment switch
        {
            PositionalTabAlignment.Center => (left + right) / 2,
            PositionalTabAlignment.Right => right,
            _ => left,
        };
        var start = tab.Alignment switch
        {
            PositionalTabAlignment.Center => anchor - Math.Max(0, followingWidthDip) / 2,
            PositionalTabAlignment.Right => anchor - Math.Max(0, followingWidthDip),
            _ => anchor,
        };
        var nextLine = penDip > anchor + ParagraphTabStopLayoutPlanner.SameStopToleranceDip;
        start = Math.Max(penDip, start);
        return new(anchor, start, start - penDip, tab.Leader, nextLine);
    }
}
