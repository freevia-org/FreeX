using FluentAssertions;
using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Model;
using FreeX.Ribbon.Definitions;

namespace FreeX.App.Presentation.Tests.PivotUI;

/// <summary>
/// The Design tab's Layout menus set options outright, as Excel's do (checked side by side with
/// Excel through Alt, J, Y, G / T / P / B).
/// </summary>
public sealed class PivotDesignMenuPlannerTests
{
    private static readonly PivotDesignOptionsValues Defaults = new(
        ShowRowGrandTotals: true,
        ShowColumnGrandTotals: true,
        ShowSubtotals: true,
        SubtotalPlacement: PivotSubtotalPlacement.Top,
        RepeatItemLabels: false,
        BlankLineAfterItems: false,
        StyleName: "PivotStyleMedium2",
        ReportLayout: PivotReportLayout.Compact,
        ShowRowHeaders: true,
        ShowColumnHeaders: true,
        ShowRowStripes: false,
        ShowColumnStripes: false,
        ShowFieldHeaders: true);

    [Theory]
    [InlineData(FreeXRibbonCommandIds.PivotGrandTotalsOff, false, false)]
    [InlineData(FreeXRibbonCommandIds.PivotGrandTotalsOn, true, true)]
    [InlineData(FreeXRibbonCommandIds.PivotGrandTotalsRowsOnly, true, false)]
    [InlineData(FreeXRibbonCommandIds.PivotGrandTotalsColumnsOnly, false, true)]
    public void GrandTotals(string commandId, bool rows, bool columns)
    {
        var result = PivotDesignMenuPlanner.Apply(commandId, Defaults with { ShowRowGrandTotals = !rows, ShowColumnGrandTotals = !columns })!;
        result.ShowRowGrandTotals.Should().Be(rows);
        result.ShowColumnGrandTotals.Should().Be(columns);
    }

    [Fact]
    public void SubtotalsLayoutAndBlankRows()
    {
        PivotDesignMenuPlanner.Apply(FreeXRibbonCommandIds.PivotSubtotalsNone, Defaults)!.ShowSubtotals.Should().BeFalse();
        var bottom = PivotDesignMenuPlanner.Apply(FreeXRibbonCommandIds.PivotSubtotalsBottom, Defaults with { ShowSubtotals = false })!;
        bottom.ShowSubtotals.Should().BeTrue();
        bottom.SubtotalPlacement.Should().Be(PivotSubtotalPlacement.Bottom);
        PivotDesignMenuPlanner.Apply(FreeXRibbonCommandIds.PivotSubtotalsTop, bottom)!.SubtotalPlacement.Should().Be(PivotSubtotalPlacement.Top);

        PivotDesignMenuPlanner.Apply(FreeXRibbonCommandIds.PivotLayoutTabular, Defaults)!.ReportLayout.Should().Be(PivotReportLayout.Tabular);
        PivotDesignMenuPlanner.Apply(FreeXRibbonCommandIds.PivotLayoutOutline, Defaults)!.ReportLayout.Should().Be(PivotReportLayout.Outline);
        PivotDesignMenuPlanner.Apply(FreeXRibbonCommandIds.PivotLayoutCompact, Defaults with { ReportLayout = PivotReportLayout.Tabular })!.ReportLayout.Should().Be(PivotReportLayout.Compact);
        PivotDesignMenuPlanner.Apply(FreeXRibbonCommandIds.PivotLayoutRepeatLabels, Defaults)!.RepeatItemLabels.Should().BeTrue();
        PivotDesignMenuPlanner.Apply(FreeXRibbonCommandIds.PivotLayoutNoRepeatLabels, Defaults with { RepeatItemLabels = true })!.RepeatItemLabels.Should().BeFalse();
        PivotDesignMenuPlanner.Apply(FreeXRibbonCommandIds.PivotBlankRowsInsert, Defaults)!.BlankLineAfterItems.Should().BeTrue();
        PivotDesignMenuPlanner.Apply(FreeXRibbonCommandIds.PivotBlankRowsRemove, Defaults with { BlankLineAfterItems = true })!.BlankLineAfterItems.Should().BeFalse();
    }

    [Fact]
    public void EveryMenuItemIsHandled_AndOtherIdsAreNot()
    {
        PivotDesignMenuPlanner.CommandIds.Should().OnlyContain(id => PivotDesignMenuPlanner.Apply(id, Defaults) != null);
        PivotDesignMenuPlanner.Apply("Refresh", Defaults).Should().BeNull();
    }
}
