using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests;

public sealed class RunRtlOffCommitTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnchangedNativeValuePreservesOriginalPresence(bool explicitOff)
    {
        var direct = explicitOff ? RunFormatting.Default with { ExplicitlyOff = RunToggleOverrides.Rtl } : RunFormatting.Default;
        var rendered = RunFormatting.Default with { Rtl = !explicitOff };
        var result = DocumentRunFormattingCommitPlanner.Resolve(direct, rendered, rendered, false);
        result.Should().Be(direct);
    }

    [Fact]
    public void UnchangedInheritedOffMarkerDoesNotBecomeDirectFormatting()
    {
        var rendered = RunFormatting.Default with { ExplicitlyOff = RunToggleOverrides.Rtl };
        var direct = RunFormatting.Default;
        // Native readback carries the effective false value, but not the renderer-only intent marker.
        DocumentRunFormattingCommitPlanner.Resolve(direct, rendered, RunFormatting.Default, false).Should().Be(direct);
    }

    [Fact]
    public void NativeRtlToLtrChangeAuthorsOffAndSurvivesTrueInheritedStyle()
    {
        var rendered = RunFormatting.Default with { Rtl = true };
        var changed = DocumentRunFormattingCommitPlanner.Resolve(RunFormatting.Default, rendered, RunFormatting.Default, false);
        changed.Rtl.Should().BeFalse(); changed.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Rtl);
        var document = new TextDocument { DefaultRun = rendered };
        RunStyleCascade.Resolve(document, new Paragraph(), changed).Rtl.Should().BeFalse();
    }

    [Fact]
    public void LiteralNoteClipboardKeepsAuthoredOffUnderTrueDestinationDefaults()
    {
        var defaults = new RunFormatting { FontFamily = "Arial", FontSizePt = 12, Rtl = true };
        var source = new TextDocument { DefaultRun = defaults }; source.Blocks.Clear();
        var paragraph = new Paragraph("123"); var off = RunFormatting.Default with { ExplicitlyOff = RunToggleOverrides.Rtl };
        paragraph.Runs.Single().Formatting = off; source.Blocks.Add(paragraph);
        var destination = new TextDocument { DefaultRun = defaults };
        DocumentNoteClipboardPastePlanner.TryGetLiteralParagraph(source, destination, new Paragraph(), out var accepted).Should().BeTrue();
        accepted.Should().BeSameAs(paragraph); accepted!.Runs.Single().Formatting.Should().BeSameAs(off);
        RunStyleCascade.Resolve(destination, accepted, accepted.Runs.Single()).Rtl.Should().BeFalse();
        // Unlike authored off, omission cannot be transplanted between incompatible inherited contexts.
        paragraph.Runs.Single().Formatting = RunFormatting.Default;
        destination.DefaultRun = defaults with { Rtl = false };
        DocumentNoteClipboardPastePlanner.TryGetLiteralParagraph(source, destination, new Paragraph(), out _).Should().BeFalse();
    }

    [Fact]
    public void NativeLtrToRtlChangeClearsOnlyRtlOffAndHiddenChromeChangesNothing()
    {
        var direct = RunFormatting.Default with { ExplicitlyOff = RunToggleOverrides.Rtl | RunToggleOverrides.Bold };
        var on = RunFormatting.Default with { Rtl = true };
        var changed = DocumentRunFormattingCommitPlanner.Resolve(direct, RunFormatting.Default, on, false);
        changed.Rtl.Should().BeTrue(); changed.ExplicitlyOff.Should().Be(RunToggleOverrides.Bold);
        DocumentRunFormattingCommitPlanner.Resolve(direct, RunFormatting.Default, on, true).Should().BeSameAs(direct);
    }
}
