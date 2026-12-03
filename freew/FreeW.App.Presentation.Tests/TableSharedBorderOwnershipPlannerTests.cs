using FluentAssertions;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Presentation.Tests;

public sealed class TableSharedBorderOwnershipPlannerTests
{
    [Theory]
    [InlineData(BorderLineStyle.Thick, 1, BorderLineStyle.Single, 1.5, true)]
    [InlineData(BorderLineStyle.Double, 1, BorderLineStyle.Thick, 1, true)]
    [InlineData(BorderLineStyle.Wave, .2, BorderLineStyle.Double, 1, true)]
    [InlineData(BorderLineStyle.Dotted, 100, BorderLineStyle.Single, .25, false)]
    [InlineData(BorderLineStyle.Dashed, 100, BorderLineStyle.Single, .25, false)]
    [InlineData(BorderLineStyle.Single, .01, BorderLineStyle.Dotted, .01, false)]
    public void UsesRawEighthPointWeightsBeforeVisualMinimumClamp(BorderLineStyle leftStyle, double leftWidth,
        BorderLineStyle rightStyle, double rightWidth, bool leftWins)
    {
        var result = Pair(Edge(leftStyle, leftWidth), Edge(rightStyle, rightWidth));
        AssertWinner(result, leftWins);
    }

    [Theory]
    [InlineData(BorderLineStyle.Single, 1, BorderLineStyle.Thick, .5)]
    [InlineData(BorderLineStyle.Single, 3, BorderLineStyle.Double, 1)]
    [InlineData(BorderLineStyle.Thick, 1.5, BorderLineStyle.Double, 1)]
    [InlineData(BorderLineStyle.Dotted, 20, BorderLineStyle.Dashed, 1)]
    [InlineData(BorderLineStyle.Single, 1, BorderLineStyle.Wave, .05)]
    public void EqualWeightsUseTheOfficeStyleListBeforeColor(BorderLineStyle leftStyle, double leftWidth,
        BorderLineStyle rightStyle, double rightWidth)
    {
        // White wins over black here because style precedence is decided before brightness.
        AssertWinner(Pair(Edge(leftStyle, leftWidth, "#FFFFFF"), Edge(rightStyle, rightWidth, "#000000")), true);
    }

    [Theory]
    [InlineData("#000000", "#000001", true)]
    [InlineData("#000001", "010000", false)]
    [InlineData("#000100", "#000002", false)]
    public void EqualStylesUseAllThreeBrightnessFormulasInOrder(string left, string right, bool leftWins)
        => AssertWinner(Pair(Edge(color: left), Edge(color: right)), leftWins);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void FunctionalTieUsesReadingOrderAndExplicitCompatibilityReversesIt(bool verticalStack, bool compatibility)
    {
        var beforeSide = verticalStack ? TableCellBorderVisualEdge.Bottom : TableCellBorderVisualEdge.Right;
        var afterSide = verticalStack ? TableCellBorderVisualEdge.Top : TableCellBorderVisualEdge.Left;
        var aboveOrLeft = new TableSharedBorderCell(99, 20, 40, 10, 10, Borders(beforeSide, Edge()), true);
        var belowOrRight = new TableSharedBorderCell(1, verticalStack ? 20 : 30,
            verticalStack ? 50 : 40, 10, 10, Borders(afterSide, Edge()), true);
        // Input order and IDs deliberately disagree with reading order.
        var result = TableSharedBorderOwnershipPlanner.Build([belowOrRight, aboveOrLeft], null, compatibility);
        result.Select(item => item.CellId).Should().Equal(1, 99);
        Positive(result, 99, beforeSide).Should().HaveCount(compatibility ? 0 : 1);
        Positive(result, 1, afterSide).Should().HaveCount(compatibility ? 1 : 0);
        Default(result, 99, beforeSide).Should().BeEmpty(); Default(result, 1, afterSide).Should().BeEmpty();
    }

