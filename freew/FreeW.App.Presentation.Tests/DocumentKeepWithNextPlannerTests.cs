using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentKeepWithNextPlannerTests
{
    [Fact]
    public void AKeptChainIncludesTheTerminalLeadingRequirementRatherThanItsTail()
    {
        var result = DocumentKeepWithNextPlanner.Measure([
            new(20, 20, true), new(20, 20, true), new(140, 40, false)]);
        result.Should().Be(new DocumentKeepRequirement(80, 3));
        DocumentKeepWithNextPlanner.Place(result.HeightDip, 100, 180, 180).Should().Be(DocumentKeepPlacement.Stay);
    }

    [Fact]
    public void ExplicitBarrierPreventsAReservationAcrossSections()
    {
        DocumentKeepWithNextPlanner.Measure([new(20, 20, true, BarrierAfter: true), new(80, 80, false)])
            .Should().Be(new DocumentKeepRequirement(0, 1));
        DocumentKeepWithNextPlanner.Measure([new(20, 20, true), new(80, 80, false, BarrierBefore: true)])
            .Should().Be(new DocumentKeepRequirement(0, 1));
    }

    [Fact]
    public void AFirstRowRequirementCanMoveTheHeadingWithoutReservingTheWholeTable()
    {
        var result = DocumentKeepWithNextPlanner.Measure([new(20, 20, true), new(300, 80, false)]);
        result.HeightDip.Should().Be(100);
        DocumentKeepWithNextPlanner.Place(result.HeightDip, 100, 180, 180).Should().Be(DocumentKeepPlacement.NextPage);
    }

    [Fact]
    public void OnlyAnAuthoredKeepJoinsTheHeaderAndFirstBodyRow()
    {
        var separate = DocumentKeepWithNextPlanner.GroupRows([30, 80, 80], [1, 2, 3], [false, false, false]);
        separate.Select(group => group.HeightDip).Should().Equal(30, 80, 80);
        var kept = DocumentKeepWithNextPlanner.GroupRows([30, 80, 80], [1, 2, 3], [true, false, false]);
        kept.Should().Equal(new DocumentKeepRowGroup(0, 2, 110), new DocumentKeepRowGroup(2, 1, 80));
    }

    [Fact]
    public void OversizedChainHasOneFreshHeadDecisionAndThenOrdinaryFlow()
    {
        DocumentKeepWithNextPlanner.Place(240, 20, 180, 180).Should().Be(DocumentKeepPlacement.OversizedHeadOnFreshPage);
        DocumentKeepWithNextPlanner.Place(240, 0, 180, 180).Should().Be(DocumentKeepPlacement.Stay);
    }

    [Fact]
    public void CurrentAndFreshCapacitiesRemainDistinct()
    {
        DocumentKeepWithNextPlanner.Place(80, 130, 200, 200).Should().Be(DocumentKeepPlacement.NextPage);
        DocumentKeepWithNextPlanner.Place(80, 130, 240, 240).Should().Be(DocumentKeepPlacement.Stay);
    }
}
