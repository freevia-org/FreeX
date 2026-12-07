using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// CT_DataField/@baseItem ("Show Values As" base item for Difference From, % Of and % Difference From)
/// is an index into the base field's pivotField/items list, not the item's name (ECMA-376 18.10.1.20).
/// Excel writes "(previous)" as 1048828 and "(next)" as 1048829. FreeX's model keeps the name.
/// </summary>
public sealed class PivotBaseItemIndexTests
{
    private static readonly XNamespace WorkbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace FreeXNs = "urn:freex:pivot:2026";

    [Theory]
    [InlineData(PivotShowValuesAs.PercentOf)]
    [InlineData(PivotShowValuesAs.DifferenceFrom)]
    [InlineData(PivotShowValuesAs.PercentDifferenceFrom)]
    public void Save_BaseItemName_WritesItsIndex_AndReadsTheNameBack(PivotShowValuesAs mode)
    {
        var workbook = CreatePivotWorkbook(mode, "West");

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);
        var pivotXml = ReadPivotXml(saved);

        DataField(pivotXml).Attribute("baseItem")!.Value.Should().Be("1");
        // The base field lists its items so the index has something to point at.
        BaseFieldItems(pivotXml).Should().Equal("x=0", "x=1", "t=default");
        FreeXDataFields(pivotXml).Should().BeEmpty();

