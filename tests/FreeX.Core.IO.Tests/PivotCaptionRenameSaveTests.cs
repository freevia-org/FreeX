using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Captions renamed by typing over them are saved where Excel saves them: the value field's
/// dataField name, and the rowHeaderCaption, colHeaderCaption and grandTotalCaption attributes of
/// pivotTableDefinition. A pivot read from a file keeps its part, so the rename has to reach it too.
/// </summary>
public sealed class PivotCaptionRenameSaveTests
{
    private static readonly XNamespace WorkbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void Save_RenamedCaptions_WritesExcelsAttributes_AndReadsThemBack()
    {
        var workbook = CreatePivotWorkbook();
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.RowHeaderCaption = "Regions";
        pivot.ColumnHeaderCaption = "Kinds";
        pivot.GrandTotalCaption = "All";
        pivot.DataFields[0] = pivot.DataFields[0] with { Name = "Total Amount" };

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        var root = ReadPivotXml(saved).Root!;
        root.Attribute("rowHeaderCaption")!.Value.Should().Be("Regions");
        root.Attribute("colHeaderCaption")!.Value.Should().Be("Kinds");
        root.Attribute("grandTotalCaption")!.Value.Should().Be("All");
        DataFieldName(root).Should().Be("Total Amount");

        var loaded = Load(saved);
        loaded.RowHeaderCaption.Should().Be("Regions");
        loaded.ColumnHeaderCaption.Should().Be("Kinds");
        loaded.GrandTotalCaption.Should().Be("All");
        loaded.DataFields.Single().Name.Should().Be("Total Amount");
    }

    [Fact]
    public void Save_DefaultCaptions_WritesNoCaptionAttributes()
    {
        using var saved = XlsxPackageTestHelper.SaveWorkbook(CreatePivotWorkbook());

        var root = ReadPivotXml(saved).Root!;
        root.Attribute("rowHeaderCaption").Should().BeNull();
        root.Attribute("colHeaderCaption").Should().BeNull();
        root.Attribute("grandTotalCaption").Should().BeNull();
    }

    [Fact]
    public void LoadRenameSave_RewritesTheFilesOwnPivotPart()
    {
        using var original = XlsxPackageTestHelper.SaveWorkbook(CreatePivotWorkbook());
        original.Position = 0;
        var workbook = new XlsxFileAdapter().Load(original);
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.PackagePart.Should().NotBeNullOrWhiteSpace();
        pivot.RowHeaderCaption = "Regions";
        pivot.ColumnHeaderCaption = "Kinds";
        pivot.GrandTotalCaption = "All";
        pivot.DataFields[0] = pivot.DataFields[0] with { Name = "Total Amount" };

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        var root = ReadPivotXml(saved).Root!;
        root.Attribute("rowHeaderCaption")!.Value.Should().Be("Regions");
        root.Attribute("colHeaderCaption")!.Value.Should().Be("Kinds");
        root.Attribute("grandTotalCaption")!.Value.Should().Be("All");
        DataFieldName(root).Should().Be("Total Amount");
    }

    [Fact]
    public void LoadRenameBackSave_DropsTheCaptionAttributes()
    {
        var renamed = CreatePivotWorkbook();
        var renamedPivot = renamed.GetSheetAt(0).PivotTables.Single();
        renamedPivot.RowHeaderCaption = "Regions";
        renamedPivot.GrandTotalCaption = "All";
        using var original = XlsxPackageTestHelper.SaveWorkbook(renamed);
        original.Position = 0;
        var workbook = new XlsxFileAdapter().Load(original);
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.RowHeaderCaption = null;
        pivot.GrandTotalCaption = null;

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        var root = ReadPivotXml(saved).Root!;
        root.Attribute("rowHeaderCaption").Should().BeNull();
        root.Attribute("grandTotalCaption").Should().BeNull();
    }

