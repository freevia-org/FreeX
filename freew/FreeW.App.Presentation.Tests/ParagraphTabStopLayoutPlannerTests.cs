using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class ParagraphTabStopLayoutPlannerTests
{
    [Fact]
    public void BarStops_PaintWithoutAdvancingAndRespectClearOverrides()
    {
        TabStop[] stops =
        [
            new(36, TabStopAlignment.Bar),
            new(72, TabStopAlignment.Bar),
            new(72, IsClear: true),
            new(108, TabStopAlignment.Right)
        ];

        ParagraphTabStopLayoutPlanner.BarPositionsDip(stops, DipPerPoint)
            .Should().Equal(48);
        var next = ParagraphTabStopLayoutPlanner.ResolveNextStop(0, stops, 36, DipPerPoint);
        next.Alignment.Should().Be(TabStopAlignment.Right);
        next.StopPositionDip.Should().Be(144);
        ParagraphTabStopLayoutPlanner.ResolveNextStop(0, [stops[0]], 36, DipPerPoint)
            .Should().Be(new ParagraphTabStopResolution(48, TabStopAlignment.Left, TabLeader.None, false));
    }
    private const double DipPerPoint = 96.0 / 72.0;

    [Theory]
    [InlineData("123.45", 3, 97)]
    [InlineData("7,8", 1, 99)]
    [InlineData("123", null, 97)]
    [InlineData("1,234.56 kg.", 5, 95)]
    [InlineData("1.234,56 EUR", 5, 95)]
    [InlineData(".5", 0, 100)]
    [InlineData("123 kg.", null, 93)]
    [InlineData("123.", 3, 97)]
    [InlineData("123,", 3, 97)]
    [InlineData("123.45.", 3, 97)]
    public void DecimalPlacement_UsesMeasuredPrefixOrRightEdge(string text, int? separator, double expectedStart)
    {
        var segment = ParagraphTabStopLayoutPlanner.MeasureFollowingSegment(
            0, text.Length, i => text[i], _ => 1);
        segment.DecimalOffsetDip.Should().Be(separator is { } index ? (double?)index : null);
        ParagraphTabStopLayoutPlanner.AlignedSegmentStart(
            100, TabStopAlignment.Decimal, segment.WidthDip, segment.DecimalOffsetDip)
            .Should().Be(expectedStart);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData(",")]
    [InlineData("abc.")]
    [InlineData("ordinary prose,")]
    public void DecimalPlacement_WithoutDigitsUsesRightEdge(string text)
    {
        ParagraphTabStopLayoutPlanner.FindDecimalSeparator(text).Should().Be(-1);
        var segment = ParagraphTabStopLayoutPlanner.MeasureFollowingSegment(
            0, text.Length, i => text[i], _ => 2);
        segment.DecimalOffsetDip.Should().BeNull();
        ParagraphTabStopLayoutPlanner.AlignedSegmentStart(
            100, TabStopAlignment.Decimal, segment.WidthDip, segment.DecimalOffsetDip)
            .Should().Be(100 - text.Length * 2);
    }

    [Fact]
    public void FollowingSegment_ScansPastVisualWrapAndStopsAtNextTab()
    {
        const string text = "12.34\tother";
        double[] advances = [5, 6, 2, 7, 8, 0, 9, 9, 9, 9, 9];
        var segment = ParagraphTabStopLayoutPlanner.MeasureFollowingSegment(
            0, text.Length, i => text[i], i => advances[i]);

        segment.EndIndex.Should().Be(5);
        segment.WidthDip.Should().Be(28);
        segment.DecimalOffsetDip.Should().Be(11);
    }

    [Fact]
    public void DecimalPlacement_UsesMeasuredAdvancesAcrossFormattingBoundaries()
    {
        const string text = "1,234.56 kg.\tother";
        var segment = ParagraphTabStopLayoutPlanner.MeasureFollowingSegment(
            0, text.Length, i => text[i], i => i < 2 ? 3 : 7);

        segment.DecimalOffsetDip.Should().Be(27);
        segment.EndIndex.Should().Be(12);
    }

    [Fact]
    public void ConstrainToLine_ClampsOnlyWhenFollowingTextCanFit()
    {
        var plan = ParagraphTabStopLayoutPlanner.BuildPlacementPlan(
            10, 20, [new TabStop(100, TabStopAlignment.Right)], 36, 1);
        ParagraphTabStopLayoutPlanner.ConstrainToLine(plan, 10, 20, 90)
            .SegmentStartDip.Should().Be(70);
        ParagraphTabStopLayoutPlanner.ConstrainToLine(plan, 10, 100, 90)
            .Should().Be(plan);
    }

    [Fact]
    public void ConstrainToLine_LeftStopDoesNotMoveWhenTextOverflows()
    {
        var plan = ParagraphTabStopLayoutPlanner.BuildPlacementPlan(
            10, 60, [new TabStop(50)], 36, 1);
        ParagraphTabStopLayoutPlanner.ConstrainToLine(plan, 10, 60, 90)
            .Should().Be(plan);
    }

    [Theory]
    [InlineData('\u000c')]
    [InlineData('\u000b')]
    public void FollowingSegment_StopsBeforeExplicitFlowBreak(char flowBreak)
    {
        var text = "12" + flowBreak + ".345";
        var segment = ParagraphTabStopLayoutPlanner.MeasureFollowingSegment(
            0, text.Length, i => text[i], _ => 5, i => text[i] == flowBreak);
        segment.EndIndex.Should().Be(2);
        segment.WidthDip.Should().Be(10);
        segment.DecimalOffsetDip.Should().BeNull();
    }

    [Fact]
    public void ResolveNextStop_UsesExplicitWordMarginRelativeStop()
    {
        var plan = ParagraphTabStopLayoutPlanner.BuildPlacementPlan(
            penPositionDip: 48,
            followingSegmentWidthDip: 30,
            tabStops: [new TabStop(144, TabStopAlignment.Left, TabLeader.Dots)],
            defaultTabStopPt: 36,
            dipPerPoint: DipPerPoint);

        plan.IsExplicit.Should().BeTrue();
        plan.StopPositionDip.Should().BeApproximately(192, 0.01);
        plan.SegmentStartDip.Should().BeApproximately(192, 0.01);
        plan.AdvanceDip.Should().BeApproximately(144, 0.01);
        plan.Leader.Should().Be(TabLeader.Dots);
        plan.HasLeader.Should().BeTrue();
    }

    [Fact]
    public void BuildPlacementPlan_RightAndCenterStopsUseFollowingSegmentWidth()
    {
        var right = ParagraphTabStopLayoutPlanner.BuildPlacementPlan(
            penPositionDip: 40,
            followingSegmentWidthDip: 60,
            tabStops: [new TabStop(144, TabStopAlignment.Right, TabLeader.Dashes)],
            defaultTabStopPt: 36,
            dipPerPoint: DipPerPoint);
        var center = ParagraphTabStopLayoutPlanner.BuildPlacementPlan(
            penPositionDip: 40,
            followingSegmentWidthDip: 60,
            tabStops: [new TabStop(144, TabStopAlignment.Center)],
            defaultTabStopPt: 36,
            dipPerPoint: DipPerPoint);

        right.SegmentStartDip.Should().BeApproximately(132, 0.01);
        right.AdvanceDip.Should().BeApproximately(92, 0.01);
        right.Leader.Should().Be(TabLeader.Dashes);

        center.SegmentStartDip.Should().BeApproximately(162, 0.01);
        center.AdvanceDip.Should().BeApproximately(122, 0.01);
    }

    [Fact]
    public void BuildPlacementPlan_DecimalStopAlignsDecimalOffsetInsteadOfRightEdge()
    {
        var plan = ParagraphTabStopLayoutPlanner.BuildPlacementPlan(
            penPositionDip: 40,
            followingSegmentWidthDip: 72,
            tabStops: [new TabStop(144, TabStopAlignment.Decimal, TabLeader.Dots)],
            defaultTabStopPt: 36,
            dipPerPoint: DipPerPoint,
            decimalAlignmentOffsetDip: 28);

        plan.Alignment.Should().Be(TabStopAlignment.Decimal);
        plan.StopPositionDip.Should().BeApproximately(192, 0.01);
        plan.SegmentStartDip.Should().BeApproximately(164, 0.01);
        plan.AdvanceDip.Should().BeApproximately(124, 0.01);
        plan.Leader.Should().Be(TabLeader.Dots);
    }

    [Fact]
    public void BuildPlacementPlan_DecimalStopWithoutSeparatorFallsBackToRightAlignedSegment()
    {
        var plan = ParagraphTabStopLayoutPlanner.BuildPlacementPlan(
            penPositionDip: 40,
            followingSegmentWidthDip: 72,
            tabStops: [new TabStop(144, TabStopAlignment.Decimal)],
            defaultTabStopPt: 36,
            dipPerPoint: DipPerPoint);

        plan.SegmentStartDip.Should().BeApproximately(120, 0.01);
        plan.AdvanceDip.Should().BeApproximately(80, 0.01);
    }

    [Fact]
    public void ResolveNextStop_FallsBackToNextDefaultInterval()
    {
        var plan = ParagraphTabStopLayoutPlanner.BuildPlacementPlan(
            penPositionDip: 51,
            followingSegmentWidthDip: 0,
            tabStops: [],
            defaultTabStopPt: 36,
            dipPerPoint: DipPerPoint);

        plan.IsExplicit.Should().BeFalse();
        plan.StopPositionDip.Should().BeApproximately(96, 0.01);
        plan.AdvanceDip.Should().BeApproximately(45, 0.01);
        plan.Leader.Should().Be(TabLeader.None);
    }

    [Fact]
    public void ResolveNextStop_ClearOperationRemovesSamePositionStop()
    {
        var plan = ParagraphTabStopLayoutPlanner.BuildPlacementPlan(
            penPositionDip: 0,
            followingSegmentWidthDip: 0,
            tabStops:
            [
                new TabStop(72, TabStopAlignment.Right, TabLeader.Dots),
                new TabStop(72, IsClear: true),
                new TabStop(144, TabStopAlignment.Center),
            ],
            defaultTabStopPt: 36,
            dipPerPoint: DipPerPoint);

        plan.IsExplicit.Should().BeTrue();
        plan.StopPositionDip.Should().BeApproximately(192, 0.01);
        plan.Alignment.Should().Be(TabStopAlignment.Center);
        plan.Leader.Should().Be(TabLeader.None);
    }

    [Fact]
    public void BuildPlacementPlan_ClampsBackwardAlignedSegmentsToForwardAdvance()
    {
        var plan = ParagraphTabStopLayoutPlanner.BuildPlacementPlan(
            penPositionDip: 180,
            followingSegmentWidthDip: 120,
            tabStops: [new TabStop(144, TabStopAlignment.Right, TabLeader.Underline)],
            defaultTabStopPt: 36,
            dipPerPoint: DipPerPoint);

        plan.SegmentStartDip.Should().BeApproximately(181, 0.01);
        plan.AdvanceDip.Should().BeApproximately(1, 0.01);
        plan.Leader.Should().Be(TabLeader.Underline);
    }
}