        saved.Position = 0;
        LoadDataField(saved).BaseItem.Should().Be("West");
    }

    [Theory]
    [InlineData("(previous)", "1048828")]
    [InlineData("(next)", "1048829")]
    public void Save_PreviousOrNext_WritesExcelsSpecialIndex(string baseItem, string expected)
    {
        var workbook = CreatePivotWorkbook(PivotShowValuesAs.DifferenceFrom, baseItem);

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        DataField(ReadPivotXml(saved)).Attribute("baseItem")!.Value.Should().Be(expected);
        saved.Position = 0;
        LoadDataField(saved).BaseItem.Should().Be(baseItem);
    }

    [Fact]
    public void Save_NameMatchingNoItem_IsNotWrittenAsBaseItem_ButKeptByFreeX()
    {
        var workbook = CreatePivotWorkbook(PivotShowValuesAs.PercentOf, "North");

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);
        var pivotXml = ReadPivotXml(saved);

        DataField(pivotXml).Attribute("baseItem").Should().BeNull("baseItem must be a number");
        FreeXDataFields(pivotXml).Should().ContainSingle()
            .Which.Attribute("baseItem")!.Value.Should().Be("North");
        saved.Position = 0;
        LoadDataField(saved).BaseItem.Should().Be("North");
    }

    [Fact]
    public void Load_ExcelItemsInSortedOrder_ResolvesTheIndexThroughTheItemsList()
    {
        // Excel lists a field's items in display order; item 0 here is cache item 1 ("West").
        using var package = SaveWithExcelItems(baseItem: "0");

        LoadDataField(package).BaseItem.Should().Be("West");
    }

    [Fact]
    public void LoadSave_UnchangedBaseItem_KeepsTheFilesIndex()
    {
        using var package = SaveWithExcelItems(baseItem: "0");
        var workbook = new XlsxFileAdapter().Load(package);

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        DataField(ReadPivotXml(saved)).Attribute("baseItem")!.Value.Should().Be("0");
    }

    [Fact]
    public void LoadEditSave_ChangedBaseItem_WritesThePositionInTheFilesItemsList()
    {
        using var package = SaveWithExcelItems(baseItem: "0");
        var workbook = new XlsxFileAdapter().Load(package);
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.DataFields[0] = pivot.DataFields[0] with { BaseItem = "East" };

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        // "East" is cache item 0, listed second in the file's items.
        DataField(ReadPivotXml(saved)).Attribute("baseItem")!.Value.Should().Be("1");
        saved.Position = 0;
        LoadDataField(saved).BaseItem.Should().Be("East");
    }

    [Fact]
    public void Load_OlderFreeXFileWithNameInBaseItem_StillReadsTheName()
    {
        using var package = XlsxPackageTestHelper.SaveWorkbook(CreatePivotWorkbook(PivotShowValuesAs.PercentOf, "West"));
        XlsxPackageTestHelper.PatchPackageXml(package, "xl/pivotTables/pivotTable1.xml", document =>
            DataField(document).SetAttributeValue("baseItem", "West"));

        LoadDataField(package).BaseItem.Should().Be("West");
    }

    [Fact]
    public void Load_ModeWithoutBaseItem_KeepsExcelsDefaultIndexAsWritten()
    {
        using var package = XlsxPackageTestHelper.SaveWorkbook(CreatePivotWorkbook(PivotShowValuesAs.PercentOfGrandTotal, null));
        XlsxPackageTestHelper.PatchPackageXml(package, "xl/pivotTables/pivotTable1.xml", document =>
        {
            DataField(document).SetAttributeValue("baseField", "0");
            DataField(document).SetAttributeValue("baseItem", "0");
        });

        var workbook = new XlsxFileAdapter().Load(package);
        workbook.GetSheetAt(0).PivotTables.Single().DataFields.Single().BaseItem.Should().Be("0");

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);
        DataField(ReadPivotXml(saved)).Attribute("baseItem")!.Value.Should().Be("0");
    }

    private static MemoryStream SaveWithExcelItems(string baseItem)
    {
        var package = XlsxPackageTestHelper.SaveWorkbook(CreatePivotWorkbook(PivotShowValuesAs.DifferenceFrom, "West"));
        XlsxPackageTestHelper.PatchPackageXml(package, "xl/pivotTables/pivotTable1.xml", document =>
        {
            var items = document.Root!.Element(WorkbookNs + "pivotFields")!.Elements(WorkbookNs + "pivotField").First()
                .Element(WorkbookNs + "items")!;
            items.ReplaceAll(
                new XAttribute("count", "3"),
                new XElement(WorkbookNs + "item", new XAttribute("x", "1")),
                new XElement(WorkbookNs + "item", new XAttribute("x", "0")),
                new XElement(WorkbookNs + "item", new XAttribute("t", "default")));
            DataField(document).SetAttributeValue("baseItem", baseItem);
        });
        package.Position = 0;
        return package;
    }

    private static PivotDataFieldModel LoadDataField(MemoryStream package)
    {
        package.Position = 0;
        return new XlsxFileAdapter().Load(package).GetSheetAt(0).PivotTables.Single().DataFields.Single();
    }

    private static XDocument ReadPivotXml(MemoryStream saved)
    {
        saved.Position = 0;
        return XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotTables/pivotTable1.xml");
    }

    private static XElement DataField(XDocument pivotXml) =>
        pivotXml.Root!.Element(WorkbookNs + "dataFields")!.Element(WorkbookNs + "dataField")!;

    private static IEnumerable<string> BaseFieldItems(XDocument pivotXml) =>
        pivotXml.Root!.Element(WorkbookNs + "pivotFields")!.Elements(WorkbookNs + "pivotField").First()
            .Element(WorkbookNs + "items")!.Elements(WorkbookNs + "item")
            .Select(item => item.Attribute("x") is { } x ? $"x={x.Value}" : $"t={item.Attribute("t")?.Value}");

    private static IEnumerable<XElement> FreeXDataFields(XDocument pivotXml) =>
        pivotXml.Descendants(FreeXNs + "dataField");

    private static Workbook CreatePivotWorkbook(PivotShowValuesAs mode, string? baseItem)
    {
        var workbook = new Workbook("PivotBaseItem");
        var sheet = workbook.AddSheet("PivotData");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Region"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Amount"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("East"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("West"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));

        var cache = new PivotCacheModel
        {
            CacheId = 1,
            SourceType = PivotCacheSourceType.WorksheetRange,
            SourceSheetName = sheet.Name,
            SourceReference = "A1:B3",
            PackagePart = "xl/pivotCache/pivotCacheDefinition1.xml",
            RecordCount = 2,
        };
        cache.Fields.Add(new PivotCacheFieldModel(
            "Region",
            SharedItemCount: 2,
            ContainsString: true,
            SharedItems: ["East", "West"],
            SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
            TargetRange = new GridRange(new CellAddress(sheet.Id, 5, 1), new CellAddress(sheet.Id, 8, 2)),
            PackagePart = "xl/pivotTables/pivotTable1.xml",
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(
            1, "Sum of Amount", "sum", ShowValuesAs: mode, BaseFieldIndex: baseItem is null ? null : 0, BaseItem: baseItem));
        sheet.PivotTables.Add(pivot);

        return workbook;
    }
}
