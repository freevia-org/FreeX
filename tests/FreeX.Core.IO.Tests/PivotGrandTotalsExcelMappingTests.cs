using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// Excel's grand-total attribute names are crossed with FreeX's. After Design &gt; Grand Totals &gt;
/// On for Rows Only, Excel keeps the right-hand Grand Total column, drops the bottom Grand Total row,
/// and saves rowGrandTotals="0". FreeX's ShowRowGrandTotals is that right-hand column, so it is
/// written as colGrandTotals. Before this, Excel opened FreeX's "rows only" pivot as "columns only".
/// </summary>
public sealed class PivotGrandTotalsExcelMappingTests
{
    [Fact]
    public void OnForRowsOnly_IsSavedAsExcelSavesIt_AndReloads()
    {
        var workbook = CreatePivotWorkbook(out var pivot);
        pivot.ShowRowGrandTotals = true;
        pivot.ShowColumnGrandTotals = false;

        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        var root = XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotTables/pivotTable1.xml").Root!;
        root.Attribute("rowGrandTotals")!.Value.Should().Be("0", "Excel writes On for Rows Only as rowGrandTotals=\"0\"");
        root.Attribute("colGrandTotals")!.Value.Should().Be("1");

        saved.Position = 0;
        var reloaded = new XlsxFileAdapter().Load(saved).GetSheetAt(0).PivotTables.Single();
        reloaded.ShowRowGrandTotals.Should().BeTrue();
        reloaded.ShowColumnGrandTotals.Should().BeFalse();
    }

    [Theory]
    [InlineData("rowGrandTotals", true, false)]
    [InlineData("colGrandTotals", false, true)]
    public void ExcelFile_OpensWithTheTotalsExcelShows(string attributeTurnedOff, bool rightColumn, bool bottomRow)
    {
        var workbook = CreatePivotWorkbook(out _);
        using var saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        XlsxPackageTestHelper.PatchPackageXml(saved, "xl/pivotTables/pivotTable1.xml", doc =>
        {
            doc.Root!.SetAttributeValue("rowGrandTotals", "1");
            doc.Root!.SetAttributeValue("colGrandTotals", "1");
            doc.Root!.SetAttributeValue(attributeTurnedOff, "0");
        });
        saved.Position = 0;

        var pivot = new XlsxFileAdapter().Load(saved).GetSheetAt(0).PivotTables.Single();
        pivot.ShowRowGrandTotals.Should().Be(rightColumn);
        pivot.ShowColumnGrandTotals.Should().Be(bottomRow);
    }

    private static Workbook CreatePivotWorkbook(out PivotTableModel pivot)
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Data");
        CellAddress At(string a1) => CellAddress.Parse(a1, sheet.Id);
        sheet.SetCell(At("A1"), new TextValue("Region"));
        sheet.SetCell(At("B1"), new TextValue("Month"));
        sheet.SetCell(At("C1"), new TextValue("Units"));
        sheet.SetCell(At("A2"), new TextValue("East"));
        sheet.SetCell(At("B2"), new TextValue("Jan"));
        sheet.SetCell(At("C2"), new NumberValue(10));
        sheet.SetCell(At("A3"), new TextValue("West"));
        sheet.SetCell(At("B3"), new TextValue("Feb"));
        sheet.SetCell(At("C3"), new NumberValue(20));

        var ctx = new TestCommandContext(workbook);
        new AddPivotTableCommand(
            sheet.Id,
            new GridRange(At("A1"), At("C3")),
            new GridRange(At("G1"), At("J6")),
            "PivotTable1",
            rowFieldIndexes: [0],
            dataFieldIndexes: [2]).Apply(ctx).Success.Should().BeTrue();
        pivot = sheet.PivotTables.Single();
        new RefreshPivotTableCommand(sheet.Id, pivot.Name).Apply(ctx).Success.Should().BeTrue();
        return workbook;
    }
}
