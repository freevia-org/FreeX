using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class BorderDrawEdgeHitTests
{
    [Theory]
    [InlineData(30, 1, BorderEdge.Top)]
    [InlineData(30, 19, BorderEdge.Bottom)]
    [InlineData(2, 10, BorderEdge.Left)]
    [InlineData(61, 10, BorderEdge.Right)]
    public void TryHitEdge_NearGridline_ReturnsThatEdge(double x, double y, BorderEdge expected)
    {
        BorderDrawPlanner.TryHitEdge(x, y, 64, 20, out var edge).Should().BeTrue();
        edge.Should().Be(expected);
    }

    [Fact]
    public void TryHitEdge_CellInterior_HitsNothing()
    {
        BorderDrawPlanner.TryHitEdge(32, 10, 64, 20, out _).Should().BeFalse();
    }

    [Fact]
    public void TryHitEdge_Corner_PicksNearestEdge()
    {
        BorderDrawPlanner.TryHitEdge(1, 3, 64, 20, out var edge).Should().BeTrue();
        edge.Should().Be(BorderEdge.Left);
    }

    [Fact]
    public void TryHitEdge_TinyCell_KeepsACentreZone()
    {
        // 8 px tall: tolerance shrinks to 2 px, so the middle row still means "the whole cell".
        BorderDrawPlanner.TryHitEdge(30, 4, 64, 8, out _).Should().BeFalse();
        BorderDrawPlanner.TryHitEdge(30, 1, 64, 8, out var edge).Should().BeTrue();
        edge.Should().Be(BorderEdge.Top);
    }

    private static readonly SheetId Sheet = SheetId.New();

    private static GridRange Range(uint r1, uint c1, uint r2, uint c2) =>
        new(new CellAddress(Sheet, r1, c1), new CellAddress(Sheet, r2, c2));

    [Fact]
    public void IsStrokeAlongEdge_ClickOnGridline()
    {
        BorderDrawPlanner.IsStrokeAlongEdge(Range(2, 2, 2, 2), new CellAddress(Sheet, 2, 2), BorderEdge.Bottom)
            .Should().BeTrue();
    }

    [Fact]
    public void IsStrokeAlongEdge_DragAlongRowDrawsHorizontalLine()
    {
        BorderDrawPlanner.IsStrokeAlongEdge(Range(2, 2, 2, 6), new CellAddress(Sheet, 2, 2), BorderEdge.Top)
            .Should().BeTrue();
        BorderDrawPlanner.IsStrokeAlongEdge(Range(2, 2, 2, 6), new CellAddress(Sheet, 2, 2), BorderEdge.Left)
            .Should().BeFalse("a vertical gridline can't run along a row");
    }

    [Fact]
    public void IsStrokeAlongEdge_DiagonalDragBoxesTheRange()
    {
        BorderDrawPlanner.IsStrokeAlongEdge(Range(2, 2, 4, 4), new CellAddress(Sheet, 2, 2), BorderEdge.Top)
            .Should().BeFalse();
    }

    [Fact]
    public void PlanEdgeLine_WritesLineAndNeighbourRow()
    {
        var plans = BorderDrawPlanner.PlanEdgeLine(
            Range(3, 2, 3, 5), BorderEdge.Top, BorderDrawMode.Draw, BorderStyle.Thick, CellColor.Black);

        plans.Should().HaveCount(2);
        plans[0].Range.Should().Be(Range(3, 2, 3, 5));
        plans[0].Diff.BorderTop.Should().Be(new CellBorder(BorderStyle.Thick, CellColor.Black));
        plans[1].Range.Should().Be(Range(2, 2, 2, 5));
        plans[1].Diff.BorderBottom.Should().Be(new CellBorder(BorderStyle.Thick, CellColor.Black));
    }
}
