using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed partial class PivotTableRefreshServiceTests
{
    [Fact]
    public void Refresh_ReadsSpilledSourceHeadersAndValues()
    {
        var workbook = new Workbook("Spill pivot");
        var sheet = workbook.AddSheet("Data");
        void SpillRow(uint row, string label, ScalarValue value)
        {
            var anchor = new CellAddress(sheet.Id, row, 1);
            sheet.SetCell(anchor, new TextValue(label));
            sheet.SetSpillRange(anchor, new RangeValue(new ScalarValue[,] { { new TextValue(label), value } }, row, 1));
        }
        SpillRow(1, "Region", new TextValue("Amount"));
        SpillRow(2, "East", new NumberValue(25));
        SpillRow(3, "West", new NumberValue(45));
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1", CacheId = 1,
            SourceRange = Range(sheet, "A1", "B3"),
            TargetRange = Range(sheet, "E2", "G6"),
            ReportLayout = PivotReportLayout.Tabular
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(1, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E2").Should().Be("Region");
        Number(sheet, "F3").Should().Be(25);
        Number(sheet, "F4").Should().Be(45);
        Number(sheet, "F5").Should().Be(70);
    }

    [Fact]
    public void Refresh_MaterializesRowFieldSumAndGrandTotal()
    {
        var workbook = new Workbook("PivotRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "G6"),
            ReportLayout = PivotReportLayout.Tabular
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E2").Should().Be("Region");
        Text(sheet, "F2").Should().Be("Sum of Amount");
        Text(sheet, "E3").Should().Be("East");
        Number(sheet, "F3").Should().Be(25);
        Text(sheet, "E4").Should().Be("West");
        Number(sheet, "F4").Should().Be(45);
        Text(sheet, "E5").Should().Be("Grand Total");
        Number(sheet, "F5").Should().Be(70);
    }

    [Fact]
    public void Refresh_UsesCustomGrandTotalCaptionForRowPivotStyleAndDetails()
    {
        var workbook = new Workbook("PivotCustomGrandTotalCaptionTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "G6"),
            GrandTotalCaption = "Overall Total",
            StyleName = "PivotStyleMedium2"
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Text(sheet, "E5").Should().Be("Overall Total");
        Number(sheet, "F5").Should().Be(70);
        workbook.GetStyle(sheet.GetCell(Addr(sheet, "E5"))!.StyleId).FillColor
            .Should().BeNull();
        var detail = PivotTableRefreshService.ExtractDetailRows(workbook, sheet, pivot, Addr(sheet, "F5"));
        detail.Rows.Should().HaveCount(4);
    }

}
