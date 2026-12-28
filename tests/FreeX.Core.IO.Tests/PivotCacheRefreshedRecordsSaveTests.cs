using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// A file reopened from disk keeps its own pivotCacheDefinition and pivotCacheRecords parts. Before this,
/// typing a new row into the source table and refreshing saved the records as they were when the file
/// was opened (no new row), and appended the new item to sharedItems without updating its count, so
/// the cache said count="2" over three items. Excel saves the refreshed records and matching counts.
/// </summary>
public sealed class PivotCacheRefreshedRecordsSaveTests
{
    private static readonly XNamespace WorkbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void RefreshAfterAddingATableRow_SavesTheNewRecordAndMatchingCounts()
    {
        var reopened = ReopenTableSourcedPivotWorkbook(out var data, out var pivotSheet);
        var ctx = new TestCommandContext(reopened);
        CellAddress At(string a1) => CellAddress.Parse(a1, data.Id);
        new EditCellsCommand(data.Id, [(At("A4"), Cell.FromValue(new TextValue("South")))]).Apply(ctx).Success.Should().BeTrue();
        new EditCellsCommand(data.Id, [(At("B4"), Cell.FromValue(new NumberValue(30)))]).Apply(ctx).Success.Should().BeTrue();
        data.StructuredTables.Single().Range.ToString().Should().Be("A1:B4", "typing below a table grows it");

        var pivot = pivotSheet.PivotTables.Single();
        new RefreshPivotTableCommand(pivotSheet.Id, pivot.Name).Apply(ctx).Success.Should().BeTrue();

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(reopened, saved);

        var definition = XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotCache/pivotCacheDefinition1.xml").Root!;
        definition.Attribute("recordCount")!.Value.Should().Be("3");
        var regionItems = definition.Descendants(WorkbookNs + "cacheField").First().Element(WorkbookNs + "sharedItems")!;
        regionItems.Elements().Select(e => e.Attribute("v")?.Value).Should().Equal("East", "West", "South");
        (regionItems.Attribute("count")?.Value ?? "3").Should().Be("3");

        var records = XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotCache/pivotCacheRecords1.xml").Root!;
        records.Elements(WorkbookNs + "r").Should().HaveCount(3);
        records.Attribute("count")!.Value.Should().Be("3");

        // The report grew by a row, so the saved location must cover it for Excel to place it.
        var location = XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotTables/pivotTable1.xml").Root!
            .Element(WorkbookNs + "location")!;
        location.Attribute("ref")!.Value.Should().Be("A1:B5");
        location.Attribute("firstDataRow")!.Value.Should().Be("1");
        location.Attribute("firstDataCol")!.Value.Should().Be("1");
    }

    [Fact]
    public void SaveWithoutRefresh_KeepsThePreservedRecords()
    {
        var reopened = ReopenTableSourcedPivotWorkbook(out var data, out _);
        var ctx = new TestCommandContext(reopened);
        new EditCellsCommand(data.Id, [(CellAddress.Parse("A4", data.Id), Cell.FromValue(new TextValue("South")))]).Apply(ctx).Success.Should().BeTrue();

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(reopened, saved);

        var definition = XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotCache/pivotCacheDefinition1.xml").Root!;
        definition.Attribute("recordCount")!.Value.Should().Be("2", "the cache is the data as of the last refresh");
        XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotCache/pivotCacheRecords1.xml").Root!
            .Elements(WorkbookNs + "r").Should().HaveCount(2);
    }

    private static Workbook ReopenTableSourcedPivotWorkbook(out Sheet data, out Sheet pivotSheet)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        var target = workbook.AddSheet("Pivot");
        CellAddress At(string a1) => CellAddress.Parse(a1, sheet.Id);
        sheet.SetCell(At("A1"), new TextValue("Region"));
        sheet.SetCell(At("B1"), new TextValue("Amount"));
        sheet.SetCell(At("A2"), new TextValue("East"));
        sheet.SetCell(At("B2"), new NumberValue(10));
        sheet.SetCell(At("A3"), new TextValue("West"));
        sheet.SetCell(At("B3"), new NumberValue(20));
        sheet.StructuredTables.Add(new StructuredTableModel
        {
            Id = 1,
            Name = "Sales",
            DisplayName = "Sales",
            Range = new GridRange(At("A1"), At("B3")),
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
        cache.Fields.Add(new PivotCacheFieldModel("Region", ContainsString: true, SharedItems: ["East", "West"], SharedItemKinds: ['s', 's'], SharedItemCount: 2));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(At("A1"), At("B3")),
            TargetRange = new GridRange(new CellAddress(target.Id, 1, 1), new CellAddress(target.Id, 4, 2)),
            PackagePart = "xl/pivotTables/pivotTable1.xml",
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
        target.PivotTables.Add(pivot);
        new RefreshPivotTableCommand(target.Id, pivot.Name).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        using var first = XlsxPackageTestHelper.SaveWorkbook(workbook);
        first.Position = 0;
        var reopened = new XlsxFileAdapter().Load(first);
        data = reopened.GetSheet("Data")!;
        pivotSheet = reopened.GetSheet("Pivot")!;
        reopened.PivotCaches.Single().RefreshedSinceLoad.Should().BeFalse();
        return reopened;
    }
}
