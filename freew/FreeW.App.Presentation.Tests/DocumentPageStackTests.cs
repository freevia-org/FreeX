using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentPageStackTests
{
    [Fact]
    public void PageCoordinatesFollowPhysicalHeightsAndGaps()
    {
        var stack = new DocumentPageStack(600, 800, 20);
        stack.SetPageSize(0, 800, 600);
        stack.SetPageSize(1, 600, 800);
        stack.SetPageSize(2, 500, 700);

        stack.Top(0).Should().Be(0);
        stack.Top(1).Should().Be(620);
        stack.Top(2).Should().Be(1440);
        stack.PageAt(619).Should().Be(0);
        stack.PageAt(620).Should().Be(1);
        stack.PageAt(1439).Should().Be(1);
        stack.PageAt(1440).Should().Be(2);
        stack.Size(2).Should().Be((500, 700));
        stack.SetPageSize(0, 600, 800);
        stack.Top(2).Should().Be(1640);
        stack.PageAt(1640).Should().Be(2);
        stack.Reset();
        stack.Top(1).Should().Be(820);
        stack.PageAt(820).Should().Be(1);
    }

    [Fact]
    public void UnassignedPagesInheritThePreviousSize()
    {
        var stack = new DocumentPageStack(600, 800, 20);
        stack.SetPageSize(0, 800, 600);
        stack.SetPageSize(2, 600, 800);
        stack.Size(1).Should().Be((800, 600));
        stack.Top(2).Should().Be(1240);
        stack.Top(3).Should().Be(2060);
    }
}
