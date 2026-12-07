using FreeX.Core.Model;

namespace FreeX.App.Presentation.QuickAnalysis;

/// <summary>Plans Excel's Quick Analysis button at the lower-right edge of a useful selection.</summary>
public static class QuickAnalysisSelectionAffordancePlanner
{
    public static GridRange? Plan(Sheet? sheet, GridRange? selection)
    {
        if (sheet is null || selection is not { } range ||
            QuickAnalysisSelectionInterpreter.ClassifyEligibility(range) != QuickAnalysisSelectionEligibility.Eligible ||
            range.Start.Sheet != sheet.Id ||
            sheet.GetContentUsedRange() is not { } contentRange ||
            !GridRange.TryIntersect(range, contentRange, out _))
        {
            return null;
        }

        return range;
    }
}
