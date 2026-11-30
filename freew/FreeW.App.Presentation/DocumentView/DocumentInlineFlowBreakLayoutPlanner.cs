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
}
