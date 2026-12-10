namespace FreeW.Core.Model.Tests;

public sealed class FormatPainterCaptureModeTests
{
    [Fact]
    public void LegacyNullCaptureStillStampsBothDefaultValues()
    {
        var clipboard = FormatPainterClipboard.Capture(null, null);
        var target = TargetParagraph();

        clipboard.IncludeParagraphFormatting.Should().BeTrue();
        clipboard.Run.Should().Be(RunFormatting.Default);
        clipboard.Paragraph.Should().Be(ParagraphFormatting.Default);
        clipboard.ApplyTo(new RunFormatting { Bold = true }).Should().Be(RunFormatting.Default);
        clipboard.ApplyTo(target).Should().BeSameAs(clipboard.Paragraph);
    }

    [Fact]
    public void ExistingPositionalConstructorAndTwoValueDeconstructionRetainTheirContract()
    {
        var run = RunFormatting.Default with { Italic = true };
        var paragraph = ParagraphFormatting.Default with { Alignment = TextAlignment.Center };
        var clipboard = new FormatPainterClipboard(run, paragraph);

        var (capturedRun, capturedParagraph) = clipboard;

        capturedRun.Should().BeSameAs(run); capturedParagraph.Should().BeSameAs(paragraph);
        clipboard.IncludeParagraphFormatting.Should().BeTrue();
        clipboard.ApplyTo(TargetParagraph()).Should().BeSameAs(paragraph);
    }

    [Fact]
    public void IncludedCaptureRetainsTheOriginalFormattingWhenCallerVariablesAreReplaced()
    {
        var run = RunFormatting.Default with { Bold = true };
        var paragraph = ParagraphFormatting.Default with { Alignment = TextAlignment.Center, SpaceAfterPt = 9 };
        var capturedRun = run; var capturedParagraph = paragraph;
        var clipboard = FormatPainterClipboard.Capture(run, paragraph, includeParagraphFormatting: true);
        run = run with { Bold = false };
        paragraph = paragraph with { Alignment = TextAlignment.Left, SpaceAfterPt = 0 };

        clipboard.ApplyTo(run).Should().BeSameAs(capturedRun);
        clipboard.ApplyTo(paragraph).Should().BeSameAs(capturedParagraph);
        clipboard.IncludeParagraphFormatting.Should().BeTrue();
    }

    [Fact]
    public void CharacterOnlyCapturePreservesTheExactAuthoredTargetParagraphAndStillStampsRuns()
    {
        var sourceRun = RunFormatting.Default with { Bold = true, ColorHex = "#123456" };
        var sourceParagraph = ParagraphFormatting.Default with { Alignment = TextAlignment.Center };
        var target = TargetParagraph(); var tabs = target.TabStops;
        var clipboard = FormatPainterClipboard.Capture(sourceRun, sourceParagraph, includeParagraphFormatting: false);

        clipboard.IncludeParagraphFormatting.Should().BeFalse();
        clipboard.ApplyTo(target).Should().BeSameAs(target);
        target.TabStops.Should().BeSameAs(tabs); target.Alignment.Should().Be(TextAlignment.Right);
        target.SpaceBeforePt.Should().Be(17); target.SpaceAfterPt.Should().Be(23);
        clipboard.ApplyTo(RunFormatting.Default with { Italic = true }).Should().BeSameAs(sourceRun);
        clipboard.Paragraph.Should().BeSameAs(sourceParagraph);
    }

    [Fact]
    public void CharacterOnlyNullCaptureDoesNotUseDefaultParagraphFormattingAsAnOmissionSignal()
    {
        var clipboard = FormatPainterClipboard.Capture(null, null, includeParagraphFormatting: false);
        var target = TargetParagraph();

        clipboard.Run.Should().Be(RunFormatting.Default);
        clipboard.Paragraph.Should().Be(ParagraphFormatting.Default);
        clipboard.ApplyTo(target).Should().BeSameAs(target);
        clipboard.ApplyTo(new RunFormatting { Bold = true }).Should().Be(RunFormatting.Default);
    }

    [Fact]
    public void RecordCopyRetainsTheCapturedModeWithoutChangingTheOriginalClipboard()
    {
        var paragraph = ParagraphFormatting.Default with { Alignment = TextAlignment.Center };
        var original = FormatPainterClipboard.Capture(RunFormatting.Default, paragraph, includeParagraphFormatting: false);
        var replacementRun = RunFormatting.Default with { Underline = true };
        var copy = original with { Run = replacementRun };
        var target = TargetParagraph();

        copy.IncludeParagraphFormatting.Should().BeFalse();
        copy.ApplyTo(target).Should().BeSameAs(target);
        copy.ApplyTo(RunFormatting.Default).Should().BeSameAs(replacementRun);
        original.Run.Should().Be(RunFormatting.Default); original.IncludeParagraphFormatting.Should().BeFalse();
        original.Paragraph.Should().BeSameAs(paragraph);
    }

    private static ParagraphFormatting TargetParagraph() => ParagraphFormatting.Default with
    {
        Alignment = TextAlignment.Right, AlignmentIsSet = true,
        SpaceBeforePt = 17, SpaceBeforeIsSet = true,
        SpaceAfterPt = 23, SpaceAfterIsSet = true,
        IndentLeftPt = 31, IndentLeftIsSet = true,
        TabStops = new[] { new TabStop(45) },
    };
}
