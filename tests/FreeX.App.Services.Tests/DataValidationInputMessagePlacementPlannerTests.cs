using FluentAssertions;
using FreeX.App.Services;

namespace FreeX.App.Services.Tests;

public sealed class DataValidationInputMessagePlacementPlannerTests
{
    [Fact]
    public void Plan_KeepsTooltipBelowCellWhenItFits()
    {
        var placement = DataValidationInputMessagePlacementPlanner.Plan(
            cellLeft: 40,
            cellTop: 20,
            cellBottom: 40,
            viewportWidth: 500,
            viewportHeight: 400);

        placement.Should().Be(new DataValidationInputMessagePlacement(40, 42));
    }

    [Fact]
    public void Plan_FlipsAboveNearViewportBottomEvenWhenCellIsLessThanOneTooltipHeightFromTop()
    {
        var placement = DataValidationInputMessagePlacementPlanner.Plan(
            cellLeft: 10,
            cellTop: 78,
            cellBottom: 98,
            viewportWidth: 300,
            viewportHeight: 150);

        placement.Should().Be(new DataValidationInputMessagePlacement(10, 0));
    }

    [Fact]
    public void Plan_ClampsTooltipAboveCellAndHorizontallyInsideViewport()
    {
        var placement = DataValidationInputMessagePlacementPlanner.Plan(
            cellLeft: 280,
            cellTop: 220,
            cellBottom: 240,
            viewportWidth: 300,
            viewportHeight: 300);

        placement.Should().Be(new DataValidationInputMessagePlacement(140, 98));
    }

    [Fact]
    public void Plan_ClampsAboveCellPlacementToViewportTopWhenTooltipCannotFitAbove()
    {
        var placement = DataValidationInputMessagePlacementPlanner.Plan(
            cellLeft: 0,
            cellTop: 90,
            cellBottom: 110,
            viewportWidth: 300,
            viewportHeight: 150);

        placement.Should().Be(new DataValidationInputMessagePlacement(0, 0));
    }
}
