namespace FreeW.Core.Model.Tests;

public sealed class RunExplicitResetIntentTests
{
    [Theory]
    [InlineData("hidden")]
    [InlineData("double-strike")]
    [InlineData("baseline")]
    public void AuthoredResetOverridesStyleWhileOmissionAndRawOwnersRemainDistinct(string property)
    {
        var (on, reset) = Values(property);
        var document = new TextDocument();
        var style = new DocumentStyle { Id = "Source", Name = "Source", Type = StyleType.Character, Run = on };
        document.Styles.Add(style.Id, style);
        var run = new Run("literal", reset) { StyleId = style.Id };
        var paragraph = new Paragraph { Runs = { run } }; document.Blocks.Add(paragraph);
        AssertOn(RunStyleCascade.Resolve(document, paragraph, RunFormatting.Default, style.Id), property);
        AssertReset(RunStyleCascade.Resolve(document, paragraph, run), property);
        RunStyleCascade.Resolve(document, paragraph, run).Underline.Should().BeTrue();
        run.Formatting.Should().BeSameAs(reset); run.StyleId.Should().Be("Source");
        style.Run.Should().BeSameAs(on);
        var authored = RunStyleCascade.OverlayAuthored(on, reset);
        AssertReset(authored, property); AssertIntent(authored, property);
        var inherited = RunStyleCascade.OverlayAuthored(authored, RunFormatting.Default);
        AssertReset(inherited, property); AssertIntent(inherited, property);
        RunStyleCascade.OverlayAuthored(reset, on).Should().Be(on,
            "an authored on/super value replaces stale reset intent without changing unrelated fields");
    }

    [Theory]
    [InlineData(VerticalAlign.Superscript)]
    [InlineData(VerticalAlign.Subscript)]
    public void NonbaselineOverridesNormalizeTheAuthoredBaselineFlag(VerticalAlign alignment)
    {
        var reset = new RunFormatting { VerticalAlignExplicitBaseline = true };
        var contradictory = new RunFormatting { VerticalAlign = alignment, VerticalAlignExplicitBaseline = true };
        var authored = RunStyleCascade.OverlayAuthored(reset, contradictory);
        authored.VerticalAlign.Should().Be(alignment); authored.VerticalAlignExplicitBaseline.Should().BeFalse();
        contradictory.VerticalAlignExplicitBaseline.Should().BeTrue();
        RunStyleCascade.OverlayAuthored(contradictory, RunFormatting.Default).VerticalAlignExplicitBaseline.Should().BeFalse();
    }

    [Fact]
    public void AuthoredTrueClearsOnlyItsOwnStaleOffBits()
    {
        var previous = new RunFormatting { ExplicitlyOff = RunToggleOverrides.Hidden | RunToggleOverrides.DoubleStrikethrough | RunToggleOverrides.Italic };
        var inner = new RunFormatting { Hidden = true, ExplicitlyOff = RunToggleOverrides.Hidden };
        var composed = RunStyleCascade.OverlayAuthored(previous, inner);
        composed.Hidden.Should().BeTrue(); composed.DoubleStrikethrough.Should().BeFalse();
        composed.ExplicitlyOff.Should().Be(RunToggleOverrides.DoubleStrikethrough | RunToggleOverrides.Italic);
        var final = RunStyleCascade.OverlayAuthored(composed, new RunFormatting { DoubleStrikethrough = true });
        final.ExplicitlyOff.Should().Be(RunToggleOverrides.Italic); final.Hidden.Should().BeTrue();
        final.DoubleStrikethrough.Should().BeTrue(); previous.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Hidden);
    }

    [Fact]
    public void CloneAndAcceptedHistoryRetainAllThreeRawIntentsWithoutAliasing()
    {
        var document = new TextDocument(); var original = new RunFormatting { Italic = true };
        document.Styles.Add("Source", new DocumentStyle { Id = "Source", Name = "Source", Type = StyleType.Character });
        var run = new Run("literal", original) { StyleId = "Source" };
        var paragraph = new Paragraph { Runs = { run } }; document.Blocks.Add(paragraph);
        var reset = original with { ExplicitlyOff = RunToggleOverrides.Hidden | RunToggleOverrides.DoubleStrikethrough, VerticalAlignExplicitBaseline = true };
        var bus = new DocumentCommandBus(new Context(document)); var before = bus.GetCommittedState();
        bus.Execute(new SetRunFormattingCommand(0, 0, reset)); var accepted = bus.GetCommittedState();
        run.Formatting.Should().BeSameAs(reset); accepted.Identity.Should().NotBe(before.Identity);
        var clone = DocumentModelCloner.CloneParagraphTextRange(paragraph, 0, 7, RevisionClonePolicy.Preserve);
        var copied = clone.Runs.Should().ContainSingle().Which;
        copied.Should().NotBeSameAs(run); copied.Formatting.Should().Be(reset); copied.StyleId.Should().Be("Source");
        (reset with { ColorHex = "#123456" }).VerticalAlignExplicitBaseline.Should().BeTrue();
        bus.Undo().Should().BeTrue(); run.Formatting.Should().BeSameAs(original); bus.GetCommittedState().Identity.Should().Be(before.Identity);
        bus.Redo().Should().BeTrue(); run.Formatting.Should().BeSameAs(reset); bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
        copied.Formatting = RunFormatting.Default; run.Formatting.Should().BeSameAs(reset); run.StyleId.Should().Be("Source");
    }

    private static (RunFormatting On, RunFormatting Reset) Values(string property) => property switch
    {
        "hidden" => (new() { Underline = true, Hidden = true }, new() { ExplicitlyOff = RunToggleOverrides.Hidden }),
        "double-strike" => (new() { Underline = true, DoubleStrikethrough = true }, new() { ExplicitlyOff = RunToggleOverrides.DoubleStrikethrough }),
        "baseline" => (new() { Underline = true, VerticalAlign = VerticalAlign.Superscript }, new() { VerticalAlignExplicitBaseline = true }),
        _ => throw new ArgumentOutOfRangeException(nameof(property)),
    };
    private static void AssertOn(RunFormatting value, string property)
    {
        if (property == "hidden") value.Hidden.Should().BeTrue();
        else if (property == "double-strike") value.DoubleStrikethrough.Should().BeTrue();
        else value.VerticalAlign.Should().Be(VerticalAlign.Superscript);
    }
    private static void AssertReset(RunFormatting value, string property)
    {
        if (property == "hidden") value.Hidden.Should().BeFalse();
        else if (property == "double-strike") value.DoubleStrikethrough.Should().BeFalse();
        else value.VerticalAlign.Should().Be(VerticalAlign.Baseline);
    }
    private static void AssertIntent(RunFormatting value, string property)
    {
        if (property == "hidden") value.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.Hidden);
        else if (property == "double-strike") value.ExplicitlyOff.Should().HaveFlag(RunToggleOverrides.DoubleStrikethrough);
        else value.VerticalAlignExplicitBaseline.Should().BeTrue();
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
