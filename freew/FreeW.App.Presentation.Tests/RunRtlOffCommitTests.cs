using FreeW.App.Presentation.DocumentView;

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
    public void NativeRtlToLtrChangeAuthorsOffAndSurvivesTrueInheritedStyle()
    {
        var rendered = RunFormatting.Default with { Rtl = true };
        var changed = DocumentRunFormattingCommitPlanner.Resolve(RunFormatting.Default, rendered, RunFormatting.Default, false);
        changed.Rtl.Should().BeFalse(); changed.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Rtl);
        var document = new TextDocument { DefaultRun = rendered };
        RunStyleCascade.Resolve(document, new Paragraph(), changed).Rtl.Should().BeFalse();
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
