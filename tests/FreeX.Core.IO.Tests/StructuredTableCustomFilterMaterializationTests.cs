using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class StructuredTableCustomFilterMaterializationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CustomFilters_UseAndOrAndRespectTableBounds(bool and)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        foreach (var (row, value) in new (uint, double)[] { (2, 1), (3, 5), (4, 9), (5, 11) })
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(value));
        var table = CreateTable(sheet, 6, totals: true);
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            CustomFilters = [new("greaterThan", "3"), new("lessThan", "10")],
            CustomFiltersAnd = and
        });

        XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);

        uint[] expected = and ? [2, 5] : [];
        Assert.Equal(expected, sheet.FilterHiddenRows.Order());
        Assert.Equal(expected, sheet.ColumnFilterOwnedRows.GetValueOrDefault(1u, new HashSet<uint>()).Order());
        Assert.Empty(sheet.ValueFilterHiddenRows);
        Assert.DoesNotContain(6u, sheet.FilterHiddenRows);
    }

    [Fact]
    public void CustomFilters_WildcardEqualityAndSavedVisibility()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Apple"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Pear"));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("Apricot"));
        sheet.HiddenRows.Add(3);
        var table = CreateTable(sheet, 4);
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            CustomFilters = [new("equal", "A*")]
        });

        XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);

        Assert.Equal(new uint[] { 3 }, sheet.FilterHiddenRows);
        Assert.Equal(new uint[] { 3 }, sheet.ColumnFilterOwnedRows[1]);
        Assert.Empty(sheet.HiddenRows);
    }

    [Fact]
    public void UnsupportedCustomFilter_DoesNotHideAllRows()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        var table = CreateTable(sheet, 3);
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            CustomFilters = [new("unknown", "5")]
        });
        XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);
        Assert.Empty(sheet.FilterHiddenRows);
    }

    [Fact]
    public void CustomFilters_RoundTripThroughTablePart()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Amount"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(8));
        var table = CreateTable(sheet, 3);
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            CustomFilters = [new("greaterThan", "5")]
        });
        sheet.StructuredTables.Add(table);
        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).GetSheetAt(0);

        Assert.Single(loaded.StructuredTables[0].FilterColumns[0].CustomFilters);
        Assert.Equal(new uint[] { 2 }, loaded.FilterHiddenRows);
        Assert.Equal(new uint[] { 2 }, loaded.ColumnFilterOwnedRows[1]);
    }

    private static StructuredTableModel CreateTable(Sheet sheet, uint lastRow, bool totals = false)
    {
        var table = new StructuredTableModel
        {
            Id = 1, Name = "T", DisplayName = "T", HasAutoFilter = true, TotalsRowShown = totals,
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, lastRow, 1))
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Amount"));
        return table;
    }
}
