using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>
/// Owns the renderer-neutral decision for Word's omitted application-default
/// paragraph line spacing. Native renderers retain their own font-metric scale.
/// </summary>
public static class ImportedWordLineSpacingPlanner
{
    /// <summary>Apply the shared display-only clearance used by the WPF Word import surface.</summary>
    public static ParagraphFormatting ApplyHeadingClearance(
        TextDocument document, Paragraph paragraph, ParagraphFormatting formatting)
    {
        if (!document.UseWordApplicationDefaultRunFormatting)
            return formatting;
        var clearance = paragraph.StyleId?.ToUpperInvariant() switch
        {
            "HEADING1" => 3.0,
            "TITLE" => 4.5,
            _ => 0.0
        };
        return clearance > 0 ? formatting with { SpaceAfterPt = formatting.SpaceAfterPt + clearance } : formatting;
    }

    public static bool UsesApplicationDefaultLineSpacing(
        TextDocument document,
        ParagraphFormatting formatting)
    {
        ArgumentNullException.ThrowIfNull(document);

        return document.UseWordApplicationDefaultLineSpacing &&
               !formatting.LineSpacingIsSet &&
               formatting.LineRule == LineSpacingRule.Multiple &&
               Math.Abs(formatting.LineSpacing - ParagraphFormatting.Default.LineSpacing) <= 0.0001;
    }

    public static bool UsesApplicationDefaultRunLineHeightCalibration(
        TextDocument document,
        ParagraphFormatting formatting)
    {
        return document.UseWordApplicationDefaultRunFormatting &&
               UsesApplicationDefaultLineSpacing(document, formatting);
    }
}
