using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class FormatPainterParagraphCaptureTests
{
    [Theory]
    [InlineData(0, 3)]
    [InlineData(0, 6)]
    [InlineData(6, 0)]
    public void TextEndpointsWithinOneParagraphDoNotOwnItsMark(int from, int to)
    {
        var document = Source();
        FormatPainterCapturePolicy.IncludeParagraphFormatting(document,
            new(new(0, from), new(0, to))).Should().BeFalse();
    }

    [Fact]
    public void TheBoundaryAfterTheSourceParagraphOwnsItsMark()
    {
        var document = Source();
        FormatPainterCapturePolicy.IncludeParagraphFormatting(document,
            new(new(0, 0), new(1, 0))).Should().BeTrue();
    }

    [Theory]
    [InlineData("caret")]
    [InlineData("tracking")]
    [InlineData("protected")]
    [InlineData("atomic")]
    public void ExistingCaretAndOutOfScopeCaptureContractsRemainUnchanged(string context)
    {
        var document = Source(); var range = new DocumentTextRange(new(0, 0), new(0, 6));
        if (context == "caret") range = new(new(0, 2), new(0, 2));
        if (context == "tracking") document.TrackRevisions = true;
        if (context == "protected") document.Protection = new(ProtectionMode.ReadOnly);
        if (context == "atomic") ((Paragraph)document.Blocks[0]).Runs[0].FieldKind = RunFieldKind.Date;
        FormatPainterCapturePolicy.IncludeParagraphFormatting(document, range).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitCaptureModeUsesOneSharedHistoryStepAndKeepsTheSourceSnapshot(bool paragraph)
    {
        var document = Source(); var target = (Paragraph)document.Blocks[1]; var before = target.Formatting;
        var sourceParagraph = new ParagraphFormatting { Alignment = TextAlignment.Center, SpaceBeforePt = 9 };
        var sourceRun = new RunFormatting { Bold = true, Italic = true };
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        session.Interaction.ToggleFormatPainter(sourceRun, sourceParagraph, includeParagraphFormatting: paragraph).Should().BeTrue();
        session.Interaction.TryApplyFormatPainter(new(new(1, 0), new(1, 6))).Should().BeTrue();
        target.Runs.Single().Formatting.Should().Be(sourceRun);
        target.Formatting.Should().BeSameAs(paragraph ? sourceParagraph : before);
        session.Commands.Undo().Should().BeTrue(); target.Formatting.Should().BeSameAs(before);
        target.Runs.Single().Formatting.Bold.Should().BeFalse(); session.Commands.CanUndo.Should().BeFalse();
        session.Commands.Redo().Should().BeTrue(); target.Formatting.Should().BeSameAs(paragraph ? sourceParagraph : before);
        target.Runs.Single().Formatting.Should().Be(sourceRun);
    }

    [Fact]
    public void LockingAnArmedPainterRetainsItsOriginalCharacterOnlyMode()
    {
        var document = Source(); var target = (Paragraph)document.Blocks[1]; var before = target.Formatting;
        var session = new DocumentEditingSession(); session.LoadDocument(document);
        session.Interaction.ToggleFormatPainter(new RunFormatting { Bold = true },
            new ParagraphFormatting { Alignment = TextAlignment.Center }, includeParagraphFormatting: false).Should().BeTrue();
        session.Interaction.ToggleFormatPainter(new RunFormatting { Italic = true },
            new ParagraphFormatting { Alignment = TextAlignment.Left }, locked: true, includeParagraphFormatting: true).Should().BeTrue();
        session.Interaction.TryApplyFormatPainter(new(new(1, 0), new(1, 6))).Should().BeTrue();
        target.Formatting.Should().BeSameAs(before); target.Runs.Single().Formatting.Bold.Should().BeTrue();
        target.Runs.Single().Formatting.Italic.Should().BeFalse(); session.Interaction.IsFormatPainterArmed.Should().BeTrue();
    }

    private static TextDocument Source()
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("SOURCE"));
        document.Blocks.Add(new Paragraph("TARGET") { Formatting = new ParagraphFormatting { Alignment = TextAlignment.Right } });
        return document;
    }
}
