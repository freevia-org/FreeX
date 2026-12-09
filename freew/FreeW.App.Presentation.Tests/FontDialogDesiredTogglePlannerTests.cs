using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class FontDialogDesiredTogglePlannerTests
{
    private const RunToggleOverrides All = RunToggleOverrides.Bold | RunToggleOverrides.Italic
        | RunToggleOverrides.Underline | RunToggleOverrides.Strikethrough
        | RunToggleOverrides.SmallCaps | RunToggleOverrides.AllCaps
        | RunToggleOverrides.Hidden | RunToggleOverrides.DoubleStrikethrough;

    [Theory]
    [InlineData(FontDialogToggleCommand.Bold, RunToggleOverrides.Bold, false)]
    [InlineData(FontDialogToggleCommand.Bold, RunToggleOverrides.Bold, true)]
    [InlineData(FontDialogToggleCommand.Italic, RunToggleOverrides.Italic, false)]
    [InlineData(FontDialogToggleCommand.Italic, RunToggleOverrides.Italic, true)]
    [InlineData(FontDialogToggleCommand.Underline, RunToggleOverrides.Underline, false)]
    [InlineData(FontDialogToggleCommand.Underline, RunToggleOverrides.Underline, true)]
    [InlineData(FontDialogToggleCommand.Strikethrough, RunToggleOverrides.Strikethrough, false)]
    [InlineData(FontDialogToggleCommand.Strikethrough, RunToggleOverrides.Strikethrough, true)]
    [InlineData(FontDialogToggleCommand.SmallCaps, RunToggleOverrides.SmallCaps, false)]
    [InlineData(FontDialogToggleCommand.SmallCaps, RunToggleOverrides.SmallCaps, true)]
    [InlineData(FontDialogToggleCommand.AllCaps, RunToggleOverrides.AllCaps, false)]
    [InlineData(FontDialogToggleCommand.AllCaps, RunToggleOverrides.AllCaps, true)]
    public void DesiredValueWinsOverInheritedOnAndChangesOnlyItsOwnRawBooleanAndOffBit(
        FontDialogToggleCommand target, RunToggleOverrides flag, bool enabled)
    {
        var document = TextDocument.CreateEmpty();
        document.Styles["On"] = new DocumentStyle
        {
            Id = "On", Name = "On", Run = Flags(true),
        };
        var paragraph = new Paragraph { StyleId = "On" };
        var effects = new RunTextEffects { ContextualAlternates = "untouched calt", Glow = "untouched glow" };
        var raw = Flags(!enabled) with
        {
            ExplicitlyOff = All,
            FontFamily = "Carlito", FontSizePt = 12, KerningMinSizePt = 0,
            Ligatures = LigatureMode.ContextualHistoricalDiscretional,
            Hidden = true, DoubleStrikethrough = true, VerticalAlign = VerticalAlign.Superscript,
            CharacterSpacingPt = 1.5, TextEffects = effects,
        };
        // The accepted result is a desired-value source, not a replacement for unrelated raw fields.
        var accepted = Flags(enabled) with
        {
            FontFamily = "different accepted seed", FontSizePt = 20,
            TextEffects = new RunTextEffects { Glow = "different accepted effect" },
        };
        var edit = FontDialogPlanner.BuildDesiredToggleEdit(target, accepted);

        edit.Should().NotBeNull();
        Value(DocumentRunFormattingResolver.Resolve(document, paragraph, raw), target).Should().Be(!enabled);
        var edited = edit!(raw);
        var effective = DocumentRunFormattingResolver.Resolve(document, paragraph, edited);

        Value(effective, target).Should().Be(enabled);
        Value(edited, target).Should().Be(enabled);
        (edited.ExplicitlyOff & flag).Should().Be(enabled ? RunToggleOverrides.None : flag);
        (edited.ExplicitlyOff & ~flag).Should().Be(raw.ExplicitlyOff & ~flag);
        foreach (var other in SupportedTargets.Where(other => other != target))
            Value(edited, other).Should().Be(Value(raw, other));
        // Restore only the intentionally edited members before comparing the entire raw record.
        (RestoreBoolean(edited, target, !enabled) with { ExplicitlyOff = raw.ExplicitlyOff })
            .Should().Be(raw);
        edited.TextEffects.Should().BeSameAs(effects);
        raw.ExplicitlyOff.Should().Be(All);
        Value(raw, target).Should().Be(!enabled);
    }

    [Theory]
    [InlineData(FontDialogToggleCommand.Hidden)]
    [InlineData(FontDialogToggleCommand.DoubleStrikethrough)]
    [InlineData(FontDialogToggleCommand.Superscript)]
    [InlineData(FontDialogToggleCommand.Subscript)]
    public void RepresentableInheritedResetsAuthorIntentAndEnablingClearsStaleResetIntent(FontDialogToggleCommand target)
    {
        var effects = new RunTextEffects { Shadow = "retained shadow" };
        var inherited = new RunFormatting { Hidden = true, DoubleStrikethrough = true, VerticalAlign = VerticalAlign.Superscript };
        var document = TextDocument.CreateEmpty();
        document.Styles["On"] = new DocumentStyle { Id = "On", Name = "On", Run = inherited };
        var paragraph = new Paragraph { StyleId = "On" };
        var raw = new RunFormatting { ColorHex = "#123456", Italic = true, TextEffects = effects };
        var reset = FontDialogPlanner.BuildDesiredToggleEdit(target, RunFormatting.Default)!(raw);
        var effective = DocumentRunFormattingResolver.Resolve(document, paragraph, reset);
        if (target == FontDialogToggleCommand.Hidden)
        {
            reset.Hidden.Should().BeFalse(); effective.Hidden.Should().BeFalse();
            (reset.ExplicitlyOff & RunToggleOverrides.Hidden).Should().Be(RunToggleOverrides.Hidden);
        }
        else if (target == FontDialogToggleCommand.DoubleStrikethrough)
        {
            reset.DoubleStrikethrough.Should().BeFalse(); effective.DoubleStrikethrough.Should().BeFalse();
            (reset.ExplicitlyOff & RunToggleOverrides.DoubleStrikethrough).Should().Be(RunToggleOverrides.DoubleStrikethrough);
        }
        else
        {
            reset.VerticalAlign.Should().Be(VerticalAlign.Baseline); reset.VerticalAlignExplicitBaseline.Should().BeTrue();
            effective.VerticalAlign.Should().Be(VerticalAlign.Baseline);
        }
        var desired = target == FontDialogToggleCommand.Subscript
            ? inherited with { VerticalAlign = VerticalAlign.Subscript } : inherited;
        var enabled = FontDialogPlanner.BuildDesiredToggleEdit(target, desired)!(reset);
        if (target == FontDialogToggleCommand.Hidden)
        {
            enabled.Hidden.Should().BeTrue(); (enabled.ExplicitlyOff & RunToggleOverrides.Hidden).Should().Be(RunToggleOverrides.None);
        }
        else if (target == FontDialogToggleCommand.DoubleStrikethrough)
        {
            enabled.DoubleStrikethrough.Should().BeTrue();
            (enabled.ExplicitlyOff & RunToggleOverrides.DoubleStrikethrough).Should().Be(RunToggleOverrides.None);
        }
        else
        {
            enabled.VerticalAlign.Should().Be(desired.VerticalAlign); enabled.VerticalAlignExplicitBaseline.Should().BeFalse();
        }
        enabled.ColorHex.Should().Be(raw.ColorHex); enabled.Italic.Should().BeTrue(); enabled.TextEffects.Should().BeSameAs(effects);
        raw.ExplicitlyOff.Should().Be(RunToggleOverrides.None); raw.VerticalAlignExplicitBaseline.Should().BeFalse();
        document.Styles["On"].Run.Should().BeSameAs(inherited);
    }

    [Theory]
    [InlineData(FontDialogToggleCommand.Bold, RunToggleOverrides.Bold, false)]
    [InlineData(FontDialogToggleCommand.Bold, RunToggleOverrides.Bold, true)]
    [InlineData(FontDialogToggleCommand.Italic, RunToggleOverrides.Italic, false)]
    [InlineData(FontDialogToggleCommand.Italic, RunToggleOverrides.Italic, true)]
    [InlineData(FontDialogToggleCommand.Underline, RunToggleOverrides.Underline, false)]
    [InlineData(FontDialogToggleCommand.Underline, RunToggleOverrides.Underline, true)]
    [InlineData(FontDialogToggleCommand.Strikethrough, RunToggleOverrides.Strikethrough, false)]
    [InlineData(FontDialogToggleCommand.Strikethrough, RunToggleOverrides.Strikethrough, true)]
    [InlineData(FontDialogToggleCommand.Hidden, RunToggleOverrides.Hidden, false)]
    [InlineData(FontDialogToggleCommand.Hidden, RunToggleOverrides.Hidden, true)]
    [InlineData(FontDialogToggleCommand.DoubleStrikethrough, RunToggleOverrides.DoubleStrikethrough, false)]
    [InlineData(FontDialogToggleCommand.DoubleStrikethrough, RunToggleOverrides.DoubleStrikethrough, true)]
    public void WorkflowBasicRequestOverridesOppositeSeedAndNullRequestKeepsSeedAuthority(
        FontDialogToggleCommand target, RunToggleOverrides flag, bool requested)
    {
        var effects = new RunTextEffects { ContextualAlternates = "raw calt", Shadow = "raw shadow" };
        var raw = Flags(!requested) with
        {
            ExplicitlyOff = All, FontFamily = "Carlito", FontSizePt = 12,
            TextEffects = effects, Ligatures = LigatureMode.ContextualHistorical,
        };
        var seed = Flags(!requested) with { FontFamily = "seed-only family", FontSizePt = 20 };
        var result = WorkflowRequest(seed, target, requested);

        var edited = FontDialogPlanner.BuildDesiredToggleEdit(target, result)!(raw);

        Value(edited, target).Should().Be(requested);
        (edited.ExplicitlyOff & flag).Should().Be(requested ? RunToggleOverrides.None : flag);
        (edited.ExplicitlyOff & ~flag).Should().Be(raw.ExplicitlyOff & ~flag);
        (RestoreBoolean(edited, target, !requested) with { ExplicitlyOff = raw.ExplicitlyOff })
            .Should().Be(raw);
        edited.TextEffects.Should().BeSameAs(effects);
        result.Formatting.Should().BeSameAs(seed);
        Value(seed, target).Should().Be(!requested);

        var withoutRequest = WorkflowRequest(seed, target, null);
        var fallback = FontDialogPlanner.BuildDesiredToggleEdit(target, withoutRequest)!(raw);
        fallback.Should().Be(FontDialogPlanner.BuildDesiredToggleEdit(target, seed)!(raw));
        Value(fallback, target).Should().Be(!requested);
    }

    private static FontDialogWorkflowResult WorkflowRequest(
        RunFormatting seed, FontDialogToggleCommand target, bool? requested) => new(
            seed,
            target == FontDialogToggleCommand.Bold ? requested : null,
            target == FontDialogToggleCommand.Italic ? requested : null,
            target == FontDialogToggleCommand.Underline ? requested : null,
            target == FontDialogToggleCommand.Strikethrough ? requested : null,
            DoubleStrikethrough: target == FontDialogToggleCommand.DoubleStrikethrough ? requested : null,
            Hidden: target == FontDialogToggleCommand.Hidden ? requested : null,
            FamilyChanged: false, SizeChanged: false, AdvancedChanged: false, HighlightHex: null);

    private static readonly FontDialogToggleCommand[] SupportedTargets =
    [
        FontDialogToggleCommand.Bold, FontDialogToggleCommand.Italic, FontDialogToggleCommand.Underline,
        FontDialogToggleCommand.Strikethrough, FontDialogToggleCommand.SmallCaps, FontDialogToggleCommand.AllCaps,
    ];

    private static RunFormatting Flags(bool value) => new()
    {
        Bold = value, Italic = value, Underline = value, Strikethrough = value,
        SmallCaps = value, AllCaps = value, Hidden = value, DoubleStrikethrough = value,
    };

    private static bool Value(RunFormatting format, FontDialogToggleCommand target) => target switch
    {
        FontDialogToggleCommand.Bold => format.Bold,
        FontDialogToggleCommand.Italic => format.Italic,
        FontDialogToggleCommand.Underline => format.Underline,
        FontDialogToggleCommand.Strikethrough => format.Strikethrough,
        FontDialogToggleCommand.SmallCaps => format.SmallCaps,
        FontDialogToggleCommand.AllCaps => format.AllCaps,
        FontDialogToggleCommand.Hidden => format.Hidden,
        FontDialogToggleCommand.DoubleStrikethrough => format.DoubleStrikethrough,
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };

    private static RunFormatting RestoreBoolean(RunFormatting format, FontDialogToggleCommand target, bool value) => target switch
    {
        FontDialogToggleCommand.Bold => format with { Bold = value },
        FontDialogToggleCommand.Italic => format with { Italic = value },
        FontDialogToggleCommand.Underline => format with { Underline = value },
        FontDialogToggleCommand.Strikethrough => format with { Strikethrough = value },
        FontDialogToggleCommand.SmallCaps => format with { SmallCaps = value },
        FontDialogToggleCommand.AllCaps => format with { AllCaps = value },
        FontDialogToggleCommand.Hidden => format with { Hidden = value },
        FontDialogToggleCommand.DoubleStrikethrough => format with { DoubleStrikethrough = value },
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };
}
