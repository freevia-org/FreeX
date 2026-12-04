using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests;

public sealed class ParagraphFlowPresenceTests
{
    [Theory]
    [InlineData("pageBreakBefore")]
    [InlineData("keepNext")]
    [InlineData("keepLines")]
    public void EveryCascadeLayerCanOverrideTrueWithAuthoredFalseWhileLegacyTrueStillWins(string field)
    {
        var document = new TextDocument { DefaultParagraph = Format(field, true, false) };
        var source = new Paragraph("source"); document.Blocks.Add(source);
        Value(DocumentParagraphFormattingResolver.Resolve(document, source), field).Should().BeTrue();
        document.Styles.Add("Base", new DocumentStyle { Id = "Base", Name = "Base", Paragraph = Format(field, false, true) });
        document.Styles.Add("Leaf", new DocumentStyle { Id = "Leaf", Name = "Leaf", BasedOnStyleId = "Base" });
        source.StyleId = "Leaf";
        Value(DocumentParagraphFormattingResolver.Resolve(document, source), field).Should().BeFalse();
        document.Styles["Leaf"] = new DocumentStyle { Id = "Leaf", Name = "Leaf", BasedOnStyleId = "Base", Paragraph = Format(field, true, false) };
        Value(DocumentParagraphFormattingResolver.Resolve(document, source), field).Should().BeTrue();
        source.Formatting = Format(field, false, true);
        Value(DocumentParagraphFormattingResolver.Resolve(document, source), field).Should().BeFalse();
        source.Formatting = Format(field, true, false);
        Value(DocumentParagraphFormattingResolver.Resolve(document, source), field).Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RibbonKeepToggleReadsEffectiveStateAndAuthorsAnUndoableFalseOverride(bool together)
    {
        var document = new TextDocument { DefaultParagraph = ParagraphFormatting.Default with { KeepWithNext = true, KeepLinesTogether = true } };
        var source = new Paragraph("source"); document.Blocks.Add(source);
        var session = new DocumentEditingSession(); session.LoadDocument(document); var before = source.Formatting;
        (together ? session.Paragraphs.ToggleKeepLinesTogether([0]) : session.Paragraphs.ToggleKeepWithNext([0])).Should().BeTrue();
        var effective = DocumentParagraphFormattingResolver.Resolve(document, source);
        (together ? effective.KeepLinesTogether : effective.KeepWithNext).Should().BeFalse();
        (together ? source.Formatting.KeepLinesTogetherIsSet : source.Formatting.KeepWithNextIsSet).Should().BeTrue();
        session.Commands.Undo().Should().BeTrue(); source.Formatting.Should().Be(before);
        session.Commands.Redo().Should().BeTrue();
        effective = DocumentParagraphFormattingResolver.Resolve(document, source);
        (together ? effective.KeepLinesTogether : effective.KeepWithNext).Should().BeFalse();
    }

    private static ParagraphFormatting Format(string field, bool value, bool presence) => field switch
    {
        "pageBreakBefore" => ParagraphFormatting.Default with { PageBreakBefore = value, PageBreakBeforeIsSet = presence },
        "keepNext" => ParagraphFormatting.Default with { KeepWithNext = value, KeepWithNextIsSet = presence },
        "keepLines" => ParagraphFormatting.Default with { KeepLinesTogether = value, KeepLinesTogetherIsSet = presence },
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };
    private static bool Value(ParagraphFormatting p, string field) => field switch
    { "pageBreakBefore" => p.PageBreakBefore, "keepNext" => p.KeepWithNext, "keepLines" => p.KeepLinesTogether, _ => throw new ArgumentOutOfRangeException(nameof(field)) };
}
