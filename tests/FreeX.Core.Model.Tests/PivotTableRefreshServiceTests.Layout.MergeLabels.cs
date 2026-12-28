using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed partial class PivotTableRefreshServiceTests
{
    [Fact]
    public void Refresh_MergeAndCenterLabelsMergesRepeatedOuterRowLabels()
    {
        var workbook = new Workbook("PivotMergeLabelsRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "I10"),
            ShowSubtotals = false,
            MergeAndCenterLabels = true,
            ShowRowStripes = true,
            // R90-render-pivot-layout-5-3: pin the (former) Tabular default -- the outer-row-label merge
            // this test asserts is a Tabular-layout-specific behavior (see the dedicated Compact sibling
            // test below for the Compact header-merge behavior).
            ReportLayout = PivotReportLayout.Tabular
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        sheet.MergedRegions.Should().Contain(new GridRange(Addr(sheet, "E3"), Addr(sheet, "E4")));
        sheet.MergedRegions.Should().Contain(new GridRange(Addr(sheet, "E5"), Addr(sheet, "E6")));
        Text(sheet, "E3").Should().Be("East");
        var eastStyle = workbook.GetStyle(sheet.GetCell(Addr(sheet, "E3"))!.StyleId);
        eastStyle.HorizontalAlignment.Should().Be(HorizontalAlignment.Center);
        eastStyle.VerticalAlignment.Should().Be(VerticalAlignment.Center);
        eastStyle.FillColor.Should().NotBeNull();
        sheet.GetCell(Addr(sheet, "E4")).Should().BeNull();
        Text(sheet, "E5").Should().Be("West");
        var westStyle = workbook.GetStyle(sheet.GetCell(Addr(sheet, "E5"))!.StyleId);
        westStyle.HorizontalAlignment.Should().Be(HorizontalAlignment.Center);
        westStyle.VerticalAlignment.Should().Be(VerticalAlignment.Center);
        westStyle.FillColor.Should().NotBeNull();
        sheet.GetCell(Addr(sheet, "E6")).Should().BeNull();
    }

    [Fact]
    public void Refresh_MergeAndCenterLabelsMergesSuppressedRepeatedOuterRowLabels()
    {
        var workbook = new Workbook("PivotMergeSuppressedLabelsRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "I10"),
            ShowSubtotals = false,
            RepeatItemLabels = false,
            MergeAndCenterLabels = true,
            ReportLayout = PivotReportLayout.Tabular
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        sheet.MergedRegions.Should().Contain(new GridRange(Addr(sheet, "E3"), Addr(sheet, "E4")));
        sheet.MergedRegions.Should().Contain(new GridRange(Addr(sheet, "E5"), Addr(sheet, "E6")));
        Text(sheet, "E3").Should().Be("East");
        sheet.GetCell(Addr(sheet, "E4")).Should().BeNull();
        Text(sheet, "E5").Should().Be("West");
        sheet.GetCell(Addr(sheet, "E6")).Should().BeNull();
    }

    [Fact]
    public void Refresh_MergeAndCenterLabelsMergesSubtotalCaptionsAcrossRowLabelColumns()
    {
        var workbook = new Workbook("PivotMergeSubtotalLabelsRefreshTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "I12"),
            ShowSubtotals = true,
            MergeAndCenterLabels = true,
            // R90-render-pivot-layout-5-1/5-3: pin the (former) Bottom/Tabular defaults this
            // subtotal-caption-merge test was written against.
            SubtotalPlacement = PivotSubtotalPlacement.Bottom,
            ReportLayout = PivotReportLayout.Tabular
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        sheet.MergedRegions.Should().Contain(new GridRange(Addr(sheet, "E5"), Addr(sheet, "F5")));
        sheet.MergedRegions.Should().Contain(new GridRange(Addr(sheet, "E8"), Addr(sheet, "F8")));
        Text(sheet, "E5").Should().Be("East Total");
        Text(sheet, "E8").Should().Be("West Total");
        var subtotalStyle = workbook.GetStyle(sheet.GetCell(Addr(sheet, "E5"))!.StyleId);
        subtotalStyle.HorizontalAlignment.Should().Be(HorizontalAlignment.Center);
        subtotalStyle.VerticalAlignment.Should().Be(VerticalAlignment.Center);
    }

    [Fact]
    public void Refresh_MergeAndCenterLabelsRemovesStalePivotMergesWhenDisabled()
    {
        var workbook = new Workbook("PivotMergeLabelsRefreshDisableTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        sheet.AddMergedRegion(new GridRange(Addr(sheet, "E3"), Addr(sheet, "E4")));
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "I10"),
            ShowSubtotals = false,
            MergeAndCenterLabels = false,
            ReportLayout = PivotReportLayout.Tabular
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        sheet.MergedRegions.Should().BeEmpty();
        Text(sheet, "E3").Should().Be("East");
        Text(sheet, "E4").Should().Be("East");
    }

    [Fact]
    public void Refresh_MergeAndCenterLabelsMergesColumnHeaderItemsAsExcelDoes()
    {
        var workbook = new Workbook("PivotCompactMatrixMergeHeaderTest");
        var sheet = workbook.AddSheet("Data");
        SeedSalesProductChannelData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "E5"),
            TargetRange = Range(sheet, "G2", "M10"),
            ReportLayout = PivotReportLayout.Compact,
            MergeAndCenterLabels = true,
            // R90-render-pivot-layout-5-1: pin the (former) no-subtotal default -- this test is about
            // the Compact row-label header merge, not subtotals.
            ShowSubtotals = false
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.ColumnFields.Add(new PivotFieldModel(2));
        pivot.ColumnFields.Add(new PivotFieldModel(3));
        pivot.DataFields.Add(new PivotDataFieldModel(4, "Sum of Amount", "sum"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        // As Excel draws it: each outer column item spans its group, the Grand Total caption spans
        // down to the last column-item row, and the compact "Row Labels" cell is not merged.
        sheet.MergedRegions.Should().BeEquivalentTo(new[]
        {
            new GridRange(Addr(sheet, "H3"), Addr(sheet, "I3")),
            new GridRange(Addr(sheet, "J3"), Addr(sheet, "K3")),
            new GridRange(Addr(sheet, "L3"), Addr(sheet, "L4"))
        });
        Text(sheet, "G2").Should().Be("Sum of Amount");
        Text(sheet, "H2").Should().Be("Column Labels");
        Text(sheet, "H3").Should().Be("Q1");
        Text(sheet, "J3").Should().Be("Q2");
        Text(sheet, "L3").Should().Be("Grand Total");
        Text(sheet, "G4").Should().Be("Row Labels");
        Text(sheet, "G5").Should().Be("East");
        Text(sheet, "G6").Should().Be("Widget");
        var headerStyle = workbook.GetStyle(sheet.GetCell(Addr(sheet, "H3"))!.StyleId);
        headerStyle.HorizontalAlignment.Should().Be(HorizontalAlignment.Center);
        headerStyle.VerticalAlignment.Should().Be(VerticalAlignment.Center);
    }

}
