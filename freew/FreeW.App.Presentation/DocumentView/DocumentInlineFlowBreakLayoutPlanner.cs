using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Paragraph-end ownership is distinct from the source caret after an inline break.</summary>
public static class DocumentInlineFlowBreakLayoutPlanner
{
    public static bool EndsParagraphBeforeTerminalPageBreak(
        TextDocument document, InlineFlowBreakSegmentationPlan plan)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(plan);
        // OOXML splitPgBreakAndParaMark is opt-in. Without it, a terminal page break
        // ends the paragraph on the old page; following run content still needs a new line.
        return plan.Runs.Count > 0
            && plan.Runs[^1].BreakKind == InlineFlowBreakKind.Page
            && !document.CompatibilityFlags.Contains("splitPgBreakAndParaMark", StringComparer.Ordinal);
    }

    /// <summary>Model counterpart used when resolving the gap before the next paragraph.</summary>
    public static bool EndsParagraphBeforeTerminalPageBreak(TextDocument document, Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paragraph);
        // Empty literal runs can carry formatting/bookmark-adjacent metadata without
        // creating following line content. Objects and fields, even textless ones, cannot.
        var last = paragraph.Runs.LastOrDefault(run => run.IsPageBreak || run.IsColumnBreak || HasContent(run));
        return last?.IsPageBreak is true
            && !document.CompatibilityFlags.Contains("splitPgBreakAndParaMark", StringComparer.Ordinal);
    }

    private static bool HasContent(Run run) => run.Text.Length != 0
        || run.Image is not null || run.Equation is not null || run.Shape is not null
        || run.WordArt is not null || run.Ruby is not null || run.Chart is not null
        || run.EmbeddedObject is not null || run.SmartArt is not null || run.PreservedDrawing is not null
        || run.PreservedDrawingPreview is not null || run.DrawingGroup is not null || run.SubDocument is not null
        || run.FieldKind != RunFieldKind.None || run.TableFormula is not null || run.Citation is not null
        || run.CrossReference is not null || run.ComplexField is not null || run.Control is not null
        || run.FootnoteId is not null || run.EndnoteId is not null;
}
