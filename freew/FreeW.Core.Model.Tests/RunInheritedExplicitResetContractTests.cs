namespace FreeW.Core.Model.Tests;

// Positive representation controls. A raw false/Baseline with no authored-reset metadata still
// means omission; the independent IO fixture supplies actual XML reset intent for the new gap.
public sealed class RunInheritedExplicitResetContractTests
{
    [Theory]
    [InlineData("hidden")]
    [InlineData("double-strike")]
    [InlineData("baseline")]
    public void OmittedRawDefaultsContinueToInheritWithoutChangingTheStyleOrRun(string property)
    {
        var inherited = property switch
        {
            "hidden" => new RunFormatting { Hidden = true },
            "double-strike" => new RunFormatting { DoubleStrikethrough = true },
            "baseline" => new RunFormatting { VerticalAlign = VerticalAlign.Superscript },
            _ => throw new ArgumentOutOfRangeException(nameof(property)),
        };
        var document = new TextDocument();
        var style = new DocumentStyle { Id = "Inherited", Name = "Inherited", Type = StyleType.Character, Run = inherited };
        document.Styles.Add(style.Id, style);
        var raw = RunFormatting.Default with { Italic = true, ColorHex = "#112233" };
        var run = new Run("literal", raw) { StyleId = style.Id };
        var paragraph = new Paragraph { Runs = { run } }; document.Blocks.Add(paragraph);
        raw.Hidden.Should().BeFalse(); raw.DoubleStrikethrough.Should().BeFalse(); raw.VerticalAlign.Should().Be(VerticalAlign.Baseline);
        raw.ExplicitlyOff.Should().Be(RunToggleOverrides.None);
        var effective = RunStyleCascade.Resolve(document, paragraph, run);
        if (property == "hidden") effective.Hidden.Should().BeTrue();
        else if (property == "double-strike") effective.DoubleStrikethrough.Should().BeTrue();
        else effective.VerticalAlign.Should().Be(VerticalAlign.Superscript);
        effective.Italic.Should().BeTrue(); effective.ColorHex.Should().Be("#112233");
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run); run.Formatting.Should().BeSameAs(raw);
        run.StyleId.Should().Be("Inherited"); document.Styles[style.Id].Should().BeSameAs(style); style.Run.Should().BeSameAs(inherited);
    }

    [Fact]
    public void ExistingBoldOffIsAnIndependentModelCloneAndHistoryReferenceForAuthoredResetIntent()
    {
        var document = new TextDocument();
        var inherited = new RunFormatting { Bold = true, Underline = true };
        var style = new DocumentStyle { Id = "Inherited", Name = "Inherited", Type = StyleType.Character, Run = inherited };
        document.Styles.Add(style.Id, style);
        var raw = new RunFormatting { Italic = true, ColorHex = "#112233" };
        var run = new Run("literal", raw) { StyleId = style.Id };
        var paragraph = new Paragraph { Runs = { run } }; document.Blocks.Add(paragraph);
        RunStyleCascade.Resolve(document, paragraph, run).Bold.Should().BeTrue();
        var bus = new DocumentCommandBus(new Context(document)); var before = bus.GetCommittedState();
        var off = raw with { ExplicitlyOff = RunToggleOverrides.Bold };
        bus.Execute(new SetRunFormattingCommand(0, 0, off));
        run.StyleId.Should().Be("Inherited"); run.Formatting.Should().BeSameAs(off);
        var effective = RunStyleCascade.Resolve(document, paragraph, run);
        effective.Bold.Should().BeFalse(); effective.Underline.Should().BeTrue(); effective.Italic.Should().BeTrue();
        var accepted = bus.GetCommittedState(); accepted.Identity.Should().NotBe(before.Identity);
        var clone = DocumentModelCloner.CloneParagraphTextRange(paragraph, 0, 7, RevisionClonePolicy.Preserve);
        var copied = clone.Runs.Should().ContainSingle().Which;
        copied.Should().NotBeSameAs(run); copied.StyleId.Should().Be("Inherited");
        copied.Formatting.ExplicitlyOff.Should().Be(RunToggleOverrides.Bold);
        var recordCopy = off with { ColorHex = "#445566" };
        recordCopy.ExplicitlyOff.Should().Be(RunToggleOverrides.Bold); off.ColorHex.Should().Be("#112233");
        bus.Undo().Should().BeTrue(); run.Formatting.Should().BeSameAs(raw); run.StyleId.Should().Be("Inherited");
        RunStyleCascade.Resolve(document, paragraph, run).Bold.Should().BeTrue(); bus.GetCommittedState().Identity.Should().Be(before.Identity);
        bus.Redo().Should().BeTrue(); run.Formatting.Should().BeSameAs(off); bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
        copied.Formatting = RunFormatting.Default; run.Formatting.Should().BeSameAs(off);
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run); document.Styles[style.Id].Should().BeSameAs(style);
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
