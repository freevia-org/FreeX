using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class StructuredTableDateGroupMaterializationTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void DateGroups_RespectTableBoundsAndRegisterColumnOwnership(bool uses1904, bool headerless)
    {
        var workbook = new Workbook("Test") { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("Data");
        var style = workbook.RegisterStyle(new CellStyle { NumberFormat = "yyyy-mm-dd" });
        var first = headerless ? 2u : 3u;
        double Serial(DateTime date) => uses1904
            ? (date - new DateTime(1904, 1, 1)).TotalDays
            : DateTimeValue.FromDateTime(date).Value;
        foreach (var (row, date) in new (uint, DateTime)[]
        {
            (first, new(2024, 3, 10)), (first + 1, new(2024, 4, 10)), (first + 2, new(2025, 3, 10))
        })
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(Serial(date)));
            sheet.GetCell(row, 2)!.StyleId = style;
        }
        sheet.SetCell(new CellAddress(sheet.Id, first + 3, 2), new TextValue("Total"));
        var table = new StructuredTableModel
        {
            Id = 1, Name = "T", DisplayName = "T", HasAutoFilter = true,
            HeaderRowCount = headerless ? 0 : 1, TotalsRowShown = true,
            Range = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, first + 3, 2))
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Date"));
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            DateGroups = [new(2024, 3, DateTimeGrouping: "month")]
        });

        XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);

        Assert.Equal(new[] { first + 1, first + 2 }, sheet.FilterHiddenRows.Order());
        Assert.Equal(new[] { first + 1, first + 2 }, sheet.ColumnFilterOwnedRows[2].Order());
        Assert.Empty(sheet.ActiveValueFilterColumns);
        Assert.Empty(sheet.ValueFilterHiddenRows);
    }

    [Fact]
    public void DateGroups_RespectSavedVisibilityAndOtherColumn()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), DateTimeValue.FromDateTime(new DateTime(2023, 1, 1)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), DateTimeValue.FromDateTime(new DateTime(2023, 2, 1)));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), DateTimeValue.FromDateTime(new DateTime(2024, 3, 1)));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new TextValue("B"));
        sheet.HiddenRows.Add(2);
        sheet.HiddenRows.Add(4);
        var table = new StructuredTableModel
        {
            Id = 1, Name = "T", DisplayName = "T", HasAutoFilter = true,
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2))
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Date"));
        table.Columns.Add(new StructuredTableColumnModel(2, "Category"));
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            DateGroups = [new(2024, DateTimeGrouping: "year")]
        });
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(1, ["A"]));

        XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);

        Assert.Equal(new uint[] { 2, 4 }, sheet.FilterHiddenRows.Order());
        Assert.Equal(new uint[] { 2 }, sheet.ColumnFilterOwnedRows[1]);
        Assert.Equal(new uint[] { 4 }, sheet.ValueFilterHiddenRows);
        Assert.Empty(sheet.HiddenRows);
    }

    [Fact]
    public void UnsupportedDateGroup_DoesNotRejectEveryRow()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var table = new StructuredTableModel
        {
            Id = 1, Name = "T", DisplayName = "T", HasAutoFilter = true,
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1))
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Date"));
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            DateGroups = [new(2024, DateTimeGrouping: "unknown")]
        });
        XlsxStructuredTableModelMapper.MaterializeFilters(sheet, table, workbook);
        Assert.Empty(sheet.FilterHiddenRows);
    }
    [Fact]
    public void DateGroups_RoundTripThroughTablePartWithoutHiddenRows()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Data");
        var style = workbook.RegisterStyle(new CellStyle { NumberFormat = "yyyy-mm-dd" });
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(DateTimeValue.FromDateTime(new DateTime(2024, 3, 10)).Value));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(DateTimeValue.FromDateTime(new DateTime(2024, 4, 10)).Value));
        sheet.GetCell(2, 1)!.StyleId = style;
        sheet.GetCell(3, 1)!.StyleId = style;
        var table = new StructuredTableModel
        {
            Id = 1, Name = "T", DisplayName = "T", HasAutoFilter = true,
            Range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1))
        };
        table.Columns.Add(new StructuredTableColumnModel(1, "Date"));
        table.FilterColumns.Add(new StructuredTableFilterColumnModel(0, [])
        {
            DateGroups = [new(2024, 3, DateTimeGrouping: "month")]
        });
        sheet.StructuredTables.Add(table);
        var adapter = new XlsxFileAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).GetSheetAt(0);

        Assert.Single(loaded.StructuredTables[0].FilterColumns[0].DateGroups);
        Assert.Equal(new uint[] { 3 }, loaded.FilterHiddenRows);
        Assert.Equal(new uint[] { 3 }, loaded.ColumnFilterOwnedRows[1]);
    }
}
