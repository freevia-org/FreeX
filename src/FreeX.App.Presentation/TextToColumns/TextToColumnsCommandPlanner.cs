using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.TextToColumns;

public static class TextToColumnsCommandPlanner
{
    public static IWorkbookCommand CreateCommand(
        Workbook workbook,
        IReadOnlyList<SheetId> targetSheetIds,
        SheetId currentSheetId,
        GridRange sourceRange,
        TextToColumnsDialogResult result,
        TextToColumnsTypedEntryParser? typedEntryParser = null)
    {
        var plans = TextToColumnsApplyPlanner.BuildSheetPlans(workbook, targetSheetIds, sourceRange, result, typedEntryParser);
        if (plans.Any(plan => plan.ExceedsWorksheetBounds))
            return new OutsideBoundsCommand();

        if (plans.Count <= 1)
        {
            var plan = plans.Count == 0 ? null : plans[0];
            return new EditCellsCommand(plan?.SheetId ?? currentSheetId, plan?.Edits ?? []);
        }

        return new CompositeWorkbookCommand(
            "Text to Columns",
            plans
                .Select(plan => (IWorkbookCommand)new EditCellsCommand(plan.SheetId, plan.Edits))
                .ToList());
    }

    private sealed class OutsideBoundsCommand : IWorkbookCommand
    {
        public string Label => "Text to Columns";
        public CommandOutcome Apply(ICommandContext context) => new(false, TextToColumnsApplyPlanner.OutsideBoundsMessage);
        public void Revert(ICommandContext context) { }
    }
}
