using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Paragraph geometry inside a drawing text box, in device-independent units.</summary>
public static class DrawingObjectParagraphGeometry
{
    private const double DipPerPoint = 96d / 72;

    public static (double Left, double Right) Insets(ParagraphFormatting format, double listIndent, bool rtl, bool firstLine)
    {
        var left = Math.Max(0, format.IndentLeftPt) * DipPerPoint;
        var right = Math.Max(0, format.IndentRightPt) * DipPerPoint;
        var useListIndent = rtl ? !format.IndentRightIsSet && format.IndentRightPt == 0
                                : !format.IndentLeftIsSet && format.IndentLeftPt == 0;
        if (useListIndent)
        {
            if (rtl) right += listIndent;
            else left += listIndent;
        }
        if (firstLine)
        {
            // A list's negative first-line indent positions its marker, not its text.
            var first = format.ListKind != ListKind.None && format.FirstLineIndentPt < 0
                ? 0 : format.FirstLineIndentPt * DipPerPoint;
            if (rtl) right = Math.Max(0, right + first);
            else left = Math.Max(0, left + first);
        }
        return (left, right);
    }

    public static double ListIndent(ParagraphFormatting format, int level, double markerWidth) =>
        format.ListLevelIndentLeftPt is { } points && !format.IndentLeftIsSet && format.IndentLeftPt == 0
            ? Math.Max(0, points) * DipPerPoint
            : DrawingObjectTextLayoutPlanner.ResolveListIndent(level, markerWidth);

    public static double MarkerOffset(ParagraphFormatting format, double markerWidth, bool rtl)
    {
        var hanging = format.FirstLineIndentIsSet || format.FirstLineIndentPt != 0
            ? format.FirstLineIndentPt : format.ListLevelFirstLineIndentPt;
        if (hanging is < 0)
            return rtl ? -hanging.Value * DipPerPoint - markerWidth : hanging.Value * DipPerPoint;
        return rtl ? 8 : -8 - markerWidth;
    }

    public static double GapBefore(DrawingObjectTextParagraphPlan? previous, DrawingObjectTextParagraphPlan current)
    {
        var format = current.Formatting;
        var sameStyle = previous is not null && previous.StyleId == current.StyleId;
        var before = sameStyle && format.ContextualSpacing == true ? 0
            : Spacing(format.SpaceBeforePt, format.SpaceBeforeIsSet, 0);
        if (previous is null)
            return before;
        var prior = previous.Formatting;
        var after = sameStyle && prior.ContextualSpacing == true ? 0
            : Spacing(prior.SpaceAfterPt, prior.SpaceAfterIsSet, 8);
        return Math.Max(before, after);
    }

    private static double Spacing(double points, bool explicitValue, double defaultValue) =>
        explicitValue || points != defaultValue ? Math.Max(0, points) * DipPerPoint : 0;

    public static double LineHeight(ParagraphFormatting format, double natural)
    {
        natural = Math.Max(1, natural);
        if (!format.LineSpacingIsSet && format.LineRule == LineSpacingRule.Multiple && format.LineSpacing == 1.15)
            return natural;
        return format.LineRule switch
        {
            LineSpacingRule.Exact => Math.Max(1, format.LineHeightPt * DipPerPoint),
            LineSpacingRule.AtLeast => Math.Max(natural, format.LineHeightPt * DipPerPoint),
            _ => natural * Math.Max(0.5, format.LineSpacing)
        };
    }
}
