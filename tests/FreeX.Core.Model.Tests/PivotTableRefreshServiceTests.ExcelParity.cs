using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>Behaviours pinned against real Excel PivotTables (read back through COM).</summary>
public sealed partial class PivotTableRefreshServiceTests
{
    private static PivotTableModel QuarterPivot(Sheet sheet, PivotDataFieldModel dataField)
    {
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "H10"),
        };
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(dataField);
        return pivot;
    }

    private static bool IsBlankCell(Sheet sheet, string a1) => sheet.GetValue(Addr(sheet, a1)) is BlankValue;

    [Fact]
    public void Refresh_SortOnInnerRowFieldByValueOrdersItemsWithinEachParent()
    {
        var workbook = new Workbook("PivotNestedSort");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = new PivotTableModel
        {
            Name = "PivotTable1",
            CacheId = 1,
            SourceRange = Range(sheet, "A1", "C5"),
            TargetRange = Range(sheet, "E2", "H10"),
            ReportLayout = PivotReportLayout.Tabular,
            ShowSubtotals = false,
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        pivot.Sorts.Add(new PivotSortModel(PivotSortTarget.Value, PivotSortDirection.Descending, 0, 1));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        // Regions keep their natural order; Quarter is sorted by value (largest first) inside each region.
        Text(sheet, "E3").Should().Be("East");
        Text(sheet, "F3").Should().Be("Q2");
        Number(sheet, "G3").Should().Be(15);
        Text(sheet, "F4").Should().Be("Q1");
        Text(sheet, "E5").Should().Be("West");
        Text(sheet, "F5").Should().Be("Q2");
        Number(sheet, "G5").Should().Be(25);
        Text(sheet, "F6").Should().Be("Q1");
    }

    [Fact]
    public void Refresh_DifferenceFromPreviousItemLeavesFirstItemAndGrandTotalBlank()
    {
        var workbook = new Workbook("PivotDiffPrevious");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = QuarterPivot(sheet, new PivotDataFieldModel(2, "Diff", "sum",
            ShowValuesAs: PivotShowValuesAs.DifferenceFrom, BaseFieldIndex: 1, BaseItem: "(previous)"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        IsBlankCell(sheet, "F3").Should().BeTrue();
        Number(sheet, "F4").Should().Be(10); // Q2 (40) - Q1 (30)
        IsBlankCell(sheet, "F5").Should().BeTrue();
    }

    [Fact]
    public void Refresh_PercentDifferenceFromPreviousItemUsesTheNeighbouringItem()
    {
        var workbook = new Workbook("PivotPctDiffPrevious");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = QuarterPivot(sheet, new PivotDataFieldModel(2, "PctDiff", "sum",
            ShowValuesAs: PivotShowValuesAs.PercentDifferenceFrom, BaseFieldIndex: 1, BaseItem: "(previous)"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        IsBlankCell(sheet, "F3").Should().BeTrue();
        Number(sheet, "F4").Should().BeApproximately(10d / 30d, 1e-9);
    }

    [Fact]
    public void Refresh_PercentOfBaseItemShowsTheRatioToThatItemAndBlanksTheGrandTotal()
    {
        var workbook = new Workbook("PivotPercentOf");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = QuarterPivot(sheet, new PivotDataFieldModel(2, "PctOf", "sum",
            ShowValuesAs: PivotShowValuesAs.PercentOf, BaseFieldIndex: 1, BaseItem: "Q1"));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Number(sheet, "F3").Should().Be(1);
        Number(sheet, "F4").Should().BeApproximately(40d / 30d, 1e-9);
        IsBlankCell(sheet, "F5").Should().BeTrue();
    }

    [Fact]
    public void Refresh_RankLeavesTheGrandTotalBlank()
    {
        var workbook = new Workbook("PivotRankGrandTotal");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var pivot = QuarterPivot(sheet, new PivotDataFieldModel(2, "Rank", "sum",
            ShowValuesAs: PivotShowValuesAs.RankSmallest, BaseFieldIndex: 1));

        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        Number(sheet, "F3").Should().Be(1);
        Number(sheet, "F4").Should().Be(2);
        IsBlankCell(sheet, "F5").Should().BeTrue();
    }

    [Theory]
    [InlineData(20d, 1d, 20d, 5d, "16-20")]
    [InlineData(21d, 1d, 20d, 5d, ">20")]
    [InlineData(1000d, 0d, 1000d, 250d, "750-999")]
    [InlineData(250d, 0d, 1000d, 250d, "250-499")]
    public void NumberRangeGrouping_EndingAtValueStaysInTheLastInterval(double value, double start, double end, double interval, string expected) =>
        PivotTableRefreshService.GroupKeyText(new NumberValue(value), PivotFieldGrouping.NumberRange, start, end, interval)
            .Should().Be(expected);
}
