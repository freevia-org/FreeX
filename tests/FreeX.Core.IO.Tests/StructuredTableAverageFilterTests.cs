using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class StructuredTableAverageFilterTests
{
    [Theory]
    [InlineData("aboveAverage", 2u)]
    [InlineData("belowAverage", 3u)]
    public void Average_UsesRowsRemainingAfterOtherColumnFilters(string type, uint hiddenByAverage)
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        foreach (var (row, value, category) in new (uint, double, string)[]
        {
            (2, 1, "A"), (3, 5, "A"), (4, 100, "B"), (6, 999, "A")
        })
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(value));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new TextValue(category));
        }
        sheet.SetCell(new CellAddress(sheet.Id, 5, 1), new TextValue("text"));
        sheet.SetCell(new CellAddress(sheet.Id, 5, 2), new TextValue("A"));
        var table = CreateTable(sheet, 6, totals: true);
        // Place the ranked criterion first to verify the other column is applied before averaging.
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            DynamicFilter = new WorksheetAutoFilterDynamicFilterModel(type)
        });
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(1, ["A"]));

        XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);

        Assert.Equal(new[] { hiddenByAverage, 4u, 5u }.Order(), sheet.FilterHiddenRows.Order());
        Assert.Equal(new[] { hiddenByAverage, 5u }.Order(), sheet.ColumnFilterOwnedRows[1].Order());
        Assert.Equal(new uint[] { 4 }, sheet.ValueFilterHiddenRows);
        Assert.DoesNotContain(6u, sheet.FilterHiddenRows);
    }

    [Fact]
    public void Average_RespectsPersistedVisibility()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(5));
        sheet.HiddenRows.Add(3);
        var table = CreateTable(sheet, 3);
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            DynamicFilter = new WorksheetAutoFilterDynamicFilterModel("aboveAverage")
        });

        XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);

        // The saved hidden bits are the filtered state, even when the recalculated average disagrees:
        // row 3 stays hidden, and belongs to the filter as in Excel, where clearing it shows the row.
        Assert.Equal([3u], sheet.FilterHiddenRows);
        Assert.Empty(sheet.HiddenRows);
    }

    [Fact]
    public void Average_RoundTripThroughTablePart()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Amount"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(5));
        var table = CreateTable(sheet, 3);
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            DynamicFilter = new WorksheetAutoFilterDynamicFilterModel("aboveAverage")
        });
        sheet.StructuredTables.Add(table);
        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).GetSheetAt(0);

        Assert.Equal("aboveAverage", loaded.StructuredTables[0].FilterColumns[0].DynamicFilter!.Type);
        Assert.Equal(new uint[] { 2 }, loaded.FilterHiddenRows);
        Assert.Equal(new uint[] { 2 }, loaded.ColumnFilterOwnedRows[1]);
    }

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
