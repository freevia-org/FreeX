using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed partial class PivotTableRefreshServiceTests
{
    [Fact]
    public void Refresh_CompactReportLayoutUsesSingleRowLabelColumnForMatrix()
    {
        var workbook = new Workbook("PivotCompactMatrixLayoutTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "J8"),
            ReportLayout = PivotReportLayout.Compact,
            // R90-render-pivot-layout-5-1: pin the (former) no-subtotal default -- this test is about
            // the compact single-row-label-column matrix layout, not subtotals.
            ShowSubtotals = false
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.ColumnFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E3").Should().Be("Row Labels");
        Text(sheet, "F3").Should().Be("Q1");
        Text(sheet, "G3").Should().Be("Q2");
        Text(sheet, "H3").Should().Be("Grand Total");
        // As Excel draws it: the outer item on its own row, the inner items under it in the same column.
        Text(sheet, "E4").Should().Be("East");
        sheet.GetValue(Addr(sheet, "F4")).Should().BeOfType<BlankValue>();
        Text(sheet, "E5").Should().Be("Q1");
        Number(sheet, "F5").Should().Be(10);
        // An East/Q2 intersection with no source rows is blank in Excel, not 0.
        sheet.GetValue(Addr(sheet, "G5")).Should().BeOfType<BlankValue>();
        Number(sheet, "H5").Should().Be(10);
        Text(sheet, "E7").Should().Be("West");
        Text(sheet, "E9").Should().Be("Q2");
        sheet.GetValue(Addr(sheet, "F9")).Should().BeOfType<BlankValue>();
        Number(sheet, "G9").Should().Be(25);
        Number(sheet, "H9").Should().Be(25);
        workbook.GetStyle(sheet.GetCell(Addr(sheet, "E9"))!.StyleId).IndentLevel.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Refresh_CompactMatrixWritesBottomSubtotalsPerColumn()
    {
        var workbook = new Workbook("PivotCompactMatrixSubtotalTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesChannelData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "D9"),
            TargetRange = Range(sheet, "F2", "J12"),
            ReportLayout = PivotReportLayout.Compact,
            ShowSubtotals = true,
            // R90-render-pivot-layout-5-1: pin the (former) Bottom default -- this test name and
            // assertions specifically target Bottom-placed subtotals.
            SubtotalPlacement = PivotSubtotalPlacement.Bottom,
            StyleName = "PivotStyleMedium9"
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.ColumnFields.Add(new PivotFieldModel(2));
        pivot.DataFields.Add(new PivotDataFieldModel(3, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        // As Excel draws it: "East" heads its group, then the items, then "East Total".
        Text(sheet, "F4").Should().Be("East");
        Text(sheet, "F5").Should().Be("Q1");
        Text(sheet, "F7").Should().Be("East Total");
        Number(sheet, "G7").Should().Be(30);
        Number(sheet, "H7").Should().Be(40);
        Number(sheet, "I7").Should().Be(70);
        Text(sheet, "F8").Should().Be("West");
        Text(sheet, "F11").Should().Be("West Total");
        Number(sheet, "G11").Should().Be(70);
        Number(sheet, "H11").Should().Be(80);
        Number(sheet, "I11").Should().Be(150);
        workbook.GetStyle(sheet.GetCell(Addr(sheet, "F7"))!.StyleId).FillColor.Should().Be(new CellColor(192, 230, 245));
    }

    [Fact]
    public void Refresh_CompactMatrixWritesTopSubtotalsPerColumn()
    {
        var workbook = new Workbook("PivotCompactMatrixTopSubtotalTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesChannelData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "D9"),
            TargetRange = Range(sheet, "F2", "J12"),
            ReportLayout = PivotReportLayout.Compact,
            ShowSubtotals = true,
            SubtotalPlacement = PivotSubtotalPlacement.Top,
            StyleName = "PivotStyleMedium9"
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.ColumnFields.Add(new PivotFieldModel(2));
        pivot.DataFields.Add(new PivotDataFieldModel(3, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        // As Excel draws it: the group's own "East" row carries its subtotals.
        Text(sheet, "F4").Should().Be("East");
        Number(sheet, "G4").Should().Be(30);
        Number(sheet, "H4").Should().Be(40);
        Number(sheet, "I4").Should().Be(70);
        Text(sheet, "F5").Should().Be("Q1");
        Text(sheet, "F7").Should().Be("West");
        Number(sheet, "G7").Should().Be(70);
        Number(sheet, "H7").Should().Be(80);
        Number(sheet, "I7").Should().Be(150);
        Text(sheet, "F8").Should().Be("Q1");
        workbook.GetStyle(sheet.GetCell(Addr(sheet, "F4"))!.StyleId).FillColor.Should().Be(new CellColor(192, 230, 245));
    }

    [Fact]
    public void Refresh_CompactMatrixBlankLineAfterItemsKeepsSpacerAfterTopSubtotalGroup()
    {
        var workbook = new Workbook("PivotCompactMatrixTopSubtotalBlankLineTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesChannelData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "D9"),
            TargetRange = Range(sheet, "F2", "J14"),
            ReportLayout = PivotReportLayout.Compact,
            ShowSubtotals = true,
            SubtotalPlacement = PivotSubtotalPlacement.Top,
            BlankLineAfterItems = true
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.ColumnFields.Add(new PivotFieldModel(2));
        pivot.DataFields.Add(new PivotDataFieldModel(3, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "F4").Should().Be("East");
        Text(sheet, "F5").Should().Be("Q1");
        Text(sheet, "F6").Should().Be("Q2");
        sheet.GetCell(Addr(sheet, "F7")).Should().BeNull();
        Text(sheet, "F8").Should().Be("West");
        Text(sheet, "F9").Should().Be("Q1");
        Text(sheet, "F10").Should().Be("Q2");
        sheet.GetCell(Addr(sheet, "F11")).Should().BeNull();
        Text(sheet, "F12").Should().Be("Grand Total");
    }

    [Fact]
    public void Refresh_CompactMatrixBlankLineAfterItemsKeepsSpacerAfterBottomSubtotal()
    {
        var workbook = new Workbook("PivotCompactMatrixSubtotalBlankLineTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesChannelData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "D9"),
            TargetRange = Range(sheet, "F2", "J14"),
            ReportLayout = PivotReportLayout.Compact,
            ShowSubtotals = true,
            // R90-render-pivot-layout-5-1: pin the (former) Bottom default -- this test name and
            // assertions specifically target Bottom-placed subtotals.
            SubtotalPlacement = PivotSubtotalPlacement.Bottom,
            BlankLineAfterItems = true
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.ColumnFields.Add(new PivotFieldModel(2));
        pivot.DataFields.Add(new PivotDataFieldModel(3, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "F7").Should().Be("East Total");
        sheet.GetCell(Addr(sheet, "F8")).Should().BeNull();
        Text(sheet, "F9").Should().Be("West");
        Text(sheet, "F10").Should().Be("Q1");
        Text(sheet, "F12").Should().Be("West Total");
        sheet.GetCell(Addr(sheet, "F13")).Should().BeNull();
        Text(sheet, "F14").Should().Be("Grand Total");
    }

}