    [Fact]
    public void PartialOverlapPreservesBothUncontestedTailsAndTheOriginalDashOrigin()
    {
        var result = TableSharedBorderOwnershipPlanner.Build([
            new(1, 50, 100, 10, 30, new CellBorders { Right = Edge(BorderLineStyle.Dashed) }, true),
            new(2, 60, 110, 10, 10, new CellBorders { Left = Edge(BorderLineStyle.Double) }, true)], null, false);
        Positive(result, 1, TableCellBorderVisualEdge.Right).Should().Equal(
            new TableSharedBorderInterval(TableCellBorderVisualEdge.Right, 0, 10),
            new TableSharedBorderInterval(TableCellBorderVisualEdge.Right, 20, 30));
        // Local20 retains distance along the original dashed edge; a caller must not restart at0.
        Default(result, 1, TableCellBorderVisualEdge.Right).Should().BeEmpty("an authored edge masks its own generic even on the retained positive tails");
        Positive(result, 2, TableCellBorderVisualEdge.Left).Should().Equal(new TableSharedBorderInterval(TableCellBorderVisualEdge.Left, 0, 10));
        Default(result, 2, TableCellBorderVisualEdge.Left).Should().BeEmpty();
    }

    [Fact]
    public void MergedLongEdgeCanHaveDifferentOwnersOnEachNeighborInterval()
    {
        var result = TableSharedBorderOwnershipPlanner.Build([
            new(1, 0, 0, 10, 30, new CellBorders { Right = Edge(BorderLineStyle.Double, 2) }, true),
            new(2, 10, 0, 10, 10, new CellBorders { Left = Edge() }, true),
            new(3, 10, 10, 10, 10, new CellBorders { Left = Edge(BorderLineStyle.Wave, 2) }, true),
            new(4, 10, 20, 10, 10, new CellBorders { Left = Edge(BorderLineStyle.Double, 2) }, true)], null, false);
        Positive(result, 1, TableCellBorderVisualEdge.Right).Should().Equal(
            new TableSharedBorderInterval(TableCellBorderVisualEdge.Right, 0, 10),
            new TableSharedBorderInterval(TableCellBorderVisualEdge.Right, 20, 30));
        Positive(result, 2, TableCellBorderVisualEdge.Left).Should().BeEmpty();
        Positive(result, 3, TableCellBorderVisualEdge.Left).Should().ContainSingle();
        Positive(result, 4, TableCellBorderVisualEdge.Left).Should().BeEmpty();
        foreach (var owner in result)
            Default(result, owner.CellId, owner.CellId == 1 ? TableCellBorderVisualEdge.Right : TableCellBorderVisualEdge.Left).Should().BeEmpty();
    }

