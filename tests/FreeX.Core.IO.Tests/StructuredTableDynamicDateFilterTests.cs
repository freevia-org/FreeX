using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class StructuredTableDynamicDateFilterTests
{
    [Fact]
    public void DatePreset_PreservesSavedVisibilityAndOtherColumnOwnership()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet");
        var today = DateTimeValue.FromDateTime(DateTime.Today);
        var yesterday = DateTimeValue.FromDateTime(DateTime.Today.AddDays(-1));
        foreach (var (row, date, category) in new (uint, DateTimeValue, string)[]
        {
            (2, today, "A"), (3, yesterday, "A"), (4, today, "B"), (5, yesterday, "A")
        })
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), date);
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new TextValue(category));
        }
        sheet.HiddenRows.UnionWith([3u, 4u]);
        var table = new StructuredTableModel
        {
            Id = 1, Name = "T", DisplayName = "T", HasAutoFilter = true,
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 2))
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Date"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Category"));
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            DynamicFilter = new WorksheetAutoFilterDynamicFilterModel("today")
        });
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(1, ["A"]));

        XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);
        Assert.Equal(new uint[] { 3, 4 }, sheet.FilterHiddenRows.OrderBy(row => row));
        Assert.Equal(new uint[] { 3 }, sheet.ColumnFilterOwnedRows[1]);
        Assert.Equal(new uint[] { 4 }, sheet.ValueFilterHiddenRows);
        Assert.Empty(sheet.HiddenRows);
        Assert.Equal(new[] { "A" }, sheet.ActiveValueFilterColumns[2]);
        Assert.DoesNotContain(5u, sheet.FilterHiddenRows);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void DatePreset_MaterializesTableRowsAndRegistersColumnOwnership(bool uses1904, bool headerless)
    {
        var workbook = new Workbook("Test") { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("Sheet");
        var style = workbook.RegisterStyle(new CellStyle { NumberFormat = "yyyy-mm-dd" });
        var today = DateTime.Today;
        double Serial(DateTime date) => uses1904
            ? (date - new DateTime(1904, 1, 1)).TotalDays
            : DateTimeValue.FromDateTime(date).Value;
        var first = headerless ? 1u : 2u;
        if (!headerless)
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Date"));
        sheet.SetCell(new CellAddress(sheet.Id, first, 2), new NumberValue(Serial(today) + 0.5));
        sheet.GetCell(first, 2)!.StyleId = style;
        sheet.SetCell(new CellAddress(sheet.Id, first + 1, 2), new DateTimeValue(Serial(today.AddDays(-1))));
        sheet.SetCell(new CellAddress(sheet.Id, first + 2, 2), new NumberValue(Serial(today)));
        sheet.SetCell(new CellAddress(sheet.Id, first + 3, 2), new TextValue("Totals"));
        var table = new StructuredTableModel
        {
            Id = 1, Name = "T", DisplayName = "T", HasAutoFilter = true,
            HeaderRowCount = headerless ? 0 : 1, TotalsRowShown = true,
            Range = new GridRange(new CellAddress(sheet.Id, 1, 2), new CellAddress(sheet.Id, first + 3, 2))
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Date"));
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            DynamicFilter = new WorksheetAutoFilterDynamicFilterModel("today")
        });

        XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);
        Assert.Equal(new[] { first + 1, first + 2 }, sheet.FilterHiddenRows.OrderBy(row => row));
        Assert.Equal(new[] { first + 1, first + 2 }, sheet.ColumnFilterOwnedRows[2].OrderBy(row => row));
        Assert.Empty(sheet.ActiveValueFilterColumns);
        Assert.Empty(sheet.ValueFilterHiddenRows);
        Assert.DoesNotContain(first + 3, sheet.FilterHiddenRows);
    }
}
