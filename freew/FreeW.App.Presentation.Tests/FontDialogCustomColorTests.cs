using System.Globalization;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class FontDialogCustomColorTests
{
    [Fact]
    public void EachSessionAddsOnlyItsOwnCustomSeedWithoutMutatingThePresetPalette()
    {
        var preset = FontDialogPlanner.ColorChoices.ToArray();
        var first = FontDialogPlanner.CreateSession(RunFormatting.Default with { ColorHex = "#602b80" }, CultureInfo.InvariantCulture);
        var second = FontDialogPlanner.CreateSession(RunFormatting.Default with { ColorHex = "#123456" }, CultureInfo.InvariantCulture);
        first.ColorChoices.Take(preset.Length).Should().Equal(preset);
        first.ColorChoices.Should().HaveCount(preset.Length + 1);
        first.ColorChoices[first.InitialState.ColorIndex].Hex.Should().Be("#602b80");
        first.ColorChoices[first.InitialState.ColorIndex].Label.Should().Contain("#602b80");
        second.ColorChoices[second.InitialState.ColorIndex].Hex.Should().Be("#123456");
        second.ColorChoices.Should().NotContain(choice => choice.Hex == "#602b80");
        FontDialogPlanner.ColorChoices.Should().Equal(preset);
    }

    [Fact]
    public void UnchangedCustomColorAndIndependentAdvancedChangeKeepTheExactRawSeed()
    {
        var raw = RunFormatting.Default with
        { ColorHex = "#602b80", NoProof = true, TextEffects = new RunTextEffects { Glow = "raw effect" } };
        var session = FontDialogPlanner.CreateSession(raw, CultureInfo.InvariantCulture);
        var unchanged = session.PlanAcceptance(session.InitialState).Result!;
        unchanged.Formatting.Should().Be(raw); session.BuildApplyPlan(unchanged).Commands.Should().BeEmpty();
        var advanced = session.PlanAcceptance(session.InitialState with { CharacterSpacingText = "2" }).Result!;
        advanced.Formatting.ColorHex.Should().Be(raw.ColorHex);
        advanced.Formatting.TextEffects.Should().BeSameAs(raw.TextEffects); advanced.Formatting.NoProof.Should().BeTrue();
        session.BuildApplyPlan(advanced).Commands.Should().ContainSingle().Which
            .Should().BeOfType<FontDialogApplyCommand.ApplyAdvanced>();
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(3, "#FF0000")]
    public void ExplicitAutomaticOrPresetChoiceReplacesTheCustomColor(int index, string? expected)
    {
        var session = FontDialogPlanner.CreateSession(RunFormatting.Default with { ColorHex = "#602B80" }, CultureInfo.InvariantCulture);
        var result = session.PlanAcceptance(session.InitialState with { ColorIndex = index }).Result!;
        result.Formatting.ColorHex.Should().Be(expected);
        session.BuildApplyPlan(result).Commands.OfType<FontDialogApplyCommand.SetColor>().Single().ColorHex.Should().Be(expected);
    }

    [Fact]
    public void ExistingPresetSpellingIsPreservedUntilAnotherColorIsExplicitlyChosen()
    {
        var raw = RunFormatting.Default with { ColorHex = "#ff0000" };
        var session = FontDialogPlanner.CreateSession(raw, CultureInfo.InvariantCulture);
        session.InitialState.ColorIndex.Should().Be(3);
        session.ColorChoices.Should().HaveCount(FontDialogPlanner.ColorChoices.Count);
        var unchanged = session.PlanAcceptance(session.InitialState).Result!;
        unchanged.Formatting.Should().Be(raw); session.BuildApplyPlan(unchanged).Commands.Should().BeEmpty();
        var automatic = session.PlanAcceptance(session.InitialState with { ColorIndex = 0 }).Result!;
        automatic.Formatting.ColorHex.Should().BeNull();
    }
}
