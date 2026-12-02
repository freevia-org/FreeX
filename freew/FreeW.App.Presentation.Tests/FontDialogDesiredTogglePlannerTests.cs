using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class FontDialogDesiredTogglePlannerTests
{
    private const RunToggleOverrides All = RunToggleOverrides.Bold | RunToggleOverrides.Italic
        | RunToggleOverrides.Underline | RunToggleOverrides.Strikethrough
        | RunToggleOverrides.SmallCaps | RunToggleOverrides.AllCaps;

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
    public void UnrepresentedTargetsRetainTheirLegacyAdapterPath(FontDialogToggleCommand target) =>
        FontDialogPlanner.BuildDesiredToggleEdit(target, RunFormatting.Default).Should().BeNull();

    private static readonly FontDialogToggleCommand[] SupportedTargets =
    [
        FontDialogToggleCommand.Bold, FontDialogToggleCommand.Italic, FontDialogToggleCommand.Underline,
        FontDialogToggleCommand.Strikethrough, FontDialogToggleCommand.SmallCaps, FontDialogToggleCommand.AllCaps,
    ];

    private static RunFormatting Flags(bool value) => new()
    {
        Bold = value, Italic = value, Underline = value, Strikethrough = value,
        SmallCaps = value, AllCaps = value,
    };

    private static bool Value(RunFormatting format, FontDialogToggleCommand target) => target switch
    {
        FontDialogToggleCommand.Bold => format.Bold,
        FontDialogToggleCommand.Italic => format.Italic,
        FontDialogToggleCommand.Underline => format.Underline,
        FontDialogToggleCommand.Strikethrough => format.Strikethrough,
        FontDialogToggleCommand.SmallCaps => format.SmallCaps,
        FontDialogToggleCommand.AllCaps => format.AllCaps,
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
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };
}
