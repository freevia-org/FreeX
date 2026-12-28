using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// An Excel-authored pivot whose cache names its source table (worksheetSource name="Sales") is
/// loaded with no source range. Refreshing it must resolve the table, as Excel's Refresh does, rather
/// than give up because the empty range has no sheet: before this, editing the table and choosing
/// Refresh (or Refresh All) left the report showing the old totals.
/// </summary>
public sealed class TableNamedPivotSourceRefreshTests
{
    [Fact]
    public void Refresh_ResolvesTheNamedTable_WhenTheLoadedPivotHasNoSourceRange()
    {
        var workbook = new Workbook("Book");
        var data = workbook.AddSheet("Data");
        var report = workbook.AddSheet("Pivot");
        CellAddress At(uint row, uint col) => new(data.Id, row, col);
        data.SetCell(At(1, 1), new TextValue("Region"));
        data.SetCell(At(1, 2), new TextValue("Units"));
        data.SetCell(At(2, 1), new TextValue("East"));
        data.SetCell(At(2, 2), new NumberValue(10));
        data.SetCell(At(3, 1), new TextValue("East"));
        data.SetCell(At(3, 2), new NumberValue(17));
        data.StructuredTables.Add(new StructuredTableModel
        {
            Id = 1,
            Name = "Sales",
            DisplayName = "Sales",
            Range = new GridRange(At(1, 1), At(3, 2)),
            HasAutoFilter = true,
            HeaderRowCount = 1,
        });

        var cache = new PivotCacheModel
        {
            CacheId = 1,
            SourceType = PivotCacheSourceType.Table,
            SourceTableName = "Sales",
            PackagePart = "xl/pivotCache/pivotCacheDefinition1.xml",
            RecordCount = 2,
        };
        cache.Fields.Add(new PivotCacheFieldModel("Region", ContainsString: true, SharedItems: ["East"], SharedItemKinds: ['s']));
        cache.Fields.Add(new PivotCacheFieldModel("Units", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);

        var pivot = new PivotTableModel
        {
            Name = "SalesPivot",
            CacheId = 1,
            TargetRange = new GridRange(new CellAddress(report.Id, 3, 1), new CellAddress(report.Id, 6, 2)),
            ReportLayout = PivotReportLayout.Tabular,
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Units", "sum"));
        report.PivotTables.Add(pivot);

        data.SetCell(At(3, 2), new NumberValue(999));
        new RefreshPivotTableCommand(report.Id, pivot.Name).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        pivot.SourceRange.Should().Be(new GridRange(At(1, 1), At(3, 2)));
        report.EnumerateCells()
            .Select(entry => entry.Cell.Value)
            .OfType<NumberValue>()
            .Select(number => number.Value)
            .Should().Contain(1009);
    }
}
