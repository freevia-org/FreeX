using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel 2010+ "Show Values As" modes (% of Parent Row/Column/Total, % Running Total In, Rank Smallest/Largest)
/// have no ST_ShowDataAs token. Excel stores them as &lt;x14:dataField pivotShowAs="..."/&gt; inside the
/// dataField's extLst and omits showDataAs (MS-XLSX 2.6.25). FreeX used to write those tokens straight into
/// showDataAs, which is not schema-valid, and ignored the x14 extension on load.
/// </summary>
public sealed class PivotX14ShowValuesAsTests
{
    private static readonly XNamespace WorkbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace X14Ns = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private const string DataFieldExtUri = "{E15A36E0-9728-4e99-A89B-3F7291B0FE68}";

    [Theory]
    [InlineData(PivotShowValuesAs.PercentOfParentTotal, "percentOfParent")]
    [InlineData(PivotShowValuesAs.PercentOfParentRowTotal, "percentOfParentRow")]
    [InlineData(PivotShowValuesAs.PercentOfParentColumnTotal, "percentOfParentCol")]
    [InlineData(PivotShowValuesAs.PercentOfRunningTotalIn, "percentOfRunningTotal")]
    [InlineData(PivotShowValuesAs.RankSmallest, "rankAscending")]
    [InlineData(PivotShowValuesAs.RankLargest, "rankDescending")]
    public void Save_X14OnlyMode_WritesExtensionWithoutShowDataAs_AndRoundTrips(PivotShowValuesAs mode, string token)
    {
        var workbook = CreatePivotWorkbook();
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.DataFields[0] = pivot.DataFields[0] with { ShowValuesAs = mode, BaseFieldIndex = 0 };

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);
        var dataField = ReadDataField(saved);

        dataField.Attribute("showDataAs").Should().BeNull("ST_ShowDataAs has no token for this mode");
        dataField.Attribute("baseField")!.Value.Should().Be("0");
        ReadX14PivotShowAs(dataField).Should().Be(token);

