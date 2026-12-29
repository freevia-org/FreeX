using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel keeps a pivot table as it was when a column of its source is deleted: the cache keeps every
/// field and its records, only its source range shrinks. The next refresh drops the deleted field from
/// every pivot table on the cache. FreeX remapped the pivot tables at once, saved a column field that
/// pointed nowhere, and the save then emptied the pivot table. A refresh after the delete, or of a file
/// Excel saved in that state, also saved an empty pivot table whose cache named Sales "Product".
/// </summary>
public sealed class PivotSourceColumnDeleteRefreshTests
{
    private static readonly XNamespace WorkbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void DeletingASourceColumn_KeepsBothPivotTablesAsTheyWere_UntilARefresh()
    {
        var workbook = ReopenTwoPivotsOnOneCache(out var source);
        var ctx = new TestCommandContext(workbook);

        new DeleteColumnsCommand(source.Id, 2, 1).Apply(ctx).Success.Should().BeTrue();

        foreach (var pivot in source.PivotTables)
        {
            pivot.ColumnFields.Single().SourceFieldIndex.Should().Be(1, "the pivot table keeps Product until a refresh");
            pivot.DataFields.Single().SourceFieldIndex.Should().Be(2);
        }

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);
        AssertSavedBeforeRefresh(saved, "A1:B5");
    }

    [Fact]
    public void RefreshAfterTheDelete_DropsTheDeletedFieldFromEveryPivotTableOnTheCache_AndSavesThem()
    {
        var workbook = ReopenTwoPivotsOnOneCache(out var source);
        var ctx = new TestCommandContext(workbook);
        new DeleteColumnsCommand(source.Id, 2, 1).Apply(ctx).Success.Should().BeTrue();

        new RefreshPivotTableCommand(source.Id, "PT1").Apply(ctx).Success.Should().BeTrue();

        workbook.PivotCaches.Single().Fields.Select(field => field.Name).Should().Equal("Region", "Sales");
        foreach (var pivot in source.PivotTables)
        {
            pivot.ColumnFields.Should().BeEmpty();
            pivot.RowFields.Single().SourceFieldIndex.Should().Be(0);
            pivot.DataFields.Single().SourceFieldIndex.Should().Be(1);
        }

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);
        AssertSavedAfterRefresh(saved);

        saved.Position = 0;
        var reopened = new XlsxFileAdapter().Load(saved);
        reopened.PivotCaches.Single().Fields.Select(field => field.Name).Should().Equal("Region", "Sales");
        reopened.GetSheet("Src")!.PivotTables.Should().AllSatisfy(pivot =>
            pivot.DataFields.Single().SourceFieldIndex.Should().Be(1));
    }

    [Fact]
    public void UndoingTheRefreshAndTheDelete_SavesThePivotTablesAsBefore_WithSavesInBetween()
    {
        var workbook = ReopenTwoPivotsOnOneCache(out var source);
        var ctx = new TestCommandContext(workbook);
        var delete = new DeleteColumnsCommand(source.Id, 2, 1);
        delete.Apply(ctx).Success.Should().BeTrue();
        using (var beforeRefresh = XlsxPackageTestHelper.SaveWorkbook(workbook))
            AssertSavedBeforeRefresh(beforeRefresh, "A1:B5");

        var refresh = new RefreshPivotTableCommand(source.Id, "PT1");
        refresh.Apply(ctx).Success.Should().BeTrue();
        using (var afterRefresh = XlsxPackageTestHelper.SaveWorkbook(workbook))
            AssertSavedAfterRefresh(afterRefresh);

        refresh.Revert(ctx);
        foreach (var pivot in source.PivotTables)
        {
            pivot.ColumnFields.Single().SourceFieldIndex.Should().Be(1);
            pivot.DataFields.Single().SourceFieldIndex.Should().Be(2);
        }

        using (var refreshUndone = XlsxPackageTestHelper.SaveWorkbook(workbook))
            AssertSavedBeforeRefresh(refreshUndone, "A1:B5");

        delete.Revert(ctx);
        using var deleteUndone = XlsxPackageTestHelper.SaveWorkbook(workbook);
        AssertSavedBeforeRefresh(deleteUndone, "A1:C5");
        var records = XlsxPackageTestHelper.ReadPackageXml(deleteUndone, "xl/pivotCache/pivotCacheRecords1.xml").Root!;
        ProductValues(deleteUndone, records).Should().Equal("Pen", "Ink", "Pen", "Ink");
    }

    [Fact]
    public void RefreshingAFileSavedAfterTheDelete_KeepsThePivotTable_AndNamesSalesSales()
    {
        // Saved after the delete and opened again, the file is as Excel saves it: a cache with Region,
        // Product and Sales over a source of two columns, and nothing to say which column went.
        var first = ReopenTwoPivotsOnOneCache(out var source);
        new DeleteColumnsCommand(source.Id, 2, 1).Apply(new TestCommandContext(first)).Success.Should().BeTrue();
        using var deleted = XlsxPackageTestHelper.SaveWorkbook(first);
        deleted.Position = 0;
        var workbook = new XlsxFileAdapter().Load(deleted);
        var reopenedSource = workbook.GetSheet("Src")!;
        workbook.PivotCaches.Single().Fields.Select(field => field.Name).Should().Equal("Region", "Product", "Sales");
        var ctx = new TestCommandContext(workbook);

        var refresh = new RefreshPivotTableCommand(reopenedSource.Id, "PT1");
        refresh.Apply(ctx).Success.Should().BeTrue();

        using (var saved = XlsxPackageTestHelper.SaveWorkbook(workbook))
            AssertSavedAfterRefresh(saved);

        refresh.Revert(ctx);
        using var undone = XlsxPackageTestHelper.SaveWorkbook(workbook);
        AssertSavedBeforeRefresh(undone, "A1:B5");
    }

    private static void AssertSavedBeforeRefresh(MemoryStream saved, string sourceReference)
    {
        var cache = XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotCache/pivotCacheDefinition1.xml").Root!;
        cache.Descendants(WorkbookNs + "worksheetSource").Single().Attribute("ref")!.Value.Should().Be(sourceReference);
        CacheFieldNames(cache).Should().Equal("Region", "Product", "Sales");
        var records = XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotCache/pivotCacheRecords1.xml").Root!;
        records.Elements(WorkbookNs + "r").Should().HaveCount(4).And.AllSatisfy(record => record.Elements().Should().HaveCount(3));
        AssertRecordsPointIntoTheirLists(cache, records);

        foreach (var pivot in PivotTableParts(saved))
        {
            pivot.Element(WorkbookNs + "pivotFields")!.Elements(WorkbookNs + "pivotField").Should().HaveCount(3);
            pivot.Element(WorkbookNs + "rowFields")!.Elements(WorkbookNs + "field").Select(field => field.Attribute("x")!.Value).Should().Equal("0");
            pivot.Element(WorkbookNs + "colFields")!.Elements(WorkbookNs + "field").Select(field => field.Attribute("x")!.Value).Should().Equal("1");
            pivot.Element(WorkbookNs + "dataFields")!.Elements(WorkbookNs + "dataField").Single().Attribute("fld")!.Value.Should().Be("2");
        }
    }

    private static void AssertSavedAfterRefresh(MemoryStream saved)
    {
        var cache = XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotCache/pivotCacheDefinition1.xml").Root!;
        cache.Descendants(WorkbookNs + "worksheetSource").Single().Attribute("ref")!.Value.Should().Be("A1:B5");
        CacheFieldNames(cache).Should().Equal("Region", "Sales");
        cache.Attribute("recordCount")!.Value.Should().Be("4");
        var records = XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotCache/pivotCacheRecords1.xml").Root!;
        records.Elements(WorkbookNs + "r").Should().HaveCount(4).And.AllSatisfy(record => record.Elements().Should().HaveCount(2));
        AssertRecordsPointIntoTheirLists(cache, records);
        SalesValues(cache, records).Should().Equal(100, 117, 134, 151);

        foreach (var pivot in PivotTableParts(saved))
        {
            pivot.Element(WorkbookNs + "pivotFields")!.Elements(WorkbookNs + "pivotField").Should().HaveCount(2);
            pivot.Element(WorkbookNs + "rowFields")!.Elements(WorkbookNs + "field").Select(field => field.Attribute("x")!.Value).Should().Equal("0");
            pivot.Element(WorkbookNs + "colFields").Should().BeNull();
            pivot.Element(WorkbookNs + "dataFields")!.Elements(WorkbookNs + "dataField").Single().Attribute("fld")!.Value.Should().Be("1");
            pivot.Attribute("cacheId")!.Value.Should().Be(
                XlsxPackageTestHelper.ReadPackageXml(saved, "xl/workbook.xml").Root!
                    .Descendants(WorkbookNs + "pivotCache").Single().Attribute("cacheId")!.Value);
        }
    }

    // Excel refuses a record or pivot item that points past its field's list of values.
    private static void AssertRecordsPointIntoTheirLists(XElement cache, XElement records)
    {
        var counts = cache.Descendants(WorkbookNs + "cacheField")
            .Select(field => field.Element(WorkbookNs + "sharedItems")?.Elements().Count() ?? 0)
            .ToList();
        foreach (var record in records.Elements(WorkbookNs + "r"))
        {
            foreach (var (value, index) in record.Elements().Select((value, index) => (value, index)))
            {
                if (value.Name.LocalName == "x")
                    int.Parse(value.Attribute("v")!.Value).Should().BeLessThan(counts[index]);
            }
        }
    }

    private static IEnumerable<string> CacheFieldNames(XElement cache) =>
        cache.Descendants(WorkbookNs + "cacheField").Select(field => field.Attribute("name")!.Value);

    private static List<double> SalesValues(XElement cache, XElement records)
    {
        var items = cache.Descendants(WorkbookNs + "cacheField").ElementAt(1).Element(WorkbookNs + "sharedItems")!.Elements().ToList();
        return records.Elements(WorkbookNs + "r")
            .Select(record => record.Elements().ElementAt(1))
            .Select(value => value.Name.LocalName == "x" ? items[int.Parse(value.Attribute("v")!.Value)] : value)
            .Select(value => double.Parse(value.Attribute("v")!.Value, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
    }

    private static List<string> ProductValues(MemoryStream saved, XElement records)
    {
        var cache = XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotCache/pivotCacheDefinition1.xml").Root!;
        var items = cache.Descendants(WorkbookNs + "cacheField").ElementAt(1).Element(WorkbookNs + "sharedItems")!.Elements().ToList();
        return records.Elements(WorkbookNs + "r")
            .Select(record => record.Elements().ElementAt(1))
            .Select(value => value.Name.LocalName == "x" ? items[int.Parse(value.Attribute("v")!.Value)] : value)
            .Select(value => value.Attribute("v")!.Value)
            .ToList();
    }

    private static IEnumerable<XElement> PivotTableParts(MemoryStream saved) =>
        new[] { "xl/pivotTables/pivotTable1.xml", "xl/pivotTables/pivotTable2.xml" }
            .Select(path => XlsxPackageTestHelper.ReadPackageXml(saved, path).Root!);

    // Region, Product and Sales in A1:C5 of Src, and two pivot tables on one cache: Region down,
    // Product across, Sales summed. Saved and opened again, so the file keeps its own pivot parts.
    private static Workbook ReopenTwoPivotsOnOneCache(out Sheet source)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Src");
        CellAddress At(string a1) => CellAddress.Parse(a1, sheet.Id);
        string[] regions = ["East", "West", "East", "West"];
        string[] products = ["Pen", "Ink", "Pen", "Ink"];
        sheet.SetCell(At("A1"), new TextValue("Region"));
        sheet.SetCell(At("B1"), new TextValue("Product"));
        sheet.SetCell(At("C1"), new TextValue("Sales"));
        for (var row = 0; row < 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)row + 2, 1), new TextValue(regions[row]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)row + 2, 2), new TextValue(products[row]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)row + 2, 3), new NumberValue(100 + 17 * row));
        }

        var cache = new PivotCacheModel
        {
            CacheId = 1,
            SourceType = PivotCacheSourceType.WorksheetRange,
            SourceSheetName = "Src",
            SourceReference = "A1:C5",
            PackagePart = "xl/pivotCache/pivotCacheDefinition1.xml",
            RecordCount = 4,
        };
        cache.Fields.Add(new PivotCacheFieldModel("Region", ContainsString: true, SharedItems: ["East", "West"], SharedItemKinds: ['s', 's'], SharedItemCount: 2));
        cache.Fields.Add(new PivotCacheFieldModel("Product", ContainsString: true, SharedItems: ["Pen", "Ink"], SharedItemKinds: ['s', 's'], SharedItemCount: 2));
        cache.Fields.Add(new PivotCacheFieldModel("Sales", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);
        foreach (var (name, top) in new[] { ("PT1", 2u), ("PT2", 12u) })
        {
            var pivot = new PivotTableModel
            {
                Name = name,
                CacheId = 1,
                SourceRange = new GridRange(At("A1"), At("C5")),
                TargetRange = new GridRange(new CellAddress(sheet.Id, top, 6), new CellAddress(sheet.Id, top + 4, 9)),
                PackagePart = $"xl/pivotTables/pivotTable{(top == 2 ? 1 : 2)}.xml",
            };
            pivot.RowFields.Add(new PivotFieldModel(0));
            pivot.ColumnFields.Add(new PivotFieldModel(1));
            pivot.DataFields.Add(new PivotDataFieldModel(2, "Total Sales", "sum"));
            sheet.PivotTables.Add(pivot);
            new RefreshPivotTableCommand(sheet.Id, name).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        }

        using var first = XlsxPackageTestHelper.SaveWorkbook(workbook);
        first.Position = 0;
        var reopened = new XlsxFileAdapter().Load(first);
        source = reopened.GetSheet("Src")!;
        source.PivotTables.Should().HaveCount(2);
        return reopened;
    }
}
