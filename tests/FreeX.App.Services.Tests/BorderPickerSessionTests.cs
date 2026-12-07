using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class BorderPickerSessionTests
{
    private static readonly CellColor Accent = new(68, 114, 196);

    [Fact]
    public void DefaultsMatchBothRendererPickerDefaults()
    {
        var session = new BorderPickerSession();

        session.Style.Should().Be(BorderStyle.Thin);
        session.Color.Should().Be(CellColor.Black);
        session.DrawMode.Should().Be(BorderDrawMode.None);
        session.IsDrawModeActive.Should().BeFalse();
    }

    [Fact]
    public void DrawPlanCapturesCurrentPickerStateAndKeepsModeOn()
    {
        var session = new BorderPickerSession();
        session.SetStyle(BorderStyle.Double);
        session.SetColor(Accent);
        session.BeginDrawMode(BorderDrawMode.DrawGrid);

        var hasPlan = session.TryGetDrawPlan(out var plan);

        hasPlan.Should().BeTrue();
        plan.Should().Be(new BorderDrawExecutionPlan(
            BorderDrawMode.DrawGrid,
            BorderStyle.Double,
            Accent));
        session.IsDrawModeActive.Should().BeTrue("Excel keeps the pencil on until Esc or the command is clicked again");
        session.Style.Should().Be(BorderStyle.Double);
        session.Color.Should().Be(Accent);
    }

    [Fact]
    public void CancelEndsDrawModeWithoutResettingPickerChoices()
    {
        var session = new BorderPickerSession();
        session.SetStyle(BorderStyle.Dashed);
        session.SetColor(Accent);
        session.BeginDrawMode(BorderDrawMode.Erase);

        session.CancelDrawMode();

        session.TryGetDrawPlan(out _).Should().BeFalse();
        session.Style.Should().Be(BorderStyle.Dashed);
        session.Color.Should().Be(Accent);
    }

    [Fact]
    public void BeginRejectsInactiveMode()
    {
        var session = new BorderPickerSession();

        var act = () => session.BeginDrawMode(BorderDrawMode.None);

        act.Should().Throw<ArgumentException>()
            .WithParameterName("mode");
    }

    [Fact]
    public void PickingLineStyleOrColorTurnsOnDrawBorder()
    {
        var session = new BorderPickerSession();

        session.SetColor(Accent);

        session.DrawMode.Should().Be(BorderDrawMode.Draw);
    }

    [Fact]
    public void PickingLineStyleKeepsAnActiveGridOrEraseMode()
    {
        var session = new BorderPickerSession();
        session.BeginDrawMode(BorderDrawMode.DrawGrid);

        session.SetStyle(BorderStyle.Thick);

        session.DrawMode.Should().Be(BorderDrawMode.DrawGrid);
    }

    [Fact]
    public void ToggleTurnsSameModeOffAndSwitchesBetweenModes()
    {
        var session = new BorderPickerSession();

        session.ToggleDrawMode(BorderDrawMode.Draw).Should().BeTrue();
        session.ToggleDrawMode(BorderDrawMode.Erase).Should().BeTrue();
        session.DrawMode.Should().Be(BorderDrawMode.Erase);
        session.ToggleDrawMode(BorderDrawMode.Erase).Should().BeFalse();
        session.IsDrawModeActive.Should().BeFalse();
    }
}
