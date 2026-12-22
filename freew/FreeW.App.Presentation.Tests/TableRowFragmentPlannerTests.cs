using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class TableRowFragmentPlannerTests
{
    [Fact]
    public void Plan_ProtectsParagraphWidowsAndOrphans()
    {
        var cell = new TableRowFragmentCell([10, 10, 10, 10, 10], 0, 0,
            [new(0, 5, WidowControl: true, KeepLinesTogether: false)]);
        var plan = TableRowFragmentPlanner.Plan([cell], _ => 40);
        plan!.FragmentHeights.Should().Equal(30, 20);
        var disabled = cell with { Paragraphs = [new(0, 5, false, false)] };
        TableRowFragmentPlanner.Plan([disabled], _ => 40)!.FragmentHeights.Should().Equal(40, 10);
    }

    [Fact]
    public void Plan_MovesKeepLinesParagraphToNextPageButSplitsOversizedAtTop()
    {
        var cell = new TableRowFragmentCell([10, 10, 10], 0, 0,
            [new(0, 3, WidowControl: true, KeepLinesTogether: true)]);
        TableRowFragmentPlanner.Plan([cell], i => i == 0 ? 25 : 40)!.FragmentHeights.Should().Equal(0, 30);
        TableRowFragmentPlanner.Plan([cell], _ => 25, firstFragmentAtPageTop: true)!
            .FragmentHeights.Should().Equal(20, 10);
    }

    [Fact]
    public void PlaceWithinSegments_RespectsAlignmentAndSkipsUnusableTails()
    {
        TableRowFragmentPlanner.PlaceWithinSegments([20, 20, 20], [50, 60], 15)
            .Should().Equal(new TableRowItemPlacement[] { new(0, 15), new(1, 0), new(1, 20) });
        TableRowFragmentPlanner.PlaceWithinSegments([20, 20], [50, 60], 70)
            .Should().Equal(new TableRowItemPlacement[] { new(1, 20), new(1, 40) });
        TableRowFragmentPlanner.PlaceWithinSegments([70], [50, 60], 0).Should().BeNull();
    }

    [Fact]
    public void PlaceWithinSegments_MovesKeepLinesParagraphAndProtectsWidows()
    {
        TableRowFragmentPlanner.PlaceWithinSegments([10, 10, 10, 10], [25, 40], 10,
            [new(0, 4, WidowControl: true, KeepLinesTogether: true)])
            .Should().Equal(new TableRowItemPlacement[] { new(1, 0), new(1, 10), new(1, 20), new(1, 30) });

        TableRowFragmentPlanner.PlaceWithinSegments([10, 10, 10, 10, 10], [40, 30], 0,
            [new(0, 5, WidowControl: true, KeepLinesTogether: false)])
            .Should().Equal(new TableRowItemPlacement[] { new(0, 0), new(0, 10), new(0, 20), new(1, 0), new(1, 10) });
    }

    [Fact]
    public void PlaceWithinSegments_ReturnsNullWhenPolicyCannotFitFixedRegions()
    {
        TableRowFragmentPlanner.PlaceWithinSegments([10, 10, 10], [20, 10], 0,
            [new(0, 3, WidowControl: true, KeepLinesTogether: true)]).Should().BeNull();
        TableRowFragmentPlanner.PlaceWithinSegments([10], [20], 0,
            [new(0, 2, WidowControl: true, KeepLinesTogether: false)]).Should().BeNull();
    }

    [Fact]
    public void Plan_PacksCellsIndependentlyWithoutSplittingLines()
    {
        var plan = TableRowFragmentPlanner.Plan(
            [new([30, 30, 30, 30, 30], 5, 5), new([45, 45, 45], 2, 3)],
            _ => 75);

        plan.Should().NotBeNull();
        plan!.FragmentHeights.Should().Equal(70, 70, 50);
        plan.CellItems[0].Should().Equal(new TableRowItemPlacement[] { new(0, 5), new(0, 35), new(1, 5), new(1, 35), new(2, 5) });
        plan.CellItems[1].Should().Equal(new TableRowItemPlacement[] { new(0, 2), new(1, 2), new(2, 2) });
    }

    [Fact]
    public void Plan_UsesVariablePageCapacities()
    {
        var plan = TableRowFragmentPlanner.Plan([new([20, 20, 20, 20], 0, 0)], i => i == 0 ? 25 : 60);
        plan!.FragmentHeights.Should().Equal(20, 60);
        plan.CellItems[0].Should().Equal(new TableRowItemPlacement[] { new(0, 0), new(1, 0), new(1, 20), new(1, 40) });
    }

    [Fact]
    public void Plan_RejectsAnUnplaceableLineInsteadOfLosingContent()
    {
        TableRowFragmentPlanner.Plan([new([20, 100], 5, 5)], _ => 60).Should().BeNull();
        TableRowFragmentPlanner.Plan([new([double.NaN], 0, 0)], _ => 60).Should().BeNull();
    }
}
