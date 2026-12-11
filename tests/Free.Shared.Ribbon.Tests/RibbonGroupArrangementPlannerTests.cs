namespace Free.Shared.Ribbon.Tests;

public sealed class RibbonGroupArrangementPlannerTests
{
    private static RibbonGroup BuildNumberGroup() =>
        new RibbonDefinitionBuilder()
            .Tab("home", "Home", "H", tab => tab
                .Group("number", "Number", "N", priority: 70, g => g
                    .Button("format", "Number Format")
                    .RowBreak()
                    .Button("percent", "Percent")
                    .Button("comma", "Comma")
                    .Separator()
                    .Button("more", "More Decimals")
                    .Button("fewer", "Fewer Decimals")
                    .Arrange(RibbonAdaptiveGroupState.SmallWithLabels,
                        ["format"],
                        ["percent", "comma"],
                        ["more", "fewer"])))
            .Build()
            .FindTab("home")!
            .FindGroup("number")!;

    [Fact]
    public void ControlsFor_ReflowsArrangedStateIntoRows()
    {
        var controls = RibbonGroupArrangementPlanner.ControlsFor(
            BuildNumberGroup(),
            RibbonAdaptiveGroupState.SmallWithLabels);

        controls.Select(control => control is RibbonRowBreak ? "|" : control.CommandId.Value)
            .Should().Equal("format", "|", "percent", "comma", "|", "more", "fewer");
    }

    [Fact]
    public void ControlsFor_KeepsAuthoredOrderForStatesWithoutAnArrangement()
    {
        var group = BuildNumberGroup();

        RibbonGroupArrangementPlanner.ControlsFor(group, RibbonAdaptiveGroupState.Full)
            .Should().BeSameAs(group.Controls);
        RibbonGroupArrangementPlanner.ControlsFor(group, RibbonAdaptiveGroupState.IconOnly)
            .Should().BeSameAs(group.Controls);
    }

    [Fact]
    public void ControlsFor_RejectsAnArrangementNamingAnUnknownCommand()
    {
        var group = BuildNumberGroup() with
        {
            Arrangements = [new RibbonGroupArrangement(RibbonAdaptiveGroupState.IconOnly, [["missing"]])]
        };

        var act = () => RibbonGroupArrangementPlanner.ControlsFor(group, RibbonAdaptiveGroupState.IconOnly);

        act.Should().Throw<InvalidOperationException>().WithMessage("*missing*");
    }
}