    [Theory]
    [InlineData(1d)]
    [InlineData(1e-20)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NaN)]
    public void SeparateOrUnknownSpacingKeepsBothIndependentBorders(double spacing)
    {
        var result = Pair(Edge(), Edge(BorderLineStyle.Double), spacing);
        Positive(result, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
        Positive(result, 2, TableCellBorderVisualEdge.Left).Should().ContainSingle();
        Default(result, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
        Default(result, 2, TableCellBorderVisualEdge.Left).Should().ContainSingle();
    }

    [Fact]
    public void CompatibilityDoesNotCollapsePositiveCellSpacing()
    {
        var result = Pair(Edge(), Edge(BorderLineStyle.Double), 1e-20, compatibility: true);
        Positive(result, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
        Positive(result, 2, TableCellBorderVisualEdge.Left).Should().ContainSingle();
        Default(result, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
    }

    [Fact]
    public void FractionalMergedBoundaryCoincidesNumericallyWithoutSnappingItsGeometry()
    {
        var left = new TableSharedBorderCell(1, .1, 4, .2, 10, new CellBorders { Right = Edge() }, true);
        var right = new TableSharedBorderCell(2, .3, 4, .2, 10, new CellBorders { Left = Edge(BorderLineStyle.Double) }, true);
        (left.X + left.Width).Should().NotBe(right.X, "the fixture exercises real floating-point association");
        var result = TableSharedBorderOwnershipPlanner.Build([left, right], 0, false);
        AssertWinner(result, false);
        left.X.Should().Be(.1); left.Width.Should().Be(.2); right.X.Should().Be(.3);
    }

    [Fact]
    public void ClearlySeparatedBoundariesDoNotCompete()
    {
        var ulp = Math.BitIncrement(1d) - 1;
        var result = TableSharedBorderOwnershipPlanner.Build([
            new(1, .1, 0, .2, 10, new CellBorders { Right = Edge() }, true),
            new(2, .3 + 64 * ulp, 0, .2, 10, new CellBorders { Left = Edge(BorderLineStyle.Double) }, true)], null, false);
        Positive(result, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
        Positive(result, 2, TableCellBorderVisualEdge.Left).Should().ContainSingle();
    }

    [Fact]
    public void NumericGroupingUsesFixedRepresentativeRatherThanChainingNearEqualCoordinates()
    {
        var ulp = Math.BitIncrement(10d) - 10;
        var result = TableSharedBorderOwnershipPlanner.Build([
            new(1, 0, 0, 10, 10, new CellBorders { Right = Edge() }, true),
            new(2, 10 + 7 * ulp, 0, 10, 10, new CellBorders { Left = Edge(BorderLineStyle.Double) }, true),
            new(3, 10 + 14 * ulp, 0, 10, 10, new CellBorders { Left = Edge(BorderLineStyle.Wave) }, true)], null, false);
        Positive(result, 1, TableCellBorderVisualEdge.Right).Should().BeEmpty();
        Default(result, 3, TableCellBorderVisualEdge.Left).Should().BeEmpty("the unpaired authored edge masks only its own generic");
        Positive(result, 3, TableCellBorderVisualEdge.Left).Should().ContainSingle();
    }

    [Fact]
    public void UnresolvedColorBlocksOnlyTheNeededBrightnessTie()
    {
        var unresolved = Pair(Edge(color: "auto"), Edge(color: "#010203"));
        Positive(unresolved, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
        Positive(unresolved, 2, TableCellBorderVisualEdge.Left).Should().ContainSingle();
        Default(unresolved, 1, TableCellBorderVisualEdge.Right).Should().BeEmpty("unknown brightness does not undo authored-cell over generic-table precedence");
        AssertWinner(Pair(Edge(color: "auto"), Edge(BorderLineStyle.Double, color: "theme:accent1")), false);
        AssertWinner(Pair(Edge(color: "auto"), Edge(color: "theme:accent1"), compatibility: true), false);
    }

    [Fact]
    public void MissingOrSuppressedPositiveEdgeDoesNotInventACascade()
    {
        var missing = TableSharedBorderOwnershipPlanner.Build([
            new(1, 0, 0, 10, 10, new CellBorders { NoRight = true }, true),
            new(2, 10, 0, 10, 10, new CellBorders { Left = Edge() }, true)], null, false);
        Default(missing, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
        Positive(missing, 2, TableCellBorderVisualEdge.Left).Should().ContainSingle();
        var ambiguous = TableSharedBorderOwnershipPlanner.Build([
            new(1, 0, 0, 10, 10, new CellBorders { Right = Edge(), NoRight = true }, true),
            new(2, 10, 0, 10, 10, new CellBorders { Left = Edge(BorderLineStyle.Double) }, true)], null, false);
        Positive(ambiguous, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
        Default(ambiguous, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidRawWidthKeepsOriginalIntervalsWithoutChoosingAWinner(double width)
    {
        var result = Pair(Edge(width: width), Edge(BorderLineStyle.Double));
        Positive(result, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
        Positive(result, 2, TableCellBorderVisualEdge.Left).Should().ContainSingle();
        Default(result, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
    }

    [Fact]
    public void UnsupportedStyleKeepsItsOriginalIntervals()
    {
        var result = Pair(Edge((BorderLineStyle)999), Edge());
        Positive(result, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
        Positive(result, 2, TableCellBorderVisualEdge.Left).Should().ContainSingle();
    }

    [Fact]
    public void CornerOnlyContactAndAmbiguousSameSideOverlapAreNotResolved()
    {
        var corner = TableSharedBorderOwnershipPlanner.Build([
            new(1, 0, 0, 10, 10, new CellBorders { Right = Edge() }, true),
            new(2, 10, 10, 10, 10, new CellBorders { Left = Edge() }, true)], null, false);
        Positive(corner, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
        var overlapping = TableSharedBorderOwnershipPlanner.Build([
            new(1, 0, 0, 10, 10, new CellBorders { Right = Edge() }, true),
            new(2, 0, 0, 10, 10, new CellBorders { Right = Edge() }, true),
            new(3, 10, 0, 10, 10, new CellBorders { Left = Edge() }, true)], null, false);
        overlapping.SelectMany(owner => owner.PositiveEdges).Should().HaveCount(3);
    }

    [Fact]
    public void TinySingleCellDoesNotCompeteWithItsOwnOppositeEdge()
    {
        var height = Math.BitIncrement(1d) - 1;
        var result = TableSharedBorderOwnershipPlanner.Build([new(1, 0, 1, 1, height,
            new CellBorders { Top = Edge(), Bottom = Edge() }, true)], null, false);
        result[0].PositiveEdges.Should().HaveCount(2); result[0].DefaultEdges.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(double.NaN, 0, 10, 10)]
    [InlineData(0, double.PositiveInfinity, 10, 10)]
    [InlineData(0, 0, 0, 10)]
    [InlineData(0, 0, 10, -1)]
    [InlineData(double.MaxValue, 0, double.MaxValue, 10)]
    public void InvalidRectangleIsRejectedRatherThanProducingInvalidIntervals(double x, double y, double width, double height)
    {
        Action action = () => TableSharedBorderOwnershipPlanner.Build([new(1, x, y, width, height, null, false)], null, false);
        action.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void DuplicateIdsAreRejectedAndEmptyOwnersRemainInInputOrder()
    {
        Action duplicate = () => TableSharedBorderOwnershipPlanner.Build([
            new(1, 0, 0, 10, 10, null, false), new(1, 10, 0, 10, 10, null, false)], null, false);
        duplicate.Should().Throw<ArgumentException>();
        var result = TableSharedBorderOwnershipPlanner.Build([
            new(20, 0, 0, 10, 10, null, false), new(10, 10, 0, 10, 10, null, false)], null, false);
        result.Select(owner => owner.CellId).Should().Equal(20, 10);
        result.Should().OnlyContain(owner => owner.PositiveEdges.Count == 0 && owner.DefaultEdges.Count == 0);
    }

    [Fact]
    public void LargeRowResolvesOnlyItsAdjacentOpposedEdgesAndDoesNotMutateSourceBorders()
    {
        var edge = Edge(); var source = new CellBorders { Top = edge, Bottom = edge, Left = edge, Right = edge };
        var cells = Enumerable.Range(0, 4096).Select(i => new TableSharedBorderCell(i, i * 10, 0, 10, 10, source, true)).ToArray();
        var result = TableSharedBorderOwnershipPlanner.Build(cells, null, false);
        result.SelectMany(owner => owner.PositiveEdges).Should().HaveCount(3 * cells.Length + 1);
        result.SelectMany(owner => owner.DefaultEdges).Should().BeEmpty("all four sides of every cell are authored");
        cells.Should().OnlyContain(cell => ReferenceEquals(cell.Borders, source));
        source.Right.Should().BeSameAs(edge); source.NoRight.Should().BeFalse();
    }

    [Fact]
    public void OnePositiveOverridesBothItsOwnGenericAndTheOpposingGenericOnlyNeighbor()
    {
        var result = TableSharedBorderOwnershipPlanner.Build([
            new(1, 0, 0, 10, 10, new CellBorders { Right = Edge(width: .1) }, true),
            new(2, 10, 0, 10, 10, null, true)], null, false);
        Positive(result, 1, TableCellBorderVisualEdge.Right).Should().ContainSingle();
        Positive(result, 2, TableCellBorderVisualEdge.Left).Should().BeEmpty();
        Default(result, 1, TableCellBorderVisualEdge.Right).Should().BeEmpty();
        Default(result, 2, TableCellBorderVisualEdge.Left).Should().BeEmpty();
        result.Should().OnlyContain(owner => owner.DefaultEdges.Count == 3,
            "all unrelated generic perimeter edges remain intact");
    }

    [Fact]
    public void OuterPositiveMasksItsOwnWiderGenericWithoutAnyNeighbor()
    {
        var result = TableSharedBorderOwnershipPlanner.Build([
            new(1, 20, 40, 30, 10, new CellBorders { Top = Edge(BorderLineStyle.Dashed, .1) }, true)], 0, false);
        Positive(result, 1, TableCellBorderVisualEdge.Top).Should().Equal(new TableSharedBorderInterval(TableCellBorderVisualEdge.Top, 0, 30));
        Default(result, 1, TableCellBorderVisualEdge.Top).Should().BeEmpty();
        result[0].DefaultEdges.Select(edge => edge.Edge).Should().Equal(TableCellBorderVisualEdge.Bottom,
            TableCellBorderVisualEdge.Left, TableCellBorderVisualEdge.Right);
    }

    [Fact]
    public void ShortPositiveMasksOnlyItsOverlapOfALongerGenericNeighbor()
    {
        var result = TableSharedBorderOwnershipPlanner.Build([
            new(1, 50, 100, 10, 30, null, true),
            new(2, 60, 110, 10, 10, new CellBorders { Left = Edge() }, true)], null, false);
        Default(result, 1, TableCellBorderVisualEdge.Right).Should().Equal(
            new TableSharedBorderInterval(TableCellBorderVisualEdge.Right, 0, 10),
            new TableSharedBorderInterval(TableCellBorderVisualEdge.Right, 20, 30));
        Default(result, 2, TableCellBorderVisualEdge.Left).Should().BeEmpty();
        Positive(result, 2, TableCellBorderVisualEdge.Left).Should().Equal(new TableSharedBorderInterval(TableCellBorderVisualEdge.Left, 0, 10));
        Default(result, 1, TableCellBorderVisualEdge.Left).Should().ContainSingle();
    }

    [Fact]
    public void SuppressedOrUnknownOpposingAbsenceDoesNotBecomeAGenericCandidate()
    {
        var result = TableSharedBorderOwnershipPlanner.Build([
            new(1, 0, 0, 10, 10, new CellBorders { Right = Edge() }, true),
            new(2, 10, 0, 10, 10, new CellBorders { NoLeft = true }, true)], null, false);
        Default(result, 1, TableCellBorderVisualEdge.Right).Should().BeEmpty();
        Default(result, 2, TableCellBorderVisualEdge.Left).Should().ContainSingle("typed nil/none cascade is outside this contract");
        var noDefault = TableSharedBorderOwnershipPlanner.Build([
            new(1, 0, 0, 10, 10, new CellBorders { Right = Edge() }, true),
            new(2, 10, 0, 10, 10, null, false)], null, false);
        noDefault[1].DefaultEdges.Should().BeEmpty(); noDefault[1].PositiveEdges.Should().BeEmpty();
    }

    private static IReadOnlyList<TableSharedBorderOwnership> Pair(CellBorderEdge left, CellBorderEdge right,
        double? spacing = null, bool compatibility = false) => TableSharedBorderOwnershipPlanner.Build([
            new(1, 0, 0, 10, 10, new CellBorders { Right = left }, true),
            new(2, 10, 0, 10, 10, new CellBorders { Left = right }, true)], spacing, compatibility);

    private static CellBorderEdge Edge(BorderLineStyle style = BorderLineStyle.Single, double width = 1,
        string color = "#000000") => new(style, color, width);

    private static CellBorders Borders(TableCellBorderVisualEdge side, CellBorderEdge edge) => side switch
    {
        TableCellBorderVisualEdge.Top => new CellBorders { Top = edge }, TableCellBorderVisualEdge.Bottom => new CellBorders { Bottom = edge },
        TableCellBorderVisualEdge.Left => new CellBorders { Left = edge }, _ => new CellBorders { Right = edge },
    };

    private static TableSharedBorderInterval[] Positive(IReadOnlyList<TableSharedBorderOwnership> plan, int id,
        TableCellBorderVisualEdge side) => plan.Single(owner => owner.CellId == id).PositiveEdges.Where(edge => edge.Edge == side).ToArray();
    private static TableSharedBorderInterval[] Default(IReadOnlyList<TableSharedBorderOwnership> plan, int id,
        TableCellBorderVisualEdge side) => plan.Single(owner => owner.CellId == id).DefaultEdges.Where(edge => edge.Edge == side).ToArray();

    private static void AssertWinner(IReadOnlyList<TableSharedBorderOwnership> plan, bool leftWins)
    {
        Positive(plan, 1, TableCellBorderVisualEdge.Right).Should().HaveCount(leftWins ? 1 : 0);
        Positive(plan, 2, TableCellBorderVisualEdge.Left).Should().HaveCount(leftWins ? 0 : 1);
        Default(plan, 1, TableCellBorderVisualEdge.Right).Should().BeEmpty();
        Default(plan, 2, TableCellBorderVisualEdge.Left).Should().BeEmpty();
    }
}
