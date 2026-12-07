using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Report filter (page field) and hidden-item shapes as Excel writes them: CT_Item's hidden flag is
/// <c>h="1"</c>; a single report-filter pick is pageField@item, an index into the pivotField's own items
/// list; "Select Multiple Items" sets multipleItemSelectionAllowed and hides the unchecked items.
/// </summary>
public sealed class PivotReportFilterIoTests
{
    private static readonly XNamespace Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string TablePart = "xl/pivotTables/pivotTable1.xml";

    [Theory]
    [InlineData("h")]
    [InlineData("hidden")] // what FreeX wrote before Dec 2026
    public void Load_HiddenItem_FiltersTheField_WithoutFreeXExtensions(string attributeName)
    {
        using var package = XlsxPackageTestHelper.SaveWorkbook(CreateWorkbook(new PivotFieldModel(0, SelectedItems: ["East", "West"])));
        XlsxPackageTestHelper.PatchPackageXml(package, TablePart, document =>
        {
            foreach (var item in document.Root!.Descendants(Ns + "item").Where(item => item.Attribute("h") is not null).ToList())
            {
                item.Attribute("h")!.Remove();
                item.SetAttributeValue(attributeName, "1");
            }

            StripFreeXExtensions(document);
        });

        package.Position = 0;
        LoadPage(package).SelectedItems.Should().Equal("East", "West");
    }

    private static void StripFreeXExtensions(XDocument document) =>
        document.Root!.Descendants()
            .Where(element => element.Name.LocalName == "ext" &&
                element.Descendants().Any(child => child.Name.NamespaceName.Contains("freex", StringComparison.OrdinalIgnoreCase)))
            .ToList()
            .ForEach(element => element.Remove());

    [Fact]
    public void Save_SinglePick_ListsEveryItem_AndPointsPageFieldItemAtIt()
    {
        using var saved = XlsxPackageTestHelper.SaveWorkbook(CreateWorkbook(new PivotFieldModel(0, SelectedItem: "West", SelectedItems: ["West"])));

        var root = XlsxPackageTestHelper.ReadPackageXml(saved, TablePart).Root!;
        var pivotField = root.Element(Ns + "pivotFields")!.Elements(Ns + "pivotField").First();
        pivotField.Attribute("multipleItemSelectionAllowed").Should().BeNull();
        var items = pivotField.Element(Ns + "items")!.Elements(Ns + "item").ToList();
        items.Select(item => item.Attribute("x")?.Value).Should().Equal("0", "1", "2", null);
        items.Should().OnlyContain(item => item.Attribute("h") == null && item.Attribute("hidden") == null);
        root.Element(Ns + "pageFields")!.Element(Ns + "pageField")!.Attribute("item")!.Value.Should().Be("1");

        saved.Position = 0;
        var page = LoadPage(saved);
        page.SelectedItem.Should().Be("West");
        page.MultipleItemSelectionAllowed.Should().NotBe(true);
    }

    [Fact]
    public void Save_MultipleItems_SetsTheFlag_HidesUncheckedItemsWithH_AndOmitsPageFieldItem()
    {
        using var saved = XlsxPackageTestHelper.SaveWorkbook(CreateWorkbook(new PivotFieldModel(0, SelectedItems: ["East", "West"])));

        var root = XlsxPackageTestHelper.ReadPackageXml(saved, TablePart).Root!;
        var pivotField = root.Element(Ns + "pivotFields")!.Elements(Ns + "pivotField").First();
        pivotField.Attribute("multipleItemSelectionAllowed")!.Value.Should().Be("1");
        var items = pivotField.Element(Ns + "items")!.Elements(Ns + "item").ToList();
        items.Select(item => item.Attribute("h")?.Value).Should().Equal(null, null, "1", null);
        items.Should().OnlyContain(item => item.Attribute("hidden") == null);
        root.Element(Ns + "pageFields")!.Element(Ns + "pageField")!.Attribute("item").Should().BeNull();

        saved.Position = 0;
        var page = LoadPage(saved);
        page.SelectedItems.Should().Equal("East", "West");
        page.MultipleItemSelectionAllowed.Should().BeTrue();
    }