        saved.Position = 0;
        var loaded = new XlsxFileAdapter().Load(saved);
        var loadedField = loaded.GetSheetAt(0).PivotTables.Single().DataFields.Single();
        loadedField.ShowValuesAs.Should().Be(mode);
        loadedField.BaseFieldIndex.Should().Be(0);
    }

    [Fact]
    public void Save_PercentRunningTotalWithoutBaseField_StillWritesRequiredBaseField()
    {
        var workbook = CreatePivotWorkbook();
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.DataFields[0] = pivot.DataFields[0] with { ShowValuesAs = PivotShowValuesAs.PercentOfRunningTotalIn, BaseFieldIndex = null };

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);

        ReadDataField(saved).Attribute("baseField")!.Value.Should().Be("0");
    }

    [Fact]
    public void Save_BaseSchemaMode_DoesNotWriteX14Extension()
    {
        var workbook = CreatePivotWorkbook();
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.DataFields[0] = pivot.DataFields[0] with { ShowValuesAs = PivotShowValuesAs.PercentOf, BaseFieldIndex = 0, BaseItem = "East" };

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);
        var dataField = ReadDataField(saved);

        dataField.Attribute("showDataAs")!.Value.Should().Be("percent");
        dataField.Element(WorkbookNs + "extLst").Should().BeNull();
    }

    [Fact]
    public void Load_ExcelX14PercentOfRunningTotal_IsRead()
    {
        using var package = XlsxPackageTestHelper.SaveWorkbook(CreatePivotWorkbook());
        XlsxPackageTestHelper.PatchPackageXml(package, "xl/pivotTables/pivotTable1.xml", document =>
        {
            var dataField = document.Root!.Element(WorkbookNs + "dataFields")!.Element(WorkbookNs + "dataField")!;
            dataField.SetAttributeValue("baseField", "0");
            dataField.SetAttributeValue("baseItem", "0");
            dataField.Add(ExcelX14Extension("percentOfRunningTotal"));
        });

        var workbook = new XlsxFileAdapter().Load(package);

        var field = workbook.GetSheetAt(0).PivotTables.Single().DataFields.Single();
        field.ShowValuesAs.Should().Be(PivotShowValuesAs.PercentOfRunningTotalIn);
        field.BaseFieldIndex.Should().Be(0);
    }

    [Fact]
    public void LoadEditSave_ExcelX14Mode_SwitchedToBaseMode_DropsExtensionAndWritesShowDataAs()
    {
        using var package = XlsxPackageTestHelper.SaveWorkbook(CreatePivotWorkbook());
        XlsxPackageTestHelper.PatchPackageXml(package, "xl/pivotTables/pivotTable1.xml", document =>
        {
            var dataField = document.Root!.Element(WorkbookNs + "dataFields")!.Element(WorkbookNs + "dataField")!;
            dataField.SetAttributeValue("baseField", "0");
            dataField.Add(ExcelX14Extension("rankDescending"));
        });
        var workbook = new XlsxFileAdapter().Load(package);
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.DataFields[0] = pivot.DataFields[0] with { ShowValuesAs = PivotShowValuesAs.PercentOfGrandTotal };

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);
        var dataFieldXml = ReadDataField(saved);

        dataFieldXml.Attribute("showDataAs")!.Value.Should().Be("percentOfTotal");
        ReadX14PivotShowAs(dataFieldXml).Should().BeNull();
    }

    [Fact]
    public void LoadEditSave_BaseMode_SwitchedToPercentRunningTotal_WritesExtensionNotShowDataAs()
    {
        using var package = XlsxPackageTestHelper.SaveWorkbook(CreatePivotWorkbook());
        var workbook = new XlsxFileAdapter().Load(package);
        var pivot = workbook.GetSheetAt(0).PivotTables.Single();
        pivot.DataFields[0] = pivot.DataFields[0] with { ShowValuesAs = PivotShowValuesAs.PercentOfRunningTotalIn, BaseFieldIndex = 0 };

        using var saved = XlsxPackageTestHelper.SaveWorkbook(workbook);
        var dataFieldXml = ReadDataField(saved);

        dataFieldXml.Attribute("showDataAs").Should().BeNull();
        dataFieldXml.Attribute("baseField")!.Value.Should().Be("0");
        ReadX14PivotShowAs(dataFieldXml).Should().Be("percentOfRunningTotal");

        saved.Position = 0;
        new XlsxFileAdapter().Load(saved).GetSheetAt(0).PivotTables.Single().DataFields.Single().ShowValuesAs
            .Should().Be(PivotShowValuesAs.PercentOfRunningTotalIn);
    }

    [Fact]
    public void Load_LegacyFreeXShowDataAsToken_StillRead()
    {
        // Files saved by FreeX before this fix carry the x14 token directly in showDataAs.
        using var package = XlsxPackageTestHelper.SaveWorkbook(CreatePivotWorkbook());
        XlsxPackageTestHelper.PatchPackageXml(package, "xl/pivotTables/pivotTable1.xml", document =>
            document.Root!.Element(WorkbookNs + "dataFields")!.Element(WorkbookNs + "dataField")!
                .SetAttributeValue("showDataAs", "percentOfParentRow"));

        var workbook = new XlsxFileAdapter().Load(package);

        workbook.GetSheetAt(0).PivotTables.Single().DataFields.Single().ShowValuesAs
            .Should().Be(PivotShowValuesAs.PercentOfParentRowTotal);
    }

    private static XElement ExcelX14Extension(string token) =>
        new(
            WorkbookNs + "extLst",
            new XElement(
                WorkbookNs + "ext",
                new XAttribute("uri", DataFieldExtUri),
                new XAttribute(XNamespace.Xmlns + "x14", X14Ns),
                new XElement(X14Ns + "dataField", new XAttribute("pivotShowAs", token))));

    private static XElement ReadDataField(MemoryStream saved)
    {
        saved.Position = 0;
        var pivotXml = XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotTables/pivotTable1.xml");
        return pivotXml.Root!.Element(WorkbookNs + "dataFields")!.Element(WorkbookNs + "dataField")!;
    }

    private static string? ReadX14PivotShowAs(XElement dataField) =>
        dataField.Element(WorkbookNs + "extLst")?
            .Elements(WorkbookNs + "ext")
            .Where(ext => string.Equals(ext.Attribute("uri")?.Value, DataFieldExtUri, StringComparison.OrdinalIgnoreCase))
            .Select(ext => ext.Element(X14Ns + "dataField")?.Attribute("pivotShowAs")?.Value)
            .FirstOrDefault(value => value is not null);

    private static Workbook CreatePivotWorkbook()
    {
        var workbook = new Workbook("PivotX14ShowValuesAs");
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
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);

        return workbook;
    }
}
