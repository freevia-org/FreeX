using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class TimelineScrollPositionCommandTests
{
    [Fact]
    public void ScrollPositionCommand_ValidatesAndRestoresOriginalPosition()
    {
        var workbook = new Workbook("Timeline");
        workbook.AddSheet("Sheet1");
        var timeline = new TimelineModel { Name = "T" };
        workbook.Timelines.Add(timeline);
        var context = new TestCommandContext(workbook);
        var command = new SetTimelineScrollPositionCommand("T", "2024-04-01");

        new SetTimelineScrollPositionCommand("T", "invalid").Apply(context).Success.Should().BeFalse();
        timeline.ScrollPosition.Should().BeNull();
        command.Apply(context).Success.Should().BeTrue();
        timeline.ScrollPosition.Should().Be("2024-04-01");
        command.Apply(context).IsNoOp.Should().BeTrue();
        timeline.ScrollPosition.Should().Be("2024-04-01");
        command.Revert(context);
        timeline.ScrollPosition.Should().BeNull();
    }
}
