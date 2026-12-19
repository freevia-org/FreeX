using FreeX.Core.Model;

namespace FreeX.App.Presentation.Shell;

/// <summary>
/// Excel deletes a sheet without asking when it holds nothing; it asks only when a selected
/// sheet has cell content or objects that would be lost.
/// </summary>
public static class DeleteSheetPromptPlanner
{
    public static bool NeedsConfirmation(IEnumerable<Sheet> sheets) => sheets.Any(HasContent);

    public static bool HasContent(Sheet sheet) =>
        sheet.IsChartsheet ||
        sheet.EnumerateCells().Any(entry => entry.Cell.HasFormula || entry.Cell.Value is not BlankValue) ||
        // Notes and threaded comments can sit on blank cells and would be lost without a prompt.
        sheet.Comments.Count > 0 ||
        sheet.ThreadedComments.Count > 0 ||
        sheet.Charts.Count > 0 ||
        sheet.PivotTables.Count > 0 ||
        sheet.StructuredTables.Count > 0 ||
        sheet.TextBoxes.Count > 0 ||
        sheet.DrawingShapes.Count > 0 ||
        sheet.Pictures.Count > 0 ||
        sheet.FormControls.Count > 0 ||
        sheet.OleObjects.Count > 0 ||
        sheet.Sparklines.Count > 0;
}
