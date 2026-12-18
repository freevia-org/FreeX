using FreeX.App.Presentation.Dialogs;

namespace FreeX.App.Presentation.Tests;

public sealed class DataValidationInputMessageLayoutPlannerTests
{
    [Theory]
    [InlineData(50, 40, 60, 800, 500, 50, 62)]
    [InlineData(760, 420, 440, 800, 500, 640, 298)]
    [InlineData(20, 50, 70, 200, 100, 20, 0)]
    [InlineData(90, 20, 40, 100, 200, 0, 42)]
    [InlineData(20, 100, 120, 400, 242, 20, 122)]
    public void Position_FollowsCellAndFlipsAboveItsTopWhenNeeded(
        double left, double top, double bottom, double width, double height,
        double expectedLeft, double expectedTop)
    {
        Assert.Equal((expectedLeft, expectedTop),
            DataValidationInputMessageLayoutPlanner.Position(left, top, bottom, width, height));
    }
}
