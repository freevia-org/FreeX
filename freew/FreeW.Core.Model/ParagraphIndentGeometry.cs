namespace FreeW.Core.Model;

/// <summary>Physical paragraph edges in points for a particular printed page.</summary>
public readonly record struct ParagraphIndentGeometry(double LeftPt, double RightPt, double FirstLinePt);

public static class ParagraphIndentPlanner
{
    /// <summary>
    /// Resolve inside/outside indents on a one-based physical page. Word ignores mirrorIndents
    /// in table cells. Do not use a displayed page number, which can restart in a section.
    /// </summary>
    public static ParagraphIndentGeometry Resolve(
        ParagraphFormatting formatting, int physicalPage, bool inTable = false, bool swapMirrorIndents = false)
    {
        ArgumentNullException.ThrowIfNull(formatting);
        ArgumentOutOfRangeException.ThrowIfLessThan(physicalPage, 1);
        // The Word compatibility setting exchanges the authored inside/outside values
        // before mapping them onto the physical page.
        var swap = formatting.MirrorIndents == true && !inTable && ((physicalPage % 2 == 1) ^ swapMirrorIndents);
        return new ParagraphIndentGeometry(
            swap ? formatting.IndentRightPt : formatting.IndentLeftPt,
            swap ? formatting.IndentLeftPt : formatting.IndentRightPt,
            formatting.FirstLineIndentPt);
    }
}
