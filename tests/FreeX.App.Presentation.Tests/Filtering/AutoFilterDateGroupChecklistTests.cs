using FreeX.App.Presentation.Filtering;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Filtering;

public sealed class AutoFilterDateGroupChecklistTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UntouchedDateGroupChecklistRetainsCalendarRuleEvenWhenAllRowsMatch(bool tableFilter)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet");
        var range = new GridRange(new CellAddress(sheet.Id, 1, 2), new CellAddress(sheet.Id, 4, 3));
        var groups = new[] { new WorksheetAutoFilterDateGroupItemModel(2024, 5, DateTimeGrouping: "month") };
        if (tableFilter)
        {
            var table = new StructuredTableModel { Id = 1, Name = "T", DisplayName = "T", Range = range, HasAutoFilter = true };
            table.Columns.Add(new StructuredTableColumnModel(1, "First"));
            table.Columns.Add(new StructuredTableColumnModel(2, "Date"));
            table.FilterColumns.Add(new StructuredTableFilterColumnModel(1, []) { DateGroups = groups });
            sheet.StructuredTables.Add(table);
        }
        else
        {
            sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
            sheet.AutoFilter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(1, []) { DateGroups = groups });
        }

        Assert.True(AutoFilterDropdownMenuPlanner.HasActiveFilterOnColumn(sheet, 3));
        Assert.False(AutoFilterDropdownMenuPlanner.HasActiveFilterOnColumn(sheet, 2));
        Assert.True(AutoFilterDropdownMenuPlanner.ShouldPreserveDateGroupFilter(sheet, range, 1, false, null, null));
        Assert.False(AutoFilterDropdownMenuPlanner.ShouldPreserveDateGroupFilter(sheet, range, 0, false, null, null));
        Assert.False(AutoFilterDropdownMenuPlanner.ShouldPreserveDateGroupFilter(sheet, range, 1, true, null, null));
        Assert.False(AutoFilterDropdownMenuPlanner.ShouldPreserveDateGroupFilter(sheet, range, 1, false, "May", null));
        Assert.False(AutoFilterDropdownMenuPlanner.ShouldPreserveDateGroupFilter(sheet, range, 1, false, null, "Equals 5"));
        Assert.False(AutoFilterDropdownMenuPlanner.ShouldPreserveDateGroupFilter(sheet,
            new GridRange(new CellAddress(sheet.Id, 5, 2), new CellAddress(sheet.Id, 8, 3)), 1, false, null, null));
    }
}
