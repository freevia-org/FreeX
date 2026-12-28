using System.Xml.Linq;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

/// <summary>
/// PivotTable Analyze &gt; Clear &gt; Clear All leaves an empty report. Excel saves that report with no
/// row, column, filter or value fields, no item rows or columns, and a three-by-eighteen location
/// from the report's top-left cell (read from a file Excel saved after PivotTable.ClearTable). A
/// file that kept the old items or data fields would show the old report when Excel opens it.
/// </summary>
public sealed class PivotClearAllSaveTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void NewPivot_ClearedAndSaved_IsAnEmptyReport()
    {
        var workbook = CreatePivotWorkbook(out var sheet, out var pivot);
        new ClearAllPivotTableCommand(sheet.Id, pivot.Name).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        AssertEmptyReport(SaveAndReadPivotXml(workbook, out var saved));
        AssertReloadsEmpty(saved);
    }

    [Fact]
    public void PivotFromAFile_ClearedAndSavedAgain_DropsTheOldFieldsAndItems()
    {
        var first = CreatePivotWorkbook(out _, out _);
        SaveAndReadPivotXml(first, out var once).Element(Main + "dataFields").Should().NotBeNull();
        once.Position = 0;
        var workbook = new XlsxFileAdapter().Load(once);
        var sheet = workbook.GetSheetAt(0);
        var pivot = sheet.PivotTables.Single();
        pivot.PackagePart.Should().NotBeNullOrWhiteSpace("a pivot read from a file is saved by rewriting its own part");

        new ClearAllPivotTableCommand(sheet.Id, pivot.Name).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        AssertEmptyReport(SaveAndReadPivotXml(workbook, out var twice));
        AssertReloadsEmpty(twice);
    }

    [Fact]
    public void PivotWithAFilter_ClearAll_KeepsTheEmptyReportWhereTheBodyWas()
    {
        // Excel cleared a pivot with a Filters area in A1:B1 and its body from A3, and saved the
        // empty report's location as A3:C20, not A1:C18.
        var workbook = CreatePivotWorkbook(out var sheet, out var pivot);
        var ctx = new TestCommandContext(workbook);
        pivot.ColumnFields.Clear();
        pivot.PageFields.Add(new PivotFieldModel(1));
        new RefreshPivotTableCommand(sheet.Id, pivot.Name).Apply(ctx).Success.Should().BeTrue();
        var originalTarget = pivot.TargetRange;
        var bodyRow = PivotHeaderLayout.BodyStartRow(pivot);
        bodyRow.Should().Be(originalTarget.Start.Row + 2);

        var command = new ClearAllPivotTableCommand(sheet.Id, pivot.Name);
        command.Apply(ctx).Success.Should().BeTrue();

        PivotHeaderLayout.EmptyReportRange(pivot).Start.Should().Be(
            new CellAddress(sheet.Id, bodyRow, originalTarget.Start.Col));
        SaveAndReadPivotXml(workbook, out _).Element(Main + "location")!.Attribute("ref")!.Value
            .Should().Be("G3:I20");

        command.Revert(ctx);
        pivot.TargetRange.Should().Be(originalTarget);
    }

    [Fact]
    public void ClearAll_UndoBringsTheReportBack()
    {
        var workbook = CreatePivotWorkbook(out var sheet, out var pivot);
        var before = sheet.GetCell(1, 7)?.Value;
        var ctx = new TestCommandContext(workbook);
        var command = new ClearAllPivotTableCommand(sheet.Id, pivot.Name);

        command.Apply(ctx).Success.Should().BeTrue();
        pivot.DataFields.Should().BeEmpty();
        sheet.GetCell(1, 7)?.Value.Should().BeNull();

        command.Revert(ctx);
        pivot.DataFields.Should().ContainSingle();
        pivot.RowFields.Should().ContainSingle();
        pivot.ColumnFields.Should().ContainSingle();
        sheet.GetCell(1, 7)!.Value.Should().Be(before);
    }

    [Fact]
    public void ClearAll_OnAnEmptyReport_IsANoOp()
    {
        var workbook = CreatePivotWorkbook(out var sheet, out var pivot);
        var ctx = new TestCommandContext(workbook);
        new ClearAllPivotTableCommand(sheet.Id, pivot.Name).Apply(ctx).Success.Should().BeTrue();

        new ClearAllPivotTableCommand(sheet.Id, pivot.Name).Apply(ctx).IsNoOp.Should().BeTrue();
    }

    private static void AssertEmptyReport(XElement root)
    {
        foreach (var name in new[] { "rowFields", "colFields", "pageFields", "dataFields", "rowItems", "colItems" })
            root.Element(Main + name).Should().BeNull($"an empty report has no {name}");

        var location = root.Element(Main + "location")!;
        location.Attribute("ref")!.Value.Should().Be("G1:I18");
        location.Attribute("firstHeaderRow")!.Value.Should().Be("1");
        location.Attribute("firstDataRow")!.Value.Should().Be("1");
        location.Attribute("firstDataCol")!.Value.Should().Be("0");
        root.Element(Main + "pivotFields")!.Elements(Main + "pivotField")
            .Should().OnlyContain(field => field.Attribute("axis") == null && field.Attribute("dataField") == null);
    }

    private static void AssertReloadsEmpty(MemoryStream saved)
    {
        saved.Position = 0;
        var pivot = new XlsxFileAdapter().Load(saved).GetSheetAt(0).PivotTables.Single();
        pivot.RowFields.Should().BeEmpty();
        pivot.ColumnFields.Should().BeEmpty();
        pivot.DataFields.Should().BeEmpty();
    }

    private static XElement SaveAndReadPivotXml(Workbook workbook, out MemoryStream saved)
    {
        saved = new MemoryStream();
        new XlsxFileAdapter().Save(workbook, saved);
        saved.Position = 0;
        return XlsxPackageTestHelper.ReadPackageXml(saved, "xl/pivotTables/pivotTable1.xml").Root!;
    }

    private static Workbook CreatePivotWorkbook(out Sheet sheet, out PivotTableModel pivot)
    {
        var workbook = new Workbook("Book");
        var dataSheet = workbook.AddSheet("Data");
        sheet = dataSheet;
        CellAddress At(string a1) => CellAddress.Parse(a1, dataSheet.Id);
        dataSheet.SetCell(At("A1"), new TextValue("Region"));
        dataSheet.SetCell(At("B1"), new TextValue("Month"));
        dataSheet.SetCell(At("C1"), new TextValue("Units"));
        dataSheet.SetCell(At("A2"), new TextValue("East"));
        dataSheet.SetCell(At("B2"), new TextValue("Jan"));
        dataSheet.SetCell(At("C2"), new NumberValue(10));
        dataSheet.SetCell(At("A3"), new TextValue("West"));
        dataSheet.SetCell(At("B3"), new TextValue("Feb"));
        dataSheet.SetCell(At("C3"), new NumberValue(20));

        var ctx = new TestCommandContext(workbook);
        new AddPivotTableCommand(
            dataSheet.Id,
            new GridRange(At("A1"), At("C3")),
            new GridRange(At("G1"), At("J6")),
            "PivotTable1",
            rowFieldIndexes: [0],
            dataFieldIndexes: [2]).Apply(ctx).Success.Should().BeTrue();
        pivot = dataSheet.PivotTables.Single();
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        new RefreshPivotTableCommand(dataSheet.Id, pivot.Name).Apply(ctx).Success.Should().BeTrue();
        return workbook;
    }
}