    [Fact]
    public void Save_OneItemWithSelectMultipleItemsOn_StaysAMultiSelection()
    {
        using var saved = XlsxPackageTestHelper.SaveWorkbook(CreateWorkbook(
            new PivotFieldModel(0, SelectedItem: "East", SelectedItems: ["East"], MultipleItemSelectionAllowed: true)));

        var root = XlsxPackageTestHelper.ReadPackageXml(saved, TablePart).Root!;
        root.Element(Ns + "pageFields")!.Element(Ns + "pageField")!.Attribute("item").Should().BeNull();
        root.Element(Ns + "pivotFields")!.Elements(Ns + "pivotField").First()
            .Element(Ns + "items")!.Elements(Ns + "item").Select(item => item.Attribute("h")?.Value)
            .Should().Equal(null, "1", "1", null);
    }

    [Fact]
    public void Load_PageFieldItem_IndexesThePivotFieldsSortedItemList()
    {
        using var package = XlsxPackageTestHelper.SaveWorkbook(CreateWorkbook(new PivotFieldModel(0, SelectedItem: "West", SelectedItems: ["West"])));
        // Excel sorted A-Z: North(x=2) is first; item="0" then means North, not East.
        XlsxPackageTestHelper.PatchPackageXml(package, TablePart, document =>
        {
            var root = document.Root!;
            var items = root.Element(Ns + "pivotFields")!.Elements(Ns + "pivotField").First().Element(Ns + "items")!;
            items.ReplaceNodes(
                new XElement(Ns + "item", new XAttribute("x", "2")),
                new XElement(Ns + "item", new XAttribute("x", "0")),
                new XElement(Ns + "item", new XAttribute("x", "1")),
                new XElement(Ns + "item", new XAttribute("t", "default")));
            root.Element(Ns + "pageFields")!.Element(Ns + "pageField")!.SetAttributeValue("item", "0");
            StripFreeXExtensions(document);
        });

        package.Position = 0;
        LoadPage(package).SelectedItem.Should().Be("North");
    }

    [Fact]
    public void LoadedPivot_ChangedToSelectMultipleItems_RewritesThePreservedPart()
    {
        using var package = XlsxPackageTestHelper.SaveWorkbook(CreateWorkbook(new PivotFieldModel(0, SelectedItem: "West", SelectedItems: ["West"])));
        package.Position = 0;
        var workbook = new XlsxFileAdapter().Load(package);
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.PageFields[0] = pivot.PageFields[0] with
        {
            SelectedItem = null,
            SelectedItems = ["East", "North"],
            MultipleItemSelectionAllowed = true,
        };

        using var resaved = XlsxPackageTestHelper.SaveWorkbook(workbook);
        var root = XlsxPackageTestHelper.ReadPackageXml(resaved, TablePart).Root!;
        var pivotField = root.Element(Ns + "pivotFields")!.Elements(Ns + "pivotField").First();
        pivotField.Attribute("multipleItemSelectionAllowed")!.Value.Should().Be("1");
        pivotField.Element(Ns + "items")!.Elements(Ns + "item").Select(item => item.Attribute("h")?.Value)
            .Should().Equal(null, "1", null, null);
        root.Element(Ns + "pageFields")!.Element(Ns + "pageField")!.Attribute("item").Should().BeNull();

        resaved.Position = 0;
        LoadPage(resaved).SelectedItems.Should().Equal("East", "North");
    }

    private static PivotFieldModel LoadPage(Stream stream) =>
        new XlsxFileAdapter().Load(stream).GetSheetAt(0).PivotTables.Single().PageFields.Single();

    private static Workbook CreateWorkbook(PivotFieldModel pageField)
    {
        var workbook = new Workbook("ReportFilter");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Region"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Amount"));
        var regions = new[] { "East", "West", "North" };
        for (var index = 0; index < regions.Length; index++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 1), new TextValue(regions[index]));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)(index + 2), 2), new NumberValue(index + 1));
        }

        var cache = new PivotCacheModel
        {
            CacheId = 1,
            SourceType = PivotCacheSourceType.WorksheetRange,
            SourceSheetName = sheet.Name,
            SourceReference = "A1:B4",
            RecordCount = 3,
        };
        cache.Fields.Add(new PivotCacheFieldModel("Region", SharedItemCount: 3, ContainsString: true, SharedItems: regions, SharedItemKinds: ['s', 's', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);

        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 2)),
            TargetRange = new GridRange(new CellAddress(sheet.Id, 3, 5), new CellAddress(sheet.Id, 8, 7)),
        };
        pivot.PageFields.Add(pageField);
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);
        return workbook;
    }
}
