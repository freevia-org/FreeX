using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class StructuredTableTopBottomFilterTests
{
    [Theory]
    [InlineData(true, false, 2, new uint[] { 2, 6 }, new uint[] { 2 })]
    [InlineData(false, false, 2, new uint[] { 5, 6 }, new uint[] { 5 })]
    [InlineData(true, true, 25, new uint[] { 2, 3, 4, 6 }, new uint[] { 2, 3, 4 })]
    [InlineData(false, true, 25, new uint[] { 3, 4, 5, 6 }, new uint[] { 3, 4, 5 })]
    public void TopBottom_RanksVisibleNumericRowsAndKeepsTies(
        bool top, bool percent, int count, uint[] hidden, uint[] owned)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        foreach (var (row, value) in new (uint, double)[] { (2, 2), (3, 5), (4, 5), (5, 9), (6, 100), (7, 999) })
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(value));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new TextValue(row == 6 ? "B" : "A"));
        }
        var table = CreateTable(sheet, 7, totals: true);
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [], false, Top10Xml(top, percent, count)));
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(1, ["A"]));

        XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);

        Assert.Equal(hidden, sheet.FilterHiddenRows.Order());
        Assert.Equal(owned, sheet.ColumnFilterOwnedRows[1].Order());
        Assert.Equal(new uint[] { 6 }, sheet.ValueFilterHiddenRows);
        Assert.DoesNotContain(7u, sheet.FilterHiddenRows);
    }

    [Fact]
    public void TopBottom_RoundTripAndUseSavedBoundary()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Amount"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(5));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new NumberValue(9));
        var table = CreateTable(sheet, 4);
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [], false, Top10Xml(true, false, 1, 5)));
        sheet.StructuredTables.Add(table);
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).GetSheetAt(0);

        Assert.Equal(new uint[] { 2 }, loaded.FilterHiddenRows);
        Assert.Equal(new uint[] { 2 }, loaded.ColumnFilterOwnedRows[1]);
        Assert.Contains("top10", loaded.StructuredTables[0].FilterColumns[0].NativeFilterXml);
    }

    [Fact]
    public void UnknownTop10Attributes_RemainNativeOnly()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        var table = CreateTable(sheet, 3);
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [], false,
            "<top10 xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' val='1' unknown='1'/>"));
        XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);
        Assert.Empty(sheet.FilterHiddenRows);
    }

    private static string Top10Xml(bool top, bool percent, int count, int? boundary = null) =>
        $"<top10 xmlns='http://schemas.openxmlformats.org/spreadsheetml/2006/main' top='{(top ? 1 : 0)}' percent='{(percent ? 1 : 0)}' val='{count}'" +
        (boundary is null ? "" : $" filterVal='{boundary}'") + "/>";

    private static StructuredTableModel CreateTable(Sheet sheet, uint lastRow, bool totals = false)
    {
        var table = new StructuredTableModel
        {
            Id = 1, Name = "T", DisplayName = "T", HasAutoFilter = true, TotalsRowShown = totals,
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, lastRow, 2))
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Amount"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Category"));
        return table;
    }
}
