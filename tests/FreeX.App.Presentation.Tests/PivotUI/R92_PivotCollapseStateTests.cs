using FluentAssertions;
using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PivotUI;

/// <summary>
/// R92-app-pivot-drilldown-5-1 coverage for planner-backed expand/collapse state.
/// Legacy session-state tests remain useful for older callers, while the latest test verifies
/// that persisted cache-item state drives the adornment and exposes its command target.
/// </summary>
public sealed class R92_PivotCollapseStateTests
{
    private static GridRange Range(Sheet sheet, uint r1, uint c1, uint r2, uint c2) =>
        new(new CellAddress(sheet.Id, r1, c1), new CellAddress(sheet.Id, r2, c2));

    private static void SeedSalesData(Sheet sheet)
    {
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Region"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Quarter"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Amount"));
        SetRow(sheet, 2, "East", "Q1", 10);
        SetRow(sheet, 3, "East", "Q2", 15);
        SetRow(sheet, 4, "West", "Q1", 20);
        SetRow(sheet, 5, "West", "Q2", 25);
    }

    private static void SetRow(Sheet sheet, uint row, string region, string quarter, double amount)
    {
        sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(region));
        sheet.SetCell(new CellAddress(sheet.Id, row, 2), new TextValue(quarter));
        sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(amount));
    }

    private static string? LabelText(Sheet sheet, PivotRowLabelAdornment adornment) =>
        sheet.GetCell(adornment.Cell.Row, adornment.Cell.Col)?.Value is TextValue text ? text.Value : null;

    private static (Workbook Workbook, Sheet Sheet, PivotTableModel Pivot) BuildTwoLevelCompactPivot()
    {
        var workbook = new Workbook("PivotCollapseState");
        var sheet = workbook.AddSheet("Data");
        SeedSalesData(sheet);
        var cache = new PivotCacheModel { CacheId = 1 };
        cache.Fields.Add(new PivotCacheFieldModel("Region", ContainsString: true, SharedItems: ["East", "West"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Quarter", ContainsString: true, SharedItems: ["Q1", "Q2"], SharedItemKinds: ['s', 's']));
        cache.Fields.Add(new PivotCacheFieldModel("Amount", ContainsNumber: true));
        workbook.PivotCaches.Add(cache);
        var pivot = new PivotTableModel
        {
            Name = "PT1",
            CacheId = 1,
            SourceRange = Range(sheet, 1, 1, 5, 3),
            TargetRange = Range(sheet, 2, 5, 12, 9),
            ReportLayout = PivotReportLayout.Compact,
            ShowExpandCollapseButtons = true,
        };
        pivot.RowFields.Add(new PivotFieldModel(0));
        pivot.RowFields.Add(new PivotFieldModel(1));
        pivot.DataFields.Add(new PivotDataFieldModel(2, "Sum of Amount", "sum"));
        sheet.PivotTables.Add(pivot);
        PivotTableRefreshService.Refresh(workbook, sheet, pivot);
        return (workbook, sheet, pivot);
    }

    [Fact]
    public void BuildRowLabelAdornments_CollapsedItem_ReportsIsExpandedFalse()
    {
        var (workbook, sheet, pivot) = BuildTwoLevelCompactPivot();
        var collapseState = new PivotCollapseState();
        collapseState.SetCollapsed(pivot.Name, pivot.RowFields[0].SourceFieldIndex, "East", collapsed: true);

        var adornments = PivotGridAdornmentPlanner.BuildRowLabelAdornments(workbook, sheet, collapseState);
        var buttoned = adornments.Where(a => a.ShowExpandCollapseButton).ToList();

        var eastAdornment = buttoned.Should()
            .ContainSingle(a => LabelText(sheet, a) == "East")
            .Subject;
        eastAdornment.IsExpanded.Should().BeFalse("the test explicitly collapsed the \"East\" item");

        var westAdornment = buttoned.Should()
            .ContainSingle(a => LabelText(sheet, a) == "West")
            .Subject;
        westAdornment.IsExpanded.Should().BeTrue("\"West\" was never collapsed");
    }

    [Fact]
    public void BuildRowLabelAdornments_ToggleCollapsed_FlipsBackToExpanded()
    {
        var (workbook, sheet, pivot) = BuildTwoLevelCompactPivot();
        var collapseState = new PivotCollapseState();
        var sourceFieldIndex = pivot.RowFields[0].SourceFieldIndex;
        collapseState.ToggleCollapsed(pivot.Name, sourceFieldIndex, "East");
        collapseState.IsCollapsed(pivot.Name, sourceFieldIndex, "East").Should().BeTrue();

        collapseState.ToggleCollapsed(pivot.Name, sourceFieldIndex, "East");

        collapseState.IsCollapsed(pivot.Name, sourceFieldIndex, "East").Should().BeFalse();
        var adornments = PivotGridAdornmentPlanner.BuildRowLabelAdornments(workbook, sheet, collapseState);
        adornments.Should().Contain(a =>
            a.ShowExpandCollapseButton &&
            LabelText(sheet, a) == "East" &&
            a.IsExpanded);
    }

    [Fact]
    public void BuildRowLabelAdornments_NoCollapseStateSupplied_AllAdornmentsStillReportExpanded()
    {
        // With no persisted item states and no legacy session state, every item defaults to expanded.
        var (workbook, sheet, _) = BuildTwoLevelCompactPivot();

        var adornments = PivotGridAdornmentPlanner.BuildRowLabelAdornments(workbook, sheet);

        adornments.Should().NotBeEmpty();
        adornments.Where(a => a.ShowExpandCollapseButton).Should().OnlyContain(a => a.IsExpanded);
    }

    [Fact]
    public void BuildRowLabelAdornments_UsesPersistedItemStateAndExposesCommandTarget()
    {
        var (workbook, sheet, pivot) = BuildTwoLevelCompactPivot();
        pivot.RowFields[0] = pivot.RowFields[0] with
        {
            ItemStates = [new PivotFieldItemState(0, Expanded: false)]
        };

        var eastAdornment = PivotGridAdornmentPlanner
            .BuildRowLabelAdornments(workbook, sheet)
            .Single(adornment => adornment.ShowExpandCollapseButton && LabelText(sheet, adornment) == "East");

        eastAdornment.IsExpanded.Should().BeFalse();
        eastAdornment.PivotTableName.Should().Be(pivot.Name);
        eastAdornment.SourceFieldIndex.Should().Be(0);
        eastAdornment.ItemIndex.Should().Be(0);
    }

    [Theory]
    [InlineData(PivotReportLayout.Compact)]
    [InlineData(PivotReportLayout.Outline)]
    [InlineData(PivotReportLayout.Tabular)]
    public void BuildRowLabelAdornments_CollapsedLastParentKeepsExpandTarget(PivotReportLayout layout)
    {
        var (workbook, sheet, pivot) = BuildTwoLevelCompactPivot();
        pivot.ReportLayout = layout;
        pivot.RowFields[0] = pivot.RowFields[0] with
        {
            ItemStates = [new PivotFieldItemState(1, Expanded: false)]
        };
        PivotTableRefreshService.Refresh(workbook, sheet, pivot);

        var west = PivotGridAdornmentPlanner
            .BuildRowLabelAdornments(workbook, sheet)
            .Single(adornment => LabelText(sheet, adornment) == "West");

        west.ShowExpandCollapseButton.Should().BeTrue();
        west.IsExpanded.Should().BeFalse();
        west.ItemIndex.Should().Be(1);
    }

    [Fact]
    public void PivotCollapseState_SetCollapsedFalse_RemovesEntry()
    {
        var state = new PivotCollapseState();
        state.SetCollapsed("PT1", 0, "East", collapsed: true);
        state.IsCollapsed("PT1", 0, "East").Should().BeTrue();

        state.SetCollapsed("PT1", 0, "East", collapsed: false);

        state.IsCollapsed("PT1", 0, "East").Should().BeFalse();
    }

    [Fact]
    public void PivotCollapseState_IsCaseInsensitiveOnItemValueButScopedPerFieldAndTable()
    {
        var state = new PivotCollapseState();
        state.SetCollapsed("PT1", 0, "East", collapsed: true);

        state.IsCollapsed("PT1", 0, "EAST").Should().BeTrue("item-value comparison matches the grid's own label comparisons");
        state.IsCollapsed("PT1", 1, "East").Should().BeFalse("collapse is scoped to its own source field");
        state.IsCollapsed("PT2", 0, "East").Should().BeFalse("collapse is scoped to its own pivot table");
    }
}
