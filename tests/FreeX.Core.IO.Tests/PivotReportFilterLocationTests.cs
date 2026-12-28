using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel's pivot &lt;location ref&gt; covers the report body only; the Filters area ("Product (All)")
/// sits rowPageCount rows above it, with one blank row between. FreeX keeps the Filters area inside
/// TargetRange, so it must take it off when writing and add it back when reading. Before this, a
/// FreeX-made pivot with a filter opened in Excel with the filter box drawn two rows above where
/// FreeX put it, and refreshing an Excel-made one drew the filter box inside the report.
/// </summary>
public sealed class PivotReportFilterLocationTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void Save_WritesTheBodyAsLocation_WithRowPageCount_AndReloadRestoresTheTargetRange()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        CellAddress At(string a1) => CellAddress.Parse(a1, sheet.Id);
        sheet.SetCell(At("A1"), new TextValue("Region"));
        sheet.SetCell(At("B1"), new TextValue("Product"));
        sheet.SetCell(At("C1"), new TextValue("Units"));
        sheet.SetCell(At("A2"), new TextValue("East"));
        sheet.SetCell(At("B2"), new TextValue("Apples"));
        sheet.SetCell(At("C2"), new NumberValue(10));
        sheet.SetCell(At("A3"), new TextValue("West"));
        sheet.SetCell(At("B3"), new TextValue("Pears"));
        sheet.SetCell(At("C3"), new NumberValue(20));

        var ctx = new TestCommandContext(workbook);
        new AddPivotTableCommand(
            sheet.Id,
            new GridRange(At("A1"), At("C3")),
            new GridRange(At("G1"), At("H6")),
            "PivotTable1",
            rowFieldIndexes: [0],
            dataFieldIndexes: [2]).Apply(ctx).Success.Should().BeTrue();
        var pivot = sheet.PivotTables.Single();
        pivot.PageFields.Add(new PivotFieldModel(1));
        new RefreshPivotTableCommand(sheet.Id, pivot.Name).Apply(ctx).Success.Should().BeTrue();
        sheet.GetValue(At("G1")).Should().Be(new TextValue("Product"), "FreeX draws the Filters area at the top of TargetRange");

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;

        var pivotPart = XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotTables/pivotTable1.xml");
        var location = pivotPart.Root!.Element(Main + "location")!;
        location.Attribute("ref")!.Value.Should().StartWith("G3:", "Excel's location starts at the report body, below the Filters row and a blank row");
        location.Attribute("rowPageCount")!.Value.Should().Be("1");
        location.Attribute("colPageCount")!.Value.Should().Be("1");

        saved.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(saved);
        var reloadedPivot = reloaded.GetSheetAt(0).PivotTables.Single();
        reloadedPivot.TargetRange.Start.Should().Be(new CellAddress(reloaded.GetSheetAt(0).Id, 1, 7));
    }

    [Theory]
    [InlineData("A3:O10", 1, true, "A1:O10")]
    [InlineData("C6:F9", 2, true, "C3:F9")]
    [InlineData("A3:O10", 0, true, "A3:O10")]
    [InlineData("A3:O10", 1, false, "A3:O10")]
    [InlineData("A2:O10", 1, true, "A2:O10")]
    public void Reader_WidensExcelLocationToIncludeTheFiltersArea(string reference, int rowPageCount, bool hasPageFields, string expected)
    {
        var location = new XElement(Main + "location", new XAttribute("ref", reference));
        if (rowPageCount > 0)
            location.SetAttributeValue("rowPageCount", rowPageCount);
        var pageFields = hasPageFields ? new XElement(Main + "pageFields", new XElement(Main + "pageField", new XAttribute("fld", 1))) : null;

        XlsxPivotTableReader.IncludeReportFilterArea(reference, location, pageFields).Should().Be(expected);
    }
}
