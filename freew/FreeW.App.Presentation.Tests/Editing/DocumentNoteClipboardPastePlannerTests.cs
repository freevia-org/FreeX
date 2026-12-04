using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class DocumentNoteClipboardPastePlannerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheReferencedEmbeddedFaceDeterminesEligibility(bool changedReferencedFace)
    {
        var (source, paragraph, destination, target) = LiteralParagraph();
        paragraph.Runs[0].Formatting = paragraph.Runs[0].Formatting with { Bold = true };
        // These are resource identities for the pure policy, not fonts to load or render.
        source.EmbeddedFonts.Add(new EmbeddedFont("Clipboard font", [1, 2], [3, 4], [5, 6]));
        destination.EmbeddedFonts.Add(new EmbeddedFont("Clipboard font", [8, 9],
            changedReferencedFace ? [3, 7] : [3, 4]));
        var raw = paragraph.Runs[0].Formatting;

        var accepted = DocumentNoteClipboardPastePlanner.TryGetLiteralParagraph(
            source, destination, target, out var selected);

        accepted.Should().Be(!changedReferencedFace);
        if (accepted) selected.Should().BeSameAs(paragraph);
        paragraph.Runs[0].Formatting.Should().BeSameAs(raw);
        source.EmbeddedFonts[0].Regular.Should().Equal(1, 2);
        destination.EmbeddedFonts[0].Regular.Should().Equal(8, 9);
    }

    [Fact]
    public void AnUnreferencedForeignStyleDoesNotRejectAnIndependentLiteral()
    {
        var (source, paragraph, destination, target) = LiteralParagraph();
        source.Styles["UnusedForeign"] = new DocumentStyle
        {
            Id = "UnusedForeign", Name = "Unused foreign", Type = StyleType.Character,
            Run = new RunFormatting { FontFamily = "Untransferred font", FontSizePt = 99 },
        };

        DocumentNoteClipboardPastePlanner.TryGetLiteralParagraph(
            source, destination, target, out var selected).Should().BeTrue();

        selected.Should().BeSameAs(paragraph);
        paragraph.Runs[0].StyleId.Should().BeNull();
        destination.Styles.Should().NotContainKey("UnusedForeign");
    }

    [Fact]
    public void AFormattingRevisionIsAReferencedDependencyEvenWithoutATextRevision()
    {
        var (source, paragraph, destination, target) = LiteralParagraph();
        var revision = new FormatRevision(new RunFormatting { FontFamily = "Untransferred font" }, null, null);
        paragraph.Runs[0].FormatRevision = revision;
        paragraph.Runs[0].Revision.Should().Be(RevisionKind.None);

        DocumentNoteClipboardPastePlanner.TryGetLiteralParagraph(
            source, destination, target, out _).Should().BeFalse();

        paragraph.Runs[0].FormatRevision.Should().BeSameAs(revision);
        paragraph.PlainText.Should().Be("literal");
    }

    [Fact]
    public void AnAbsentSourceFaceCannotBeTreatedAsMatchingAnArbitraryDestinationFace()
    {
        var (source, paragraph, destination, target) = LiteralParagraph();
        paragraph.Runs[0].Formatting = paragraph.Runs[0].Formatting with { Bold = true };
        source.EmbeddedFonts.Add(new EmbeddedFont("Clipboard font", Regular: [1, 2]));
        destination.EmbeddedFonts.Add(new EmbeddedFont("Clipboard font", Regular: [8, 9], Bold: [3, 4]));

        DocumentNoteClipboardPastePlanner.TryGetLiteralParagraph(
            source, destination, target, out _).Should().BeFalse();

        paragraph.PlainText.Should().Be("literal");
    }

    [Theory]
    [InlineData("literal", false, true)]
    [InlineData("éΩ", false, true)]
    [InlineData("e\u0301Ω", false, true)]
    [InlineData("عربي", false, false)]
    [InlineData("漢字", false, false)]
    [InlineData("\U0002000B", false, false)]
    [InlineData("literal", true, false)]
    public void ScriptFontDefaultsMatterOnlyWhenTheTextUsesTheirScript(string text, bool rtl, bool accepted)
    {
        var (source, paragraph, destination, target) = LiteralParagraph();
        source.DefaultRun = source.DefaultRun with
        {
            ComplexScriptFontFamily = "Source complex font",
            EastAsiaFontFamily = "Source East Asian font",
        };
        paragraph.Runs[0].Text = text;
        paragraph.Runs[0].Formatting = paragraph.Runs[0].Formatting with { Rtl = rtl };
        var raw = paragraph.Runs[0].Formatting;

        DocumentNoteClipboardPastePlanner.TryGetLiteralParagraph(
            source, destination, target, out _).Should().Be(accepted);

        paragraph.Runs[0].Formatting.Should().BeSameAs(raw);
        source.DefaultRun.ComplexScriptFontFamily.Should().Be("Source complex font");
        source.DefaultRun.EastAsiaFontFamily.Should().Be("Source East Asian font");
        destination.DefaultRun.ComplexScriptFontFamily.Should().BeNull();
        destination.DefaultRun.EastAsiaFontFamily.Should().BeNull();
    }

    private static (TextDocument Source, Paragraph Paragraph, TextDocument Destination, Paragraph Target) LiteralParagraph()
    {
        var source = TextDocument.CreateEmpty(); source.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("literal", new RunFormatting { FontFamily = "Clipboard font", FontSizePt = 12 }));
        source.Blocks.Add(paragraph);
        var destination = TextDocument.CreateEmpty();
        var target = destination.Blocks.OfType<Paragraph>().Single();
        return (source, paragraph, destination, target);
    }
}
