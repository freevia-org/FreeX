using FreeX.Core.Commands;
using FreeX.Core.Model;
using Free.Shared.Localization;

namespace FreeX.App.Services;

public sealed partial class WorkbookSession
{
    public FillJustifyPlan PlanFillJustify()
    {
        if (GetCurrentSelectedRanges().Count > 1)
            return new(null, false, LocalizedTextDescriptor.Resource("FillJustify_MultipleSelections"));

        var commands = new List<IWorkbookCommand>();
        var extends = false;
        var overwrites = false;
        foreach (var sheetId in CurrentGroupedEditSheetIds())
        {
            var sheet = Workbook.GetSheet(sheetId);
            if (sheet is null)
                return new(null, false, LocalizedTextDescriptor.Resource("FillJustify_SheetNotFound"));
            var range = new GridRange(
                new CellAddress(sheetId, SelectedRange.Start.Row, SelectedRange.Start.Col),
                new CellAddress(sheetId, SelectedRange.End.Row, SelectedRange.End.Col));
            var plan = FillJustifyPlanner.Create(Workbook, sheet, range);
            if (plan.Error is not null)
                return plan;
            if (plan.Command is not null)
                commands.Add(plan.Command);
            extends |= plan.ExtendsSelection;
            overwrites |= plan.OverwritesBelowSelection;
        }
        return new(commands.Count == 0 ? null : new CompositeWorkbookCommand("Fill Justify", commands), extends,
            OverwritesBelowSelection: overwrites);
    }
}
