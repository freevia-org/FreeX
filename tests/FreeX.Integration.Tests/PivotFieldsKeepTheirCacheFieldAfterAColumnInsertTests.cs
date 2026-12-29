using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.Integration.Tests;

/// <summary>
/// Checked in Excel: a pivot on Region, Product and Sales (A1:C5) with Region in rows, Product in
/// columns and Sum of Sales as data. Inserting a column at B, without refreshing, leaves the cache's
/// fields as they were and widens its source to A1:D5, so the saved pivot still has colFields x=1
/// (Product). FreeX wrote x=2, which in the file's cache is Sales.
/// </summary>
public sealed class PivotFieldsKeepTheirCacheFieldAfterAColumnInsertTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static MemoryStream CreateSavedPivotWorkbook()
    {
        var workbook = new Workbook("pivot");
        var sheet = workbook.AddSheet("Src");
        string[][] rows =
        [
            ["Region", "Product", "Sales"],
            ["East", "Widget", "10"],
            ["East", "Gadget", "15"],
            ["West", "Widget", "20"],
            ["West", "Gadget", "5"],
        ];
        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                ScalarValue value = r > 0 && c == 2 ? new NumberValue(double.Parse(rows[r][c], System.Globalization.CultureInfo.InvariantCulture)) : new TextValue(rows[r][c]);
                sheet.SetCell(new CellAddress(sheet.Id, (uint)r + 1, (uint)c + 1), value);
            }
        }

        var ctx = new TestCommandContext(workbook);
        new AddPivotTableCommand(
            sheet.Id,
            new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 5, 3)),
            new GridRange(new CellAddress(sheet.Id, 2, 6), new CellAddress(sheet.Id, 8, 9)),
            "PT1",
            rowFieldIndexes: [0],
            dataFieldIndexes: [2]).Apply(ctx).Success.Should().BeTrue();
        var pivot = sheet.PivotTables.Single();
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        new RefreshPivotTableCommand(sheet.Id, pivot.Name).Apply(ctx).Success.Should().BeTrue();

        var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        return saved;
    }

    private static XElement Part(MemoryStream package, string prefix)
    {
        package.Position = 0;
        using var zip = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        var entry = zip.Entries.Single(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal) && !e.FullName.Contains("_rels", StringComparison.Ordinal));
        using var stream = entry.Open();
        return XDocument.Load(stream).Root!;
    }

    [Fact]
    public void ColumnInsertedInsideTheSource_KeepsEachFieldOnItsCacheField_AndWidensTheSource()
    {
        using var original = CreateSavedPivotWorkbook();
        var adapter = new XlsxFileAdapter();
        var workbook = adapter.Load(original);
        var sheet = workbook.Sheets.Single();

        new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);

        var cache = Part(saved, "xl/pivotCache/pivotCacheDefinition");
        cache.Descendants(Main + "cacheField").Select(f => (string)f.Attribute("name")!).Should().Equal("Region", "Product", "Sales");
        cache.Descendants(Main + "worksheetSource").Single().Attribute("ref")!.Value.Should().Be("A1:D5");

        var definition = Part(saved, "xl/pivotTables/pivotTable");
        definition.Element(Main + "rowFields")!.Elements(Main + "field").Select(f => (int)f.Attribute("x")!).Should().Equal(0);
        definition.Element(Main + "colFields")!.Elements(Main + "field").Select(f => (int)f.Attribute("x")!).Should().Equal(1);
        definition.Element(Main + "dataFields")!.Elements(Main + "dataField").Select(f => (int)f.Attribute("fld")!).Should().Equal(2);
        definition.Element(Main + "pivotFields")!.Elements(Main + "pivotField").Select(f => (string?)f.Attribute("axis"))
            .Should().Equal("axisRow", "axisCol", null);

        // As in Excel, the pivot table keeps the cache's fields until a refresh; the cache notes where
        // each field's column went (Product is now the source's third column).
        sheet.PivotTables.Single().ColumnFields.Single().SourceFieldIndex.Should().Be(1);
        workbook.PivotCaches.Single().PendingSourceFieldRemap.Should().Equal(0, 2, 3);
    }

    [Fact]
    public void ColumnInsertedInsideTheSource_ReloadsWithTheSameFields()
    {
        using var original = CreateSavedPivotWorkbook();
        var adapter = new XlsxFileAdapter();
        var workbook = adapter.Load(original);
        var sheet = workbook.Sheets.Single();
        new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);
        saved.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(saved);
        var pivot = reloaded.Sheets.Single().PivotTables.Single();
        var cache = reloaded.PivotCaches.Single();

        cache.Fields[pivot.ColumnFields.Single().SourceFieldIndex].Name.Should().Be("Product");
        cache.Fields[pivot.DataFields.Single().SourceFieldIndex].Name.Should().Be("Sales");
    }

    // After a refresh the cache lists the fields in column order with the new column added, and the
    // save writes that cache, with the pivot table's fields pointing into it.
    [Fact]
    public void ColumnInsertedAndPivotRefreshed_SavesTheRefreshedFields()
    {
        using var original = CreateSavedPivotWorkbook();
        var adapter = new XlsxFileAdapter();
        var workbook = adapter.Load(original);
        var sheet = workbook.Sheets.Single();
        var ctx = new TestCommandContext(workbook);
        new InsertColumnsCommand(sheet.Id, beforeCol: 2, count: 1).Apply(ctx).Success.Should().BeTrue();
        new RefreshPivotTableCommand(sheet.Id, "PT1").Apply(ctx).Success.Should().BeTrue();
        var fieldsBeforeSave = workbook.PivotCaches.Single().Fields.Select(field => field.Name).ToList();

        using var saved = new MemoryStream();
        adapter.Save(workbook, saved);

        var cache = Part(saved, "xl/pivotCache/pivotCacheDefinition");
        cache.Descendants(Main + "cacheField").Select(f => (string)f.Attribute("name")!).Should().Equal(fieldsBeforeSave);
        fieldsBeforeSave.Should().HaveCount(4).And.ContainInOrder("Region", "Product", "Sales");
        cache.Descendants(Main + "worksheetSource").Single().Attribute("ref")!.Value.Should().Be("A1:D5");
        var definition = Part(saved, "xl/pivotTables/pivotTable");
        definition.Element(Main + "pivotFields")!.Elements(Main + "pivotField").Should().HaveCount(4);
        definition.Element(Main + "colFields")!.Elements(Main + "field").Select(f => (int)f.Attribute("x")!).Should().Equal(2);
        definition.Element(Main + "dataFields")!.Elements(Main + "dataField").Select(f => (int)f.Attribute("fld")!).Should().Equal(3);
        workbook.PivotCaches.Single().Fields.Select(field => field.Name).Should().Equal(fieldsBeforeSave, "a save leaves the model as it was");
    }
}
