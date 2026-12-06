namespace FreeW.Core.Model.Tests;

public sealed class RunRtlOffTests
{
    private static RunFormatting Off => RunFormatting.Default with { ExplicitlyOff = RunToggleOverrides.Rtl };

    [Theory]
    [InlineData("direct")]
    [InlineData("paragraph")]
    [InlineData("character")]
    public void ExplicitOffOverridesTrueDefaultsAndStyleLayers(string level)
    {
        var document = new TextDocument { DefaultRun = new RunFormatting { Rtl = true } };
        document.Styles.Add("Base", new DocumentStyle { Id = "Base", Name = "Base", Run = new RunFormatting { Rtl = true } });
        document.Styles.Add("Child", new DocumentStyle { Id = "Child", Name = "Child", BasedOnStyleId = "Base", Run = level == "paragraph" ? Off : RunFormatting.Default });
        document.Styles.Add("Character", new DocumentStyle { Id = "Character", Name = "Character", Type = StyleType.Character, Run = level == "character" ? Off : RunFormatting.Default });
        var paragraph = new Paragraph { StyleId = "Child" };
        var run = new Run("123", level == "direct" ? Off : RunFormatting.Default) { StyleId = "Character" };
        paragraph.Runs.Add(run); var raw = run.Formatting;
        var result = RunStyleCascade.Resolve(document, paragraph, run);
        result.Rtl.Should().BeFalse(); result.ExplicitlyOff.Should().Be(RunToggleOverrides.Rtl);
        run.Formatting.Should().BeSameAs(raw); document.DefaultRun.Rtl.Should().BeTrue();
    }

    [Fact]
    public void OmissionInheritsAndRepeatedTrueDoesNotCancel()
    {
        var document = new TextDocument { DefaultRun = new RunFormatting { Rtl = true } };
        document.Styles.Add("Base", new DocumentStyle { Id = "Base", Name = "Base", Run = new RunFormatting { Rtl = true } });
        document.Styles.Add("Child", new DocumentStyle { Id = "Child", Name = "Child", BasedOnStyleId = "Base", Run = new RunFormatting { Rtl = true } });
        var paragraph = new Paragraph { StyleId = "Child" };
        RunStyleCascade.Resolve(document, paragraph, RunFormatting.Default).Rtl.Should().BeTrue();
        RunStyleCascade.Resolve(document, paragraph, Off with { Rtl = true }).Rtl.Should().BeTrue();
    }

    [Fact]
    public void AuthoredLayersKeepOffThroughOmissionAndClearItOnExplicitOn()
    {
        var off = RunStyleCascade.OverlayAuthored(new RunFormatting { Rtl = true }, Off);
        off.Rtl.Should().BeFalse(); off.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Rtl);
        var neutral = RunStyleCascade.OverlayAuthored(off, RunFormatting.Default);
        neutral.Rtl.Should().BeFalse(); neutral.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Rtl);
        var on = RunStyleCascade.OverlayAuthored(neutral, new RunFormatting { Rtl = true });
        on.Rtl.Should().BeTrue(); on.ExplicitlyOff.Should().NotHaveFlag(RunToggleOverrides.Rtl);
    }

    [Fact]
    public void EffectiveResolutionRetainsOnlyRtlOffIntentAndDirectOnClearsIt()
    {
        var document = new TextDocument { DefaultRun = new RunFormatting { Rtl = true, Bold = true } };
        var off = Off with { ExplicitlyOff = RunToggleOverrides.Rtl | RunToggleOverrides.Bold };
        var resolved = RunStyleCascade.Resolve(document, new Paragraph(), off);
        resolved.Rtl.Should().BeFalse(); resolved.Bold.Should().BeFalse();
        resolved.ExplicitlyOff.Should().Be(RunToggleOverrides.Rtl);
        var on = RunStyleCascade.Resolve(document, new Paragraph(), off with { Rtl = true });
        on.Rtl.Should().BeTrue(); on.ExplicitlyOff.Should().Be(RunToggleOverrides.None);
    }

    [Fact]
    public void ClonedClipboardRangeAndFormattingHistoryPreserveOffWithoutAliasingRuns()
    {
        var document = new TextDocument(); document.Blocks.Clear(); var paragraph = new Paragraph("0123"); document.Blocks.Add(paragraph);
        var original = paragraph.Runs.Single().Formatting;
        var bus = new DocumentCommandBus(new Context(document)); bus.Execute(new SetRunFormattingCommand(0, 0, Off));
        paragraph.Runs.Single().Formatting.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Rtl);
        var clone = DocumentModelCloner.CloneParagraphTextRange(paragraph, 1, 3, RevisionClonePolicy.Preserve);
        clone.PlainText.Should().Be("12"); clone.Runs.Single().Should().NotBeSameAs(paragraph.Runs.Single());
        clone.Runs.Single().Formatting.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Rtl);
        bus.Undo(); paragraph.Runs.Single().Formatting.Should().BeSameAs(original);
        bus.Redo(); paragraph.Runs.Single().Formatting.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Rtl);
        clone.Runs.Single().Formatting = RunFormatting.Default;
        paragraph.Runs.Single().Formatting.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Rtl);
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
