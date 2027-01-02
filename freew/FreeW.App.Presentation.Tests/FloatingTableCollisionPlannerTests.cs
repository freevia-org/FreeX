using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class FloatingTableCollisionPlannerTests
{
    [Fact]
    public void PlacementSessionOnlyMovesEligibleTablesWithinThePage()
    {
        var surface = DocumentViewLayoutPlanner.BuildSurfacePlan(
            new PageSettings(), DocumentViewLayoutKind.PrintLayout, availableWidthDip: 816);
        var position = new DocumentTableFloatingPositionPlan(
            TableHorizontalAnchor.Page, TableVerticalAnchor.Page, 0, 0, null, null,
            null, null, null, null, false);
        var session = new FloatingTablePlacementSession();
        var nominal = new DocumentFloatingObjectPlacementPlan(20, surface.PageTopDip(0) + 10, 0);

        session.Place(surface, nominal, 50, 30, position).Should().Be(nominal);
        session.Place(surface, nominal, 50, 30, position).YDip.Should().Be(nominal.YDip + 30);
        session.Place(surface, nominal, 50, 30, position with { VerticalAnchor = TableVerticalAnchor.Text })
            .Should().Be(nominal);
        var otherPage = nominal with { AnchorPageIndex = 1, YDip = surface.PageTopDip(1) + 10 };
        session.Place(surface, otherPage, 50, 30, position).Should().Be(otherPage);
        var tooTall = nominal with { YDip = surface.PageTopDip(0) + surface.PageHeightDip - 1 };
        session.Place(surface, tooTall, 50, 30, position).Should().Be(tooTall);
    }

    [Fact]
    public void PlacementSessionUsesSpaceAboveWhenDownwardMoveWouldCrossPageBottom()
    {
        var surface = DocumentViewLayoutPlanner.BuildSurfacePlan(
            new PageSettings(), DocumentViewLayoutKind.PrintLayout, availableWidthDip: 816);
        var position = new DocumentTableFloatingPositionPlan(
            TableHorizontalAnchor.Page, TableVerticalAnchor.Page, 0, 0, null, null,
            null, null, null, null, false);
        var session = new FloatingTablePlacementSession();
        var nominal = new DocumentFloatingObjectPlacementPlan(
            20, surface.PageTopDip(0) + surface.PageHeightDip - 30, 0);

        session.Place(surface, nominal, 50, 25, position).Should().Be(nominal);
        session.Place(surface, nominal, 50, 25, position).YDip.Should().Be(nominal.YDip - 25);
        session.Place(surface, nominal, 50, 25, position).YDip.Should().Be(nominal.YDip - 50);
    }

    [Fact]
    public void AllowsOverlapWhenBothSettingsPermitIt()
    {
        FloatingTableCollisionItem[] tables =
        [
            new(0, new(0, 0, 10, 10)),
            new(0, new(2, 2, 10, 10), true)
        ];

        FloatingTableCollisionPlanner.Resolve(tables).Should().Equal(tables);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(null, false)]
    [InlineData(false, null)]
    public void MovesLaterTableWhenEitherDisallowsOverlap(bool? first, bool? second)
    {
        FloatingTableCollisionItem[] tables =
        [
            new(0, new(0, 0, 10, 10), first),
            new(0, new(2, 3, 5, 6), second)
        ];

        var result = FloatingTableCollisionPlanner.Resolve(tables);

        result[0].Should().Be(tables[0]);
        result[1].Should().Be(new FloatingTableCollisionItem(0, new(2, 10, 5, 6), second));
        tables[1].Rect.YDip.Should().Be(3);
    }

    [Fact]
    public void ResolvesNewCollisionsAfterMovingPastAnEarlierTable()
    {
        FloatingTableCollisionItem[] tables =
        [
            new(0, new(0, 12, 10, 10), true),
            new(0, new(0, 0, 10, 10), true),
            new(0, new(1, 5, 5, 5), false)
        ];

        var result = FloatingTableCollisionPlanner.Resolve(tables);

        result[2].Rect.Should().Be(new DocumentFloatRect(1, 22, 5, 5));
        result.Select(t => t.Rect.YDip).Should().Equal(12, 0, 22);
    }

    [Fact]
    public void TouchingEdgesAndDifferentPagesDoNotCollide()
    {
        FloatingTableCollisionItem[] tables =
        [
            new(0, new(0, 0, 10, 10), false),
            new(0, new(10, 0, 5, 5), false),
            new(0, new(0, 10, 5, 5), false),
            new(1, new(0, 0, 10, 10), false)
        ];

        FloatingTableCollisionPlanner.Resolve(tables).Should().Equal(tables);
    }

    [Fact]
    public void RejectsInvalidInputAndUnrepresentableDisplacement()
    {
        Action nullList = () => FloatingTableCollisionPlanner.Resolve(null!);
        nullList.Should().Throw<ArgumentNullException>();
        Action nullTable = () => FloatingTableCollisionPlanner.Resolve([null!]);
        nullTable.Should().Throw<ArgumentException>();

        FloatingTableCollisionItem[] invalid =
        [
            new(-1, new(0, 0, 1, 1)),
            new(0, null!),
            new(0, new(double.NaN, 0, 1, 1)),
            new(0, new(0, double.PositiveInfinity, 1, 1)),
            new(0, new(0, 0, 0, 1)),
            new(0, new(0, 0, 1, -1)),
            new(0, new(0, 0, 1, double.NaN)),
            new(0, new(double.MaxValue, 0, double.MaxValue, 1))
        ];
        foreach (var table in invalid)
        {
            Action resolve = () => FloatingTableCollisionPlanner.Resolve([table]);
            resolve.Should().Throw<ArgumentOutOfRangeException>();
        }

        var max = double.MaxValue;
        Action overflow = () => FloatingTableCollisionPlanner.Resolve(
        [
            new(0, new(0, max / 2, 1, max / 3), false),
            new(0, new(0, max / 2, 1, max / 4))
        ]);
        overflow.Should().Throw<InvalidOperationException>();
    }
}
