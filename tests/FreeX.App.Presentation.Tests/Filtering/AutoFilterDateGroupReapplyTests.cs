using FreeX.App.Presentation.Filtering;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Filtering;

public sealed class AutoFilterDateGroupReapplyTests
{
    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook => workbook;
        public Sheet GetSheet(SheetId sheetId) => workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Reapply_CombinesDateGroupsValuesAndBlanksWithoutReplacingMetadata(bool tableFilter, bool uses1904)
    {
        var workbook = new Workbook("Book") { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("Sheet");
        var dateStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "yyyy-mm-dd" });
        double Serial(DateTime date) => uses1904
            ? (date - new DateTime(1904, 1, 1)).TotalDays
            : DateTimeValue.FromDateTime(date).Value;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(Serial(new DateTime(2024, 5, 6, 12, 0, 0))));
        sheet.GetCell(2, 1)!.StyleId = dateStyle;
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(Serial(new DateTime(2024, 6, 1))));
        sheet.GetCell(3, 1)!.StyleId = dateStyle;
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new DateTimeValue(Serial(new DateTime(2024, 5, 15))));
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), new TextValue("Other"));
        // Row 6 is blank. Row 7 has the same serial as a date but General format.
        sheet.SetCell(new CellAddress(sheet.Id, 7, 1), new NumberValue(Serial(new DateTime(2024, 5, 6))));
        sheet.SetCell(new CellAddress(sheet.Id, 8, 1), new DateTimeValue(Serial(new DateTime(2023, 5, 6))));
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 8, 1));
        var groups = new[] { new WorksheetAutoFilterDateGroupItemModel(Year: 2024, Month: 5, DateTimeGrouping: "month") };

        if (tableFilter)
        {
            var table = new StructuredTableModel { Id = 1, Name = "T", DisplayName = "T", Range = range, HasAutoFilter = true };
            table.Columns.Add(new StructuredTableColumnModel(1, "Date"));
            table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, ["Other"], IncludeBlank: true) { DateGroups = groups });
            sheet.StructuredTables.Add(table);
        }
        else
        {
            sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
            sheet.AutoFilter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, ["Other"], IncludeBlank: true) { DateGroups = groups });
        }

        var plan = new WorksheetFilterWorkflowSession().CreateReapplyPlan(sheet);
        Assert.NotNull(plan);
        var command = plan.CreateCommand("Reapply Filters");
        var context = new TestCommandContext(workbook);
        Assert.True(command.Apply(context).Success);
        Assert.Equal(new uint[] { 3, 7, 8 }, sheet.FilterHiddenRows.OrderBy(row => row));
        Assert.Same(groups, tableFilter
            ? sheet.StructuredTables[0].FilterColumns[0].DateGroups
            : sheet.AutoFilter!.FilterColumns[0].DateGroups);
        command.Revert(context);
        Assert.Empty(sheet.FilterHiddenRows);
    }

    [Theory]
    [InlineData("year", 0)]
    [InlineData("month", 1)]
    [InlineData("day", 2)]
    [InlineData("hour", 3)]
    [InlineData("minute", 4)]
    [InlineData("second", 5)]
    public void DateGroup_MatchesThroughItsDeclaredPrecision(string grouping, int precision)
    {
        var start = new DateTime(2024, 5, 6, 7, 8, 9);
        var criterion = new DateGroupFilterCriterion(
            [new WorksheetAutoFilterDateGroupItemModel(2024, 5, 6, 7, 8, 9, grouping)], [], false);
        var inside = precision switch
        {
            0 => start.AddMonths(1),
            1 => start.AddDays(1),
            2 => start.AddHours(1),
            3 => start.AddMinutes(1),
            4 => start.AddSeconds(1),
            _ => start.AddMilliseconds(500)
        };
        var outside = precision switch
        {
            0 => start.AddYears(1),
            1 => start.AddMonths(1),
            2 => start.AddDays(1),
            3 => start.AddHours(1),
            4 => start.AddMinutes(1),
            _ => start.AddSeconds(1)
        };
        Assert.True(criterion.Matches(DateTimeValue.FromDateTime(inside)));
        Assert.False(criterion.Matches(DateTimeValue.FromDateTime(outside)));
    }
}
