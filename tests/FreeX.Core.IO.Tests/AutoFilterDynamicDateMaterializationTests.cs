using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class AutoFilterDynamicDateMaterializationTests
{
    [Theory]
    [InlineData(false, "thisQuarter", 0)]
    [InlineData(true, "thisQuarter", 0)]
    [InlineData(false, "lastQuarter", -3)]
    [InlineData(true, "lastQuarter", -3)]
    [InlineData(false, "nextQuarter", 3)]
    [InlineData(true, "nextQuarter", 3)]
    public void RelativeQuarter_MaterializesDateSerialsAcrossQuarterBoundaries(bool uses1904, string token, int monthOffset)
    {
        var workbook = new Workbook("Test") { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("Sheet");
        var style = workbook.RegisterStyle(new CellStyle { NumberFormat = "yyyy-mm-dd" });
        var today = DateTime.Today;
        var firstMonth = ((today.Month - 1) / 3) * 3 + 1;
        var start = new DateTime(today.Year, firstMonth, 1).AddMonths(monthOffset);
        var endExclusive = start.AddMonths(3);
        double Serial(DateTime date) => uses1904
            ? (date - new DateTime(1904, 1, 1)).TotalDays
            : DateTimeValue.FromDateTime(date).Value;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
        foreach (var (row, value) in new (uint, double)[]
        {
            (2, Serial(start) - 0.25), (3, Serial(start)),
            (4, Serial(endExclusive) - 0.25), (5, Serial(endExclusive))
        })
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(value));
            sheet.GetCell(row, 1)!.StyleId = style;
        }

        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:A5", null);
        sheet.AutoFilter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, [])
        {
            DynamicFilter = new WorksheetAutoFilterDynamicFilterModel(token)
        });
        XlsxWorksheetAutoFilterMaterializer.MaterializeFilters(sheet, workbook);
        Assert.Equal(new uint[] { 2, 5 }, sheet.FilterHiddenRows.OrderBy(row => row));
    }

    [Theory]
    [InlineData(false, "today")]
    [InlineData(true, "today")]
    [InlineData(false, "thisMonth")]
    [InlineData(true, "thisMonth")]
    public void DynamicDateFilter_UsesDateFormattedSerialsAndWorkbookDateSystem(bool uses1904, string token)
    {
        var (workbook, sheet, range) = CreateSheet(uses1904);
        sheet.AutoFilter!.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, [])
        {
            DynamicFilter = new WorksheetAutoFilterDynamicFilterModel(token)
        });
        XlsxWorksheetAutoFilterMaterializer.MaterializeFilters(sheet, workbook);

        var (liveWorkbook, liveSheet, liveRange) = CreateSheet(uses1904);
        var command = new FilterConditionCommand(liveSheet.Id, liveRange, 0, new DynamicDateFilterCriterion(token));
        Assert.True(command.Apply(new TestCommandContext(liveWorkbook)).Success);
        Assert.Equal(new uint[] { 4, 5, 6 }, sheet.FilterHiddenRows.OrderBy(row => row));
        Assert.Equal(liveSheet.FilterHiddenRows.OrderBy(row => row), sheet.FilterHiddenRows.OrderBy(row => row));
    }

    [Fact]
    public void DynamicDateFilter_StillTrustsSavedVisibility()
    {
        var (workbook, sheet, _) = CreateSheet(uses1904: true);
        sheet.AutoFilter!.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, [])
        {
            DynamicFilter = new WorksheetAutoFilterDynamicFilterModel("today")
        });
        sheet.HiddenRows.Add(4);
        XlsxWorksheetAutoFilterMaterializer.MaterializeFilters(sheet, workbook);
        Assert.DoesNotContain(5u, sheet.FilterHiddenRows);
        Assert.DoesNotContain(6u, sheet.FilterHiddenRows);
    }

    private static (Workbook Workbook, Sheet Sheet, GridRange Range) CreateSheet(bool uses1904)
    {
        var workbook = new Workbook("Test") { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("Sheet");
        var dateStyle = workbook.RegisterStyle(new CellStyle { NumberFormat = "yyyy-mm-dd" });
        var today = DateTime.Today;
        var serial = uses1904
            ? (today - new DateTime(1904, 1, 1)).TotalDays
            : DateTimeValue.FromDateTime(today).Value;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(serial + 0.5));
        sheet.GetCell(2, 1)!.StyleId = dateStyle;
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new DateTimeValue(serial));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new NumberValue(serial)); // General, not a date
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), new NumberValue(serial - 40));
        sheet.GetCell(5, 1)!.StyleId = dateStyle;
        sheet.SetCell(new CellAddress(sheet.Id, 6, 1), new DateTimeValue(double.MaxValue));
        var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 6, 1));
        sheet.AutoFilter = new WorksheetAutoFilterModel(range.ToString(), null);
        return (workbook, sheet, range);
    }
}
