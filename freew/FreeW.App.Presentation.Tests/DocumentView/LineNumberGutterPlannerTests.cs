using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests.DocumentView;

public sealed class LineNumberGutterPlannerTests
{
    [Theory]
    [InlineData(null, 92)]
    [InlineData(0, 100)]
    [InlineData(225, 85)]
    [InlineData(3000, 10)]
    public void Right_edge_respects_authored_distance_and_page_boundary(int? distance, double expected)
    {
        LineNumberGutterPlanner.RightEdgeDip(100, 10, distance).Should().Be(expected);
    }
}
