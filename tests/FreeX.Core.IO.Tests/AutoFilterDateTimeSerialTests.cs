using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class AutoFilterDateTimeSerialTests
{
    [Theory]
    [InlineData("greaterThan", "45000.5", true)]
    [InlineData("greaterThan", "45000.75", false)]
    [InlineData("lessThan", "45000.8", true)]
    [InlineData(null, "45000.75", true)]
    [InlineData("notEqual", "45000.75", false)]
    public void ImportedAndReappliedNumericFilters_CompareTheEntireDateSerial(
        string? operation, string threshold, bool expected)
    {
        var filters = new WorksheetAutoFilterColumnModel(0, [])
        {
            CustomFilters = [new WorksheetAutoFilterCustomFilterModel(operation, threshold)]
        };
        Assert.True(XlsxWorksheetAutoFilterCustomFilterMatcher.TryCreate(filters, out var imported));
        var reapplied = CustomFilterModelReconstructor.Reconstruct(filters.CustomFilters, useAnd: false);
        Assert.NotNull(reapplied);

        foreach (var value in new ScalarValue[] { new DateTimeValue(45000.75), new NumberValue(45000.75) })
        {
            Assert.Equal(expected, imported!(value));
            Assert.Equal(expected, reapplied.Matches(value));
        }
    }

    [Fact]
    public void MaterializingNumericFilter_PreservesTimeOfDayOnDateFormattedCells()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new DateTimeValue(45000.25));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new DateTimeValue(45000.75));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new NumberValue(45000.75));
        sheet.AutoFilter = new WorksheetAutoFilterModel("A1:A4", null);
        sheet.AutoFilter.FilterColumns.Add(new WorksheetAutoFilterColumnModel(0, [])
        {
            CustomFilters = [new WorksheetAutoFilterCustomFilterModel("greaterThan", "45000.5")]
        });

        XlsxWorksheetAutoFilterMaterializer.MaterializeFilters(sheet);

        Assert.Equal([2u], sheet.FilterHiddenRows.OrderBy(row => row).ToArray());
    }
}