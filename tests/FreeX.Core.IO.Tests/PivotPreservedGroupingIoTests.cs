using System.IO.Compression;
using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Grouping changed in FreeX on a pivot loaded from xlsx is written back into the preserved cache and pivot
/// table parts (which are otherwise kept verbatim), in Excel's shape, and an untouched grouping is kept byte
/// for byte.
/// </summary>
public sealed class PivotPreservedGroupingIoTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string CachePart = PivotMultiLevelGroupingIoTests.CachePart;
    private const string TablePart = PivotMultiLevelGroupingIoTests.TablePart;

    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }

    [Fact]
    public void ExcelGroupedFile_ResavedWithoutChanges_KeepsTheCachePartUnchanged()
    {
        using var package = PivotMultiLevelGroupingIoTests.CreateExcelShapedPackage();
        var original = ReadEntry(package, CachePart);
        package.Position = 0;
        var workbook = new XlsxFileAdapter().Load(package);

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        ReadEntry(saved, CachePart).Should().Be(original);
    }

    [Fact]
    public void LoadedPivot_GroupedByYearsQuartersMonths_WritesLevelFieldsIntoThePreservedParts()
    {
        using var package = XlsxPackageTestHelper.SaveWorkbook(PivotMultiLevelGroupingIoTests.CreateWorkbook(withGrouping: false));
        package.Position = 0;
        var workbook = new XlsxFileAdapter().Load(package);
        var sheet = workbook.GetSheetAt(0);
        var pivot = sheet.PivotTables.Single();
        new GroupPivotFieldCommand(sheet.Id, pivot.Name, 0, [PivotFieldGrouping.Year, PivotFieldGrouping.Quarter, PivotFieldGrouping.Month])
            .Apply(new Context(workbook)).Success.Should().BeTrue();

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        var cacheRoot = XlsxPackageTestHelper.ReadPackageXml(saved, CachePart).Root!;
        cacheRoot.Attribute("refreshOnLoad")!.Value.Should().Be("1");
        var fields = cacheRoot.Element(Ns + "cacheFields")!.Elements(Ns + "cacheField").ToList();
        fields.Select(field => field.Attribute("name")!.Value).Should().Equal("Order Date", "Amount", "Years", "Quarters");
        cacheRoot.Element(Ns + "cacheFields")!.Attribute("count")!.Value.Should().Be("4");
        var dateGroup = fields[0].Element(Ns + "fieldGroup")!;
        dateGroup.Attribute("par")!.Value.Should().Be("3");
        dateGroup.Element(Ns + "rangePr")!.Attribute("groupBy")!.Value.Should().Be("months");
        GroupLabels(dateGroup).Should().HaveCount(14).And.Contain(["Jan", "Dec"]);
        fields[3].Attribute("databaseField")!.Value.Should().Be("0");
        fields[3].Element(Ns + "fieldGroup")!.Attribute("par")!.Value.Should().Be("2");
        GroupLabels(fields[3].Element(Ns + "fieldGroup")!).Should().Equal("<11/10/2025", "Qtr1", "Qtr2", "Qtr3", "Qtr4", ">4/29/2026");

        var tableRoot = XlsxPackageTestHelper.ReadPackageXml(saved, TablePart).Root!;
        var pivotFields = tableRoot.Element(Ns + "pivotFields")!.Elements(Ns + "pivotField").ToList();
        pivotFields.Should().HaveCount(4);
        tableRoot.Element(Ns + "pivotFields")!.Attribute("count")!.Value.Should().Be("4");
        ItemCount(pivotFields[0]).Should().Be(15, "14 month labels plus the subtotal item");
        pivotFields[2].Attribute("axis")!.Value.Should().Be("axisRow");
        ItemCount(pivotFields[2]).Should().Be(5, "<start, 2025, 2026, >end, subtotal");
        ItemCount(pivotFields[3]).Should().Be(7);
        tableRoot.Element(Ns + "rowFields")!.Elements(Ns + "field").Select(field => field.Attribute("x")!.Value)
            .Should().Equal("2", "3", "0");

        saved.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(saved);
        var reloadedPivot = reloaded.GetSheetAt(0).PivotTables.Single();
        reloadedPivot.RowFields.Select(field => (field.SourceFieldIndex, field.Grouping)).Should().Equal(
            (2, PivotFieldGrouping.Year), (3, PivotFieldGrouping.Quarter), (0, PivotFieldGrouping.Month));
        reloadedPivot.CalculatedFields.Should().BeEmpty();
    }

    [Fact]
    public void ExcelGroupedFile_Ungrouped_RemovesTheYearsFieldFromThePreservedParts()
    {
        using var package = PivotMultiLevelGroupingIoTests.CreateExcelShapedPackage();
        var workbook = new XlsxFileAdapter().Load(package);
        var sheet = workbook.GetSheetAt(0);
        var pivot = sheet.PivotTables.Single();
        new GroupPivotFieldCommand(sheet.Id, pivot.Name, 0, []).Apply(new Context(workbook)).Success.Should().BeTrue();

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        var fields = XlsxPackageTestHelper.ReadPackageXml(saved, CachePart).Root!
            .Element(Ns + "cacheFields")!.Elements(Ns + "cacheField").ToList();
        fields.Select(field => field.Attribute("name")!.Value).Should().Equal("Order Date", "Amount");
        fields[0].Element(Ns + "fieldGroup").Should().BeNull();
        var tableRoot = XlsxPackageTestHelper.ReadPackageXml(saved, TablePart).Root!;
        tableRoot.Element(Ns + "pivotFields")!.Elements(Ns + "pivotField").Should().HaveCount(2);
        tableRoot.Element(Ns + "rowFields")!.Elements(Ns + "field").Select(field => field.Attribute("x")!.Value)
            .Should().Equal("0");

        saved.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(saved);
        reloaded.PivotCaches.Single().Fields.Should().HaveCount(2);
        reloaded.PivotCaches.Single().Fields[0].Grouping.Should().Be(PivotFieldGrouping.None);
    }

    [Fact]
    public void LoadedPivot_GroupSelection_WritesTheManualGroupField()
    {
        var source = PivotMultiLevelGroupingIoTests.CreateRegionWorkbook();
        var sourceCache = source.PivotCaches.Single();
        // Start from a plain Region pivot.
        sourceCache.Fields.RemoveAt(2);
        sourceCache.Fields[0] = sourceCache.Fields[0] with { GroupParentFieldIndex = null };
        var sourcePivot = source.GetSheetAt(0).PivotTables.Single();
        sourcePivot.RowFields.RemoveAll(field => field.SourceFieldIndex == 2);
        using var package = XlsxPackageTestHelper.SaveWorkbook(source);
        package.Position = 0;
        var workbook = new XlsxFileAdapter().Load(package);
        var sheet = workbook.GetSheetAt(0);
        var pivot = sheet.PivotTables.Single();

        new GroupPivotItemsCommand(sheet.Id, pivot.Name, 0, ["East", "West"]).Apply(new Context(workbook)).Success.Should().BeTrue();
        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        var fields = XlsxPackageTestHelper.ReadPackageXml(saved, CachePart).Root!
            .Element(Ns + "cacheFields")!.Elements(Ns + "cacheField").ToList();
        fields.Select(field => field.Attribute("name")!.Value).Should().Equal("Region", "Amount", "Region2");
        fields[2].Attribute("databaseField")!.Value.Should().Be("0");
        var group = fields[2].Element(Ns + "fieldGroup")!;
        group.Attribute("base")!.Value.Should().Be("0");
        var labels = GroupLabels(group).ToList();
        var mapped = group.Element(Ns + "discretePr")!.Elements(Ns + "x")
            .Select(x => labels[int.Parse(x.Attribute("v")!.Value)]).ToList();
        mapped.Should().Equal(["Group1", "Group1", "North"], "East and West (shared items 0, 1) go to Group1");
        fields[0].Element(Ns + "fieldGroup")!.Attribute("par")!.Value.Should().Be("2");
        var tableRoot = XlsxPackageTestHelper.ReadPackageXml(saved, TablePart).Root!;
        tableRoot.Element(Ns + "pivotFields")!.Elements(Ns + "pivotField").Should().HaveCount(3);

        saved.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(saved);
        var reloadedField = reloaded.PivotCaches.Single().Fields[2];
        reloadedField.Grouping.Should().Be(PivotFieldGrouping.Discrete);
        reloadedField.GroupItems.Should().BeEquivalentTo("Group1", "North");
        reloaded.GetSheetAt(0).PivotTables.Single().RowFields.Select(field => field.SourceFieldIndex).Should().Equal(2, 0);
    }

    private static IEnumerable<string> GroupLabels(XElement fieldGroup) =>
        fieldGroup.Element(Ns + "groupItems")!.Elements().Select(item => item.Attribute("v")!.Value);

    private static int ItemCount(XElement pivotField) =>
        pivotField.Element(Ns + "items")!.Elements(Ns + "item").Count();

    private static string ReadEntry(MemoryStream package, string path)
    {
        package.Position = 0;
        using var archive = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        using var reader = new StreamReader(archive.GetEntry(path)!.Open());
        return reader.ReadToEnd();
    }
}
