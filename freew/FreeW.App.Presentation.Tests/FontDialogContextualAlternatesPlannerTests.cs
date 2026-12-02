using System.Globalization;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class FontDialogContextualAlternatesPlannerTests
{
    private const string W14 = "http://schemas.microsoft.com/office/word/2010/wordml";

    [Theory]
    [InlineData(null)]
    [InlineData("true")]
    [InlineData("1")]
    [InlineData("missing-val")]
    [InlineData("false")]
    [InlineData("0")]
    [InlineData("unrecognized")]
    public void UnchangedAcceptancePreservesRawSlotAndOtherEffects(string? token)
    {
        var original = Formatting(token);
        var session = FontDialogPlanner.CreateSession(original, CultureInfo.InvariantCulture);

        var acceptance = session.PlanAcceptance(session.InitialState);

        acceptance.IsAccepted.Should().BeTrue();
        acceptance.Result!.Formatting.TextEffects.Should().BeSameAs(original.TextEffects);
        acceptance.Result.Formatting.TextEffects!.ContextualAlternates.Should()
            .Be(original.TextEffects!.ContextualAlternates);
        acceptance.Result.ContextualAlternatesIntent.Should()
            .Be(FontDialogContextualAlternatesIntent.Unchanged);
        acceptance.Result.AdvancedChanged.Should().BeFalse();
        session.BuildApplyPlan(acceptance.Result).Commands.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ExplicitIntentSurvivesEvenWhenItEqualsTheEffectiveSeed(bool seed, bool requested)
    {
        // A resolved true can come from an inherited style: explicit false must still be carried
        // to the adapter as a direct per-slot edit, not inferred from a flattened TextEffects copy.
        var original = Formatting(seed ? "true" : "false");
        var session = FontDialogPlanner.CreateSession(original, CultureInfo.InvariantCulture);
        var state = session.InitialState with
        {
            ContextualAlternatesIntent = FontDialogContextualAlternatesIntent.Set(requested),
        };

        var acceptance = session.PlanAcceptance(state);
        var plan = session.BuildApplyPlan(acceptance.Result!);

        acceptance.IsAccepted.Should().BeTrue();
        acceptance.Result!.ContextualAlternatesIntent.Enabled.Should().Be(requested);
        acceptance.Result.Formatting.TextEffects.Should().BeSameAs(original.TextEffects);
        acceptance.Result.AdvancedChanged.Should().BeFalse();
        plan.Commands.Should().ContainSingle().Which.Should()
            .Be(new FontDialogApplyCommand.SetContextualAlternates(requested));
    }

    [Theory]
    [InlineData(null, "false", false)]
    [InlineData("false", "0", false)]
    [InlineData("true", "1", true)]
    [InlineData("missing-val", "true", true)]
    [InlineData("true", "false", null)]
    [InlineData("true", null, null)]
    [InlineData("unrecognized", "false", false)]
    public void ResolvedSelectionAggregatesEffectiveOnOffAndMixed(
        string? first, string? second, bool? expected)
    {
        var current = Formatting("true");
        var selection = FontDialogPlanner.BuildSelectionState(current, [Formatting(first), Formatting(second)]);
        var session = FontDialogPlanner.CreateSession(selection, CultureInfo.InvariantCulture);

        selection.Run.Should().BeSameAs(current);
        selection.ContextualAlternates.Should().Be(expected);
        session.InitialState.ContextualAlternates.Should().Be(expected);
        session.InitialState.ContextualAlternatesIntent.Should()
            .Be(FontDialogContextualAlternatesIntent.Unchanged);
        session.BuildApplyPlan(session.PlanAcceptance(session.InitialState).Result!).Commands.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SingleResolvedSelectionUsesItsEffectiveValueRatherThanTheRepresentativeSeed(bool selected)
    {
        var current = Formatting(selected ? "false" : "true");

        var selection = FontDialogPlanner.BuildSelectionState(current, [Formatting(selected ? "true" : "false")]);

        selection.ContextualAlternates.Should().Be(selected);
        FontDialogPlanner.CreateSession(selection, CultureInfo.InvariantCulture)
            .InitialState.ContextualAlternates.Should().Be(selected);
    }

    [Fact]
    public void StyleInheritanceAndDirectFalseProduceMixedDisplayWithoutChangingAuthoredSlots()
    {
        var document = TextDocument.CreateEmpty();
        document.Styles["Alternates"] = new DocumentStyle
        {
            Id = "Alternates",
            Name = "Alternates",
            Run = Formatting("true"),
        };
        var inherited = Formatting(null);
        var directOff = Formatting("false");
        var paragraph = new Paragraph { StyleId = "Alternates" };
        paragraph.Runs.Add(new Run("a", inherited));
        paragraph.Runs.Add(new Run("b", directOff));
        var current = DocumentFormattingProbePlanner.Resolve(document, paragraph, 0).Run;

        var selection = DocumentSelectionFormattingPlanner.Build(
            document, current, [new DocumentFormattingTextRange(paragraph, 0, 2)]);
        var session = FontDialogPlanner.CreateSession(selection, CultureInfo.InvariantCulture);

        RunContextualAlternatesCodec.Read(current.TextEffects?.ContextualAlternates).Should().BeTrue();
        selection.ContextualAlternates.Should().BeNull();
        DocumentSelectionFormattingPlanner.Build(
            document, current, [new DocumentFormattingTextRange(paragraph, 0, 1)])
            .ContextualAlternates.Should().BeTrue();
        DocumentSelectionFormattingPlanner.Build(
            document, current, [new DocumentFormattingTextRange(paragraph, 1, 2)])
            .ContextualAlternates.Should().BeFalse();
        session.BuildApplyPlan(session.PlanAcceptance(session.InitialState).Result!).Commands.Should().BeEmpty();
        paragraph.Runs[0].Formatting.Should().BeSameAs(inherited);
        paragraph.Runs[0].Formatting.TextEffects!.ContextualAlternates.Should().BeNull();
        paragraph.Runs[1].Formatting.Should().BeSameAs(directOff);
    }

    [Fact]
    public void EmptySelectionAndLegacySessionUseCurrentEffectiveFormattingWithoutAnEdit()
    {
        var current = Formatting("true");

        var empty = FontDialogPlanner.BuildSelectionState(current, []);
        var legacy = FontDialogPlanner.CreateSession(current, CultureInfo.InvariantCulture);

        empty.ContextualAlternates.Should().BeTrue();
        legacy.InitialState.ContextualAlternates.Should().BeTrue();
        legacy.InitialState.ContextualAlternatesIntent.Should()
            .Be(default(FontDialogContextualAlternatesIntent));
        default(FontDialogContextualAlternatesIntent).Enabled.Should().BeNull();
        FontDialogContextualAlternatesIntent.Set(false).Should()
            .NotBe(FontDialogContextualAlternatesIntent.Unchanged);
    }

    [Fact]
    public void DisplayStateAloneDoesNotImplyAnEditOrAReset()
    {
        var session = FontDialogPlanner.CreateSession(Formatting("true"), CultureInfo.InvariantCulture);

        var acceptance = session.PlanAcceptance(session.InitialState with { ContextualAlternates = null });

        acceptance.Result!.ContextualAlternatesIntent.Should()
            .Be(FontDialogContextualAlternatesIntent.Unchanged);
        session.BuildApplyPlan(acceptance.Result).Commands.Should().BeEmpty();
    }

    [Fact]
    public void MixedSelectionExplicitFalseIsIndependentOfBasicAndAdvancedChanges()
    {
        var current = Formatting("true");
        var selection = FontDialogPlanner.BuildSelectionState(current, [current, Formatting("false")]);
        var session = FontDialogPlanner.CreateSession(selection, CultureInfo.InvariantCulture);
        var state = session.InitialState with
        {
            Bold = true,
            CharacterSpacingText = "1.5",
            ContextualAlternatesIntent = FontDialogContextualAlternatesIntent.Set(false),
        };

        var acceptance = session.PlanAcceptance(state);
        var plan = session.BuildApplyPlan(acceptance.Result!);

        session.InitialState.ContextualAlternates.Should().BeNull();
        acceptance.Result!.AdvancedChanged.Should().BeTrue();
        acceptance.Result.Formatting.TextEffects.Should().BeSameAs(current.TextEffects);
        plan.Commands.Should().SatisfyRespectively(
            command => command.Should().Be(new FontDialogApplyCommand.Toggle(FontDialogToggleCommand.Bold)),
            command => command.Should().BeOfType<FontDialogApplyCommand.ApplyAdvanced>()
                .Which.Formatting.CharacterSpacingPt.Should().Be(1.5),
            command => command.Should().Be(new FontDialogApplyCommand.SetContextualAlternates(false)));
    }

    [Theory]
    [InlineData(LigatureMode.None)]
    [InlineData(LigatureMode.NoneExplicit)]
    [InlineData(LigatureMode.Standard)]
    [InlineData(LigatureMode.Contextual)]
    [InlineData(LigatureMode.StandardContextual)]
    [InlineData(LigatureMode.Historical)]
    [InlineData(LigatureMode.Discretional)]
    [InlineData(LigatureMode.StandardHistorical)]
    [InlineData(LigatureMode.ContextualHistorical)]
    [InlineData(LigatureMode.StandardContextualHistorical)]
    [InlineData(LigatureMode.ContextualDiscretional)]
    [InlineData(LigatureMode.StandardDiscretional)]
    [InlineData(LigatureMode.StandardContextualDiscretional)]
    [InlineData(LigatureMode.HistoricalDiscretional)]
    [InlineData(LigatureMode.StandardHistoricalDiscretional)]
    [InlineData(LigatureMode.ContextualHistoricalDiscretional)]
    [InlineData(LigatureMode.All)]
    public void CaltAndIndependentAdvancedEditsPreserveEveryUneditedLigatureMode(LigatureMode mode)
    {
        var original = Formatting("true") with { Ligatures = mode, KerningMinSizePt = 0 };
        var session = FontDialogPlanner.CreateSession(original, CultureInfo.InvariantCulture);

        foreach (var spacing in new[] { "0", "1.5" })
        {
            var acceptance = session.PlanAcceptance(session.InitialState with
            {
                CharacterSpacingText = spacing,
                ContextualAlternatesIntent = FontDialogContextualAlternatesIntent.Set(false),
            });
            var plan = session.BuildApplyPlan(acceptance.Result!);

            acceptance.Result!.Formatting.Ligatures.Should().Be(mode);
            acceptance.Result.Formatting.KerningMinSizePt.Should().Be(0);
            acceptance.Result.Formatting.TextEffects.Should().BeSameAs(original.TextEffects);
            acceptance.Result.AdvancedChanged.Should().Be(spacing != "0");
            plan.Commands.OfType<FontDialogApplyCommand.SetContextualAlternates>()
                .Should().ContainSingle().Which.Enabled.Should().BeFalse();
            foreach (var command in plan.Commands.OfType<FontDialogApplyCommand.ApplyAdvanced>())
                command.Formatting.Ligatures.Should().Be(mode);
        }
    }

    [Fact]
    public void ChangedSupportedLigatureIndexStillAppliesIndependentlyOfCalt()
    {
        var session = FontDialogPlanner.CreateSession(
            Formatting("false") with { Ligatures = LigatureMode.StandardHistorical },
            CultureInfo.InvariantCulture);
        var contextualIndex = FontDialogPlanner.LigatureChoices.ToList()
            .FindIndex(choice => choice.Mode == LigatureMode.Contextual);
        contextualIndex.Should().BeGreaterThan(0);

        var acceptance = session.PlanAcceptance(session.InitialState with
        {
            LigatureIndex = contextualIndex,
            ContextualAlternatesIntent = FontDialogContextualAlternatesIntent.Set(true),
        });
        var plan = session.BuildApplyPlan(acceptance.Result!);

        acceptance.Result!.Formatting.Ligatures.Should().Be(LigatureMode.Contextual);
        plan.Commands.OfType<FontDialogApplyCommand.ApplyAdvanced>().Should().ContainSingle()
            .Which.Formatting.Ligatures.Should().Be(LigatureMode.Contextual);
        plan.Commands.OfType<FontDialogApplyCommand.SetContextualAlternates>().Should().ContainSingle()
            .Which.Enabled.Should().BeTrue();
    }

    [Fact]
    public void LegacyPositionalResultAndDeconstructionDefaultToUnchangedIntent()
    {
        var formatting = Formatting("false");
        var result = new FontDialogWorkflowResult(
            formatting, false, false, false, false, false, false, false, false, false, null);
        var (run, bold, italic, underline, strike, doubleStrike, hidden, family, size, advanced, highlight) = result;

        run.Should().BeSameAs(formatting);
        new[] { bold, italic, underline, strike, doubleStrike, hidden }.Should().OnlyContain(value => value == false);
        new[] { family, size, advanced }.Should().OnlyContain(value => !value);
        highlight.Should().BeNull();
        result.ContextualAlternatesIntent.Should().Be(FontDialogContextualAlternatesIntent.Unchanged);
        FontDialogPlanner.CreateSession(formatting, CultureInfo.InvariantCulture)
            .BuildApplyPlan(result).Commands.Should().BeEmpty();
    }

    private static RunFormatting Formatting(string? token) => RunFormatting.Default with
    {
        FontFamily = "Carlito",
        FontSizePt = 12,
        TextEffects = new RunTextEffects
        {
            ContextualAlternates = token switch
            {
                null => null,
                "missing-val" => $"<x:cntxtAlts xmlns:x=\"{W14}\" />",
                "unrecognized" => $"<x:cntxtAlts xmlns:x=\"{W14}\" x:val=\"not-a-boolean\" />",
                _ => $"<x:cntxtAlts xmlns:x=\"{W14}\" x:val=\"{token}\" />",
            },
            Glow = "opaque-glow-preserved",
            Props3D = "opaque-3d-preserved",
        },
    };
}
