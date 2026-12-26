using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class WorksheetDateGroupMaterializationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DateGroups_MaterializeFormattedSerialsAndKeepValuesAndBlanks(bool uses1904)
    {
        var workbook = new Workbook("Test") { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("Data");
        var style = workbook.RegisterStyle(new CellStyle { NumberFormat = "yyyy-mm-dd hh:mm:ss" });
        double Serial(DateTime date) => uses1904
            ? (date - new DateTime(1904, 1, 1)).TotalDays
            : DateTimeValue.FromDateTime(date).Value;
        var march = new DateTime(2024, 3, 10, 12, 30, 45);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
        foreach (var (row, date) in new (uint, DateTime)[] { (2, march), (3, march.AddMonths(1)), (4, march.AddYears(1)) })
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(Serial(date)));
            sheet.GetCell(row, 1)!.StyleId = style;
        }
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), new NumberValue(Serial(march)));
        sheet.SetCell(new CellAddress(sheet.Id, 6, 1), new TextValue("Other"));
        var filter = new WorksheetAutoFilterModel("A1:A7", null);
        filter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, ["Other"], true)
        {
            DateGroups = [new(2024, 3, DateTimeGrouping: "month")]
        });
        sheet.AutoFilter = filter;

        XlsxWorksheetAutoFilterMaterializer.MaterializeFilters(sheet, workbook);

        Assert.Equal(new uint[] { 3, 4, 5 }, sheet.FilterHiddenRows.Order());
        Assert.Equal(new uint[] { 3, 4, 5 }, sheet.ColumnFilterOwnedRows[1].Order());
        Assert.Empty(sheet.ValueFilterHiddenRows);
    }

    [Theory]
    [InlineData("year", true)]
    [InlineData("month", true)]
    [InlineData("day", true)]
    [InlineData("hour", true)]
    [InlineData("minute", true)]
    [InlineData("second", true)]
    [InlineData("invalid", false)]
    public void DateGroup_ValidatesGrouping(string grouping, bool supported)
    {
        var group = new WorksheetAutoFilterDateGroupItemModel(2024, 3, 10, 12, 30, 45, grouping);
        Assert.Equal(supported, XlsxDateGroupFilterMatcher.IsSupported(group));
    }

    [Fact]
    public void DateGroups_RespectPersistedVisibleRows()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), DateTimeValue.FromDateTime(new DateTime(2023, 1, 1)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), DateTimeValue.FromDateTime(new DateTime(2023, 2, 1)));
        sheet.HiddenRows.Add(2);
        var filter = new WorksheetAutoFilterModel("A1:A3", null);
        filter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, [])
        {
            DateGroups = [new(2024, DateTimeGrouping: "year")]
        });
        sheet.AutoFilter = filter;

        XlsxWorksheetAutoFilterMaterializer.MaterializeFilters(sheet, workbook);

        Assert.Equal(new uint[] { 2 }, sheet.FilterHiddenRows);
        Assert.Equal(new uint[] { 2 }, sheet.ColumnFilterOwnedRows[1]);
        Assert.Empty(sheet.HiddenRows);
    }
    [Fact]
    public void DateGroups_RoundTripThroughXlsxWithoutSavedHiddenRows()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var style = workbook.RegisterStyle(new CellStyle { NumberFormat = "yyyy-mm-dd" });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(DateTimeValue.FromDateTime(new DateTime(2024, 3, 10)).Value));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(DateTimeValue.FromDateTime(new DateTime(2024, 4, 10)).Value));
        sheet.GetCell(2, 1)!.StyleId = style;
        sheet.GetCell(3, 1)!.StyleId = style;
        var filter = new WorksheetAutoFilterModel("A1:A3", null);
        filter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, [])
        {
            DateGroups = [new(2024, 3, DateTimeGrouping: "month")]
        });
        sheet.AutoFilter = filter;
        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).GetSheetAt(0);

        Assert.Single(loaded.AutoFilter!.FilterColumns[0].DateGroups);
        Assert.Equal(new uint[] { 3 }, loaded.FilterHiddenRows);
        Assert.Equal(new uint[] { 3 }, loaded.ColumnFilterOwnedRows[1]);
    }
}
