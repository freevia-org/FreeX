namespace FreeW.Core.Model;

/// <summary>
/// Authored logical indentation and its optional physical fallbacks. Physical mirrors retain the
/// existing formatting API; a changed mirror is an edit in the paragraph's effective direction.
/// </summary>
public sealed record ParagraphLogicalIndents(double? StartPt, double? EndPt, double? LeftPt = null, double? RightPt = null)
{
    private double LeftMirror => LeftPt ?? StartPt ?? 0;
    private double RightMirror => RightPt ?? EndPt ?? 0;

    public ParagraphLogicalIndents Authored(ParagraphFormatting formatting, bool rtl)
    {
        var result = this;
        if (formatting.IndentLeftPt != LeftMirror
            || formatting.IndentLeftIsSet != (LeftPt.HasValue || StartPt.HasValue))
            result = rtl ? result with { EndPt = formatting.IndentLeftPt }
                : result with { StartPt = formatting.IndentLeftPt };
        if (formatting.IndentRightPt != RightMirror
            || formatting.IndentRightIsSet != (RightPt.HasValue || EndPt.HasValue))
            result = rtl ? result with { StartPt = formatting.IndentRightPt }
                : result with { EndPt = formatting.IndentRightPt };
        return result;
    }

    public static ParagraphFormatting Project(ParagraphFormatting formatting, bool rtl)
    {
        if (formatting.LogicalIndents is not { } native) return formatting;
        var axes = native.Authored(formatting, rtl);
        var left = (rtl ? axes.EndPt : axes.StartPt) ?? axes.LeftPt;
        var right = (rtl ? axes.StartPt : axes.EndPt) ?? axes.RightPt;
        return formatting with
        {
            IndentLeftPt = left ?? 0, IndentLeftIsSet = left.HasValue,
            IndentRightPt = right ?? 0, IndentRightIsSet = right.HasValue,
            LogicalIndents = null,
        };
    }

    /// <summary>Authors a physical dialog choice as logical axes when that is the inherited contract.</summary>
    public static ParagraphFormatting WithPhysicalEdit(ParagraphFormatting formatting, bool rtl, double left, double right,
        bool setLeft = true, bool setRight = true)
    {
        var axes = formatting.LogicalIndents?.Authored(formatting, rtl) ?? new ParagraphLogicalIndents(null, null,
            !setLeft && (formatting.IndentLeftIsSet || formatting.IndentLeftPt != 0) ? formatting.IndentLeftPt : null,
            !setRight && (formatting.IndentRightIsSet || formatting.IndentRightPt != 0) ? formatting.IndentRightPt : null);
        if (setLeft) axes = rtl ? axes with { EndPt = left } : axes with { StartPt = left };
        if (setRight) axes = rtl ? axes with { StartPt = right } : axes with { EndPt = right };
        return formatting with
        {
            LogicalIndents = axes,
            IndentLeftPt = axes.LeftMirror, IndentRightPt = axes.RightMirror,
            IndentLeftIsSet = axes.LeftPt.HasValue || axes.StartPt.HasValue,
            IndentRightIsSet = axes.RightPt.HasValue || axes.EndPt.HasValue,
        };
    }
}
