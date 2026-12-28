using FreeP.App.Compositor;

namespace FreeP.App.Compositor.Tests;

public sealed class DistributeToSlideTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DistributionAnchorsOuterEdgesAndRestoresGroupDescendants(bool horizontal)
    {
        var p = Presentation.CreateEmpty();
        p.SlideSizeCxEmu = 1000;
        p.SlideSizeCyEmu = 1000;
        var shapes = p.Slides[0].Shapes;
        shapes.Clear();
        var group = new SlideShape { Id = 1, Kind = SlideShapeKind.Group, OffsetXEmu = 100, OffsetYEmu = 100, ExtentCxEmu = 100, ExtentCyEmu = 100 };
        var child = new SlideShape { Id = 4, OffsetXEmu = 120, OffsetYEmu = 120 };
        group.Children.Add(child);
        shapes.Add(group);
        shapes.Add(new SlideShape { Id = 2, OffsetXEmu = 250, OffsetYEmu = 250, ExtentCxEmu = 200, ExtentCyEmu = 200 });
        shapes.Add(new SlideShape { Id = 3, OffsetXEmu = 500, OffsetYEmu = 500, ExtentCxEmu = 100, ExtentCyEmu = 100 });
        var session = new EditingSession(p, new PresentationCommandBus(p));
        session.SelectSlide(0);
        session.Select(1);
        session.Select(2, addToSelection: true);
        session.Select(3, addToSelection: true);
        if (horizontal) session.DistributeHorizontallyToSlide();
        else session.DistributeVerticallyToSlide();

        long Position(SlideShape s) => horizontal ? s.OffsetXEmu : s.OffsetYEmu;
        Position(group).Should().Be(0);
        Position(shapes[1]).Should().Be(400);
        Position(shapes[2]).Should().Be(900);
        Position(child).Should().Be(20);
        session.Undo();
        Position(group).Should().Be(100);
        Position(shapes[1]).Should().Be(250);
        Position(shapes[2]).Should().Be(500);
        Position(child).Should().Be(120);
    }

    [Fact]
    public void TwoShapesCanDistributeToSlideButNotWithinSelection()
    {
        var p = Presentation.CreateEmpty();
        var shapes = p.Slides[0].Shapes;
        shapes.Clear();
        shapes.Add(new SlideShape { Id = 1, OffsetXEmu = 100, ExtentCxEmu = 100 });
        shapes.Add(new SlideShape { Id = 2, OffsetXEmu = 200, ExtentCxEmu = 100 });
        var bus = new PresentationCommandBus(p);
        bus.Execute(new DistributeShapesCommand(0, new uint[] { 1, 2 }, DistributeKind.Horizontal));
        shapes[0].OffsetXEmu.Should().Be(100);
        bus.Execute(new DistributeShapesCommand(0, new uint[] { 1, 2 }, DistributeKind.Horizontal, true));
        shapes[0].OffsetXEmu.Should().Be(0);
        shapes[1].OffsetXEmu.Should().Be(p.SlideSizeCxEmu - 100);
    }
}
