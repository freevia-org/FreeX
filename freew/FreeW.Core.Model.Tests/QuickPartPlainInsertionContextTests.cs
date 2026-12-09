using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class QuickPartPlainInsertionContextTests
{
    [Theory]
    [InlineData("ONE\nTWO", "ONE|TWO")]
    [InlineData("\nONE\n\n", "|ONE||")]
    [InlineData("ONE\r\nTWO\rTHREE", "ONE|TWO|THREE")]
    public void ActualVariableTextCreatesOnlyItsExplicitParagraphBreaks(string text, string expected)
    {
        var document = Source(); var paragraph = (Paragraph)document.Blocks[0];
        paragraph.Formatting = new ParagraphFormatting { SpaceAfterPt = 9, SpaceAfterIsSet = true };
        paragraph.MarkFormatting = null;
        var raw = new RunFormatting { FontFamily = "Face", FontSizePt = 17, Italic = true };
        QuickPartPlainInsertionContext.TryCapture(document, paragraph, raw, null, out var context, out var captureIssues).Should().BeTrue();
        captureIssues.Should().BeEmpty(); paragraph.PlainText.Should().Be("ORIGINAL");
        context!.TryCreateContent(text, out var content, out var issues).Should().BeTrue(); issues.Should().BeEmpty();
        var actual = content!.Materialize(); var lines = expected.Split('|');
        actual.Document.Paragraphs.Select(p => p.PlainText).Should().Equal(lines);
        actual.SelectedMarks.Should().HaveCount(lines.Length);
        for (var index = 0; index < lines.Length; index++)
        {
            var value = actual.Document.Paragraphs.ElementAt(index);
            value.Formatting.SpaceAfterPt.Should().Be(9); value.Runs.Should().ContainSingle();
            value.Runs[0].Formatting.Should().Be(raw);
            if (index + 1 < lines.Length)
            {
                actual.SelectedMarks[index].Should().NotBeNull();
                actual.SelectedMarks[index]!.Formatting.Should().BeNull();
            }
            else actual.SelectedMarks[index].Should().BeNull();
        }
        paragraph.PlainText.Should().Be("ORIGINAL"); document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
    }

    [Fact]
    public void ContextAndEveryMaterializationOwnTheirStyleFontAndParagraphValues()
    {
        var document = Source(); var paragraph = (Paragraph)document.Blocks[0];
        var style = new DocumentStyle { Id = "Case", Name = "Case", Type = StyleType.Character,
            Run = new RunFormatting { Underline = true } }; document.Styles.Add(style.Id, style);
        var bytes = new byte[] { 1, 2, 3 }; document.EmbeddedFonts.Add(new EmbeddedFont("Face", bytes, null, null, null));
        paragraph.Formatting = new ParagraphFormatting { SpaceAfterPt = 7 };
        var raw = new RunFormatting { FontFamily = "Face", FontSizePt = 14 };
        QuickPartPlainInsertionContext.TryCapture(document, paragraph, raw, "Case", out var context, out _).Should().BeTrue();
        bytes[0] = 9; document.Styles["Case"] = new DocumentStyle(style) { Run = new RunFormatting { Bold = true } };
        paragraph.Formatting = new ParagraphFormatting { SpaceAfterPt = 33 };
        context!.TryCreateContent("NEW", out var content, out _).Should().BeTrue();
        var first = content!.Materialize(); first.Document.Styles["Case"].Run.Underline.Should().BeTrue();
        first.Document.EmbeddedFonts.Single().Regular.Should().Equal(1, 2, 3);
        first.Document.Paragraphs.Single().Formatting.SpaceAfterPt.Should().Be(7);
        first.Document.EmbeddedFonts.Single().Regular![0] = 42; first.Document.Styles.Clear();
        context.TryCreateContent("OTHER", out var again, out _).Should().BeTrue();
        again!.Materialize().Document.EmbeddedFonts.Single().Regular.Should().Equal(1, 2, 3);
        again.Materialize().Document.Styles["Case"].Run.Underline.Should().BeTrue();
        document.EmbeddedFonts.Single().Regular![0].Should().Be(9); paragraph.Formatting.SpaceAfterPt.Should().Be(33);
    }

    [Fact]
    public void EmptyAndMalformedTextNeverProduceAFragmentOrMutateTheSource()
    {
        var document = Source(); var paragraph = (Paragraph)document.Blocks[0];
        QuickPartPlainInsertionContext.TryCapture(document, paragraph, RunFormatting.Default, null, out var context, out _).Should().BeTrue();
        context!.TryCreateContent(string.Empty, out var empty, out var emptyIssues).Should().BeFalse();
        empty.Should().BeNull(); emptyIssues.Should().BeEmpty();
        context.TryCreateContent("BAD\uD800", out var malformed, out var invalid).Should().BeFalse();
        malformed.Should().BeNull(); invalid.Should().NotBeEmpty();
        paragraph.PlainText.Should().Be("ORIGINAL"); document.Styles.Should().BeEmpty();
    }

    [Fact]
    public void MissingOrdinaryOrUnknownPendingStyleIsNeverInvented()
    {
        var document = Source(); var paragraph = (Paragraph)document.Blocks[0];
        foreach (var pending in new[] { false, true })
        {
            QuickPartPlainInsertionContext.TryCapture(document, paragraph, RunFormatting.Default, "UnknownStyle",
                out var context, out var issues, includeMissingBuiltInStyle: pending).Should().BeFalse();
            context.Should().BeNull(); issues.Should().Contain(issue => issue.Kind == QuickPartRichIssueKind.MissingResource);
        }
        document.Styles.Should().BeEmpty(); paragraph.PlainText.Should().Be("ORIGINAL");
    }

    [Fact]
    public void ExplicitPendingBuiltInPlanningIsDetachedAndCannotSeedTheCanonicalCatalog()
    {
        var document = Source(); var paragraph = (Paragraph)document.Blocks[0];
        QuickPartPlainInsertionContext.TryCapture(document, paragraph, new RunFormatting { Italic = true }, "Strong",
            out var context, out _, includeMissingBuiltInStyle: true).Should().BeTrue();
        document.Styles.Should().BeEmpty();
        context!.TryCreateContent("FIRST\nSECOND", out var content, out _).Should().BeTrue();
        var materialized = content!.Materialize().Document;
        materialized.Styles["Strong"].Run.Bold.Should().BeTrue();
        foreach (var value in materialized.Paragraphs)
        {
            value.Runs[0].StyleId.Should().Be("Strong");
            RunStyleCascade.Resolve(materialized, value, value.Runs[0]).Italic.Should().BeTrue();
            RunStyleCascade.Resolve(materialized, value, value.Runs[0]).Bold.Should().BeTrue();
        }
        document.Styles.Should().BeEmpty(); paragraph.PlainText.Should().Be("ORIGINAL");
    }

    [Fact]
    public void FrozenTypographyCannotAuthorizeAChangedOriginalBodyTarget()
    {
        var document = Source(); var paragraph = (Paragraph)document.Blocks[0];
        QuickPartBodyInsertTarget.TryCapture(document, 0, 2, 0, 4, out var target, out _).Should().BeTrue();
        QuickPartPlainInsertionContext.TryCapture(document, paragraph, RunFormatting.Default, null, out var context, out _).Should().BeTrue();
        paragraph.Formatting = new ParagraphFormatting { SpaceAfterPt = 31 };
        context!.TryCreateContent("NEW\nLINES", out var content, out _).Should().BeTrue();
        QuickPartBodyInsertCommand.TryPrepare(target!, content!, out var command, out var refusal).Should().BeFalse();
        command.Should().BeNull(); refusal.Should().NotBeNull();
        document.Blocks[0].Should().BeSameAs(paragraph); paragraph.PlainText.Should().Be("ORIGINAL");
        paragraph.Formatting.SpaceAfterPt.Should().Be(31); document.Styles.Should().BeEmpty();
    }

    private static TextDocument Source()
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Styles.Clear();
        document.DefaultRun = new RunFormatting { FontFamily = "Face", FontSizePt = 12 };
        document.Blocks.Add(new Paragraph("ORIGINAL")); return document;
    }
}