    [Fact]
    public void Save_RenamedItem_WritesItsNameAsN_AndReadsItBack()
    {
        var workbook = CreatePivotWorkbook();
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.RowFields[0] = pivot.RowFields[0] with { ItemStates = [new PivotFieldItemState(1, Caption: "Zed")] };

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        ItemNames(ReadPivotXml(saved).Root!, 0).Should().Equal("x=0", "x=1 n=Zed", "t=default");
        Load(saved).RowFields.Single().ItemStates.Should().ContainSingle()
            .Which.Should().Be(new PivotFieldItemState(1, Caption: "Zed"));
    }

    [Fact]
    public void LoadRenameItemSave_RewritesTheFilesItems_AndRenamingBackDropsN()
    {
        using var original = XlsxPackageTestHelper.SaveWorkbook(CreatePivotWorkbook());
        original.Position = 0;
        var workbook = new XlsxFileAdapter().Load(original);
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.ColumnFields[0] = pivot.ColumnFields[0] with { ItemStates = [new PivotFieldItemState(0, Caption: "Alpha")] };

        using var renamed = XlsxPackageTestHelper.SaveWorkbook(workbook);
        ItemNames(ReadPivotXml(renamed).Root!, 1).Should().Contain("x=0 n=Alpha");

        renamed.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(renamed);
        var reloadedPivot = reloaded.GetSheetAt(0).PivotTables.Single();
        reloadedPivot.ColumnFields.Single().ItemStates.Should().ContainSingle().Which.Caption.Should().Be("Alpha");
        reloadedPivot.ColumnFields[0] = reloadedPivot.ColumnFields[0] with { ItemStates = null };

        using var renamedBack = XlsxPackageTestHelper.SaveWorkbook(reloaded);
        ItemNames(ReadPivotXml(renamedBack).Root!, 1).Should().NotContain(item => item.Contains("n="));
    }

    private static IEnumerable<string> ItemNames(XElement root, int fieldIndex) =>
        root.Element(WorkbookNs + "pivotFields")!.Elements(WorkbookNs + "pivotField").ElementAt(fieldIndex)
            .Element(WorkbookNs + "items")!.Elements(WorkbookNs + "item")
            .Select(item => item.Attribute("x") is { } x
                ? item.Attribute("n") is { } n ? $"x={x.Value} n={n.Value}" : $"x={x.Value}"
                : $"t={item.Attribute("t")?.Value}");

    private static PivotTableModel Load(MemoryStream package)
    {
        package.Position = 0;
        return new XlsxFileAdapter().Load(package).GetSheetAt(0).PivotTables.Single();
    }

    private static XDocument ReadPivotXml(MemoryStream saved)
    {
        saved.Position = 0;
        return XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotTables/pivotTable1.xml");
    }

    private static string? DataFieldName(XElement root) =>
        root.Element(WorkbookNs + "dataFields")!.Element(WorkbookNs + "dataField")!.Attribute("name")?.Value;

    private static Workbook CreatePivotWorkbook()
    {
        var workbook = new Workbook("PivotCaptions");
        var sheet = workbook.AddSheet("PivotData");
        string[] regions = ["East", "West"];
        string[] kinds = ["A", "B"];
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Region"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Kind"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Amount"));
        for (uint row = 0; row < 2; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row + 2, 1), new TextValue(regions[row]));
            sheet.SetCell(new CellAddress(sheet.Id, row + 2, 2), new TextValue(kinds[row]));
            sheet.SetCell(new CellAddress(sheet.Id, row + 2, 3), new NumberValue(10 * (row + 1)));
        }

        var cache = new PivotCacheModel
        {
            CacheId = 1,
            SourceType = PivotCacheSourceType.WorksheetRange,
            SourceSheetName = sheet.Name,
            SourceReference = "A1:C3",
            PackagePart = "xl/pivotCache/pivotCacheDefinition1.xml",
            RecordCount = 2,
        };
        cache.Fields.Add(new PivotCacheFieldModel(
            "Region", SharedItemCount: 2, ContainsString: true, SharedItems: regions, SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel(
            "Kind", SharedItemCount: 2, ContainsString: true, SharedItems: kinds, SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 3)),
            TargetRange = new GridRange(new CellAddress(sheet.Id, 5, 1), new CellAddress(sheet.Id, 9, 4)),
            PackagePart = "xl/pivotTables/pivotTable1.xml",
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);

        return workbook;
    }
}
