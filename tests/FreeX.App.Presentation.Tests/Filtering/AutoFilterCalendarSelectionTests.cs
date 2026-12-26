using FreeX.App.Presentation.Filtering;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Filtering;

public sealed class AutoFilterCalendarSelectionTests
{
    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook => workbook;
        public Sheet GetSheet(SheetId id) => workbook.GetSheet(id) ?? throw new KeyNotFoundException();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectedMonthPersistsAndIncludesNewDatesOnReapply(bool tableFilter)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 1));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), DateTimeValue.FromDateTime(new DateTime(2024, 5, 1)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), DateTimeValue.FromDateTime(new DateTime(2024, 6, 1)));
        if (tableFilter)
        {
            var table = new StructuredTableModel { Id = 1, Name = "T", DisplayName = "T", Range = range, HasAutoFilter = true };
            table.Columns.Add(new StructuredTableColumnModel(1, "Date"));
            sheet.StructuredTables.Add(table);
        }
        else
            sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);

        var items = new[]
        {
            new AutoFilterDialogItem("May 1", "may", true, 2024, 5, 1),
            new AutoFilterDialogItem("June 1", "june", false, 2024, 6, 1)
        };
        var selection = new AutoFilterCalendarSelection();
        selection.SetGroup(AutoFilterChecklistHierarchyPlanner.MonthKey(2024, 5), true, null, items);
        var result = selection.Apply(AutoFilterMenuPlanner.BuildResult(items, null, null), items);
        Assert.Empty(result.SelectedValues);
        Assert.Equal("month", Assert.Single(result.DateGroups!).DateTimeGrouping);
        var workflow = new WorksheetFilterWorkflowSession();
        var plan = workflow.PlanDialogResult(sheet, range, 0, result);
        Assert.True(plan.Success);
        var context = new Context(workbook);
        Assert.True(plan.CreateCommand().Apply(context).Success);
        var groups = tableFilter ? sheet.StructuredTables[0].FilterColumns[0].DateGroups : sheet.AutoFilter!.FilterColumns[0].DateGroups;
        Assert.Equal(5, Assert.Single(groups).Month);
        Assert.Contains(3u, sheet.FilterHiddenRows);

        object originalColumn = tableFilter
            ? sheet.StructuredTables[0].FilterColumns[0]
            : sheet.AutoFilter!.FilterColumns[0];
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), DateTimeValue.FromDateTime(new DateTime(2024, 5, 20)));
        var reapply = workflow.CreateReapplyPlan(sheet);
        Assert.NotNull(reapply);
        Assert.True(reapply.CreateCommand("Reapply Filters").Apply(context).Success);
        Assert.Same(originalColumn, tableFilter
            ? sheet.StructuredTables[0].FilterColumns[0]
            : sheet.AutoFilter!.FilterColumns[0]);
        Assert.DoesNotContain(4u, sheet.FilterHiddenRows);
        Assert.Contains(3u, sheet.FilterHiddenRows);
    }

    [Fact]
    public void ExistingTimeGroupsSurviveUnrelatedEditsWithoutTreatingWholeDayAsSelected()
    {
        var items = new[]
        {
            new AutoFilterDialogItem("May 1", "one", true, 2024, 5, 1),
            new AutoFilterDialogItem("June 1", "two", true, 2024, 6, 1),
            new AutoFilterDialogItem("Other", "other", true)
        };
        var hour = new WorksheetAutoFilterDateGroupItemModel(2024, 5, 1, 12, DateTimeGrouping: "hour");
        var selection = new AutoFilterCalendarSelection([hour]);
        selection.SetGroup(AutoFilterChecklistHierarchyPlanner.MonthKey(2024, 6), true, null, items);
        var result = selection.Apply(AutoFilterMenuPlanner.BuildResult(items, null, null), items);
        Assert.Contains(hour, result.DateGroups!);
        Assert.Contains("one", result.SelectedValues);
        Assert.Contains("other", result.SelectedValues);
        Assert.DoesNotContain("two", result.SelectedValues);
    }

    [Fact]
    public void EditingWithinGroupFallsBackToSelectedValuesAndSearchDoesNotExpandGroups()
    {
        var items = new[]
        {
            new AutoFilterDialogItem("May 1", "one", true, 2024, 5, 1),
            new AutoFilterDialogItem("May 2", "two", false, 2024, 5, 2)
        };
        var selection = new AutoFilterCalendarSelection();
        selection.SetGroup(AutoFilterChecklistHierarchyPlanner.YearKey(2024), true, null, items);
        selection.SetValue(items[1]);
        var result = selection.Apply(AutoFilterMenuPlanner.BuildResult(items, null, null), items);
        Assert.Null(result.DateGroups);
        Assert.Equal(new[] { "one" }, result.SelectedValues);
        selection.SetGroup(AutoFilterChecklistHierarchyPlanner.MonthKey(2024, 5), true, "May", items);
        Assert.Null(selection.Apply(AutoFilterMenuPlanner.BuildResult(items, "May", null), items).DateGroups);
    }
}
