using FreeW.App.Presentation.Documents;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class FreeWNewBlankDocumentFactoryTests
{
    [Fact]
    public void Native_policy_authors_document_defaults_and_keeps_style_and_paragraph_spacing_absent()
    {
        var document = FreeWNewBlankDocumentFactory.Create();
        var paragraph = document.Paragraphs.Single();

        document.DefaultRun.FontFamily.Should().Be("Aptos");
        document.DefaultRun.FontSizePt.Should().Be(12);
        document.DefaultParagraph.LineRule.Should().Be(LineSpacingRule.Multiple);
        document.DefaultParagraph.LineSpacing.Should().Be(278 / 240d);
        document.DefaultParagraph.LineHeightPt.Should().Be(0, "auto spacing is not exact 13.9pt leading");
        document.DefaultParagraph.LineSpacingIsSet.Should().BeTrue();
        document.DefaultParagraph.SpaceAfterPt.Should().Be(8);
        document.DefaultParagraph.SpaceAfterIsSet.Should().BeTrue();
        document.DefaultParagraph.SpaceBeforePt.Should().Be(0);
        document.DefaultParagraph.SpaceBeforeIsSet.Should().BeFalse();
        document.UseWordApplicationDefaultLineSpacing.Should().BeFalse();
        document.UseWordApplicationDefaultRunFormatting.Should().BeFalse();
        document.Styles["Normal"].IsDefault.Should().BeTrue();
        foreach (var raw in new[] { paragraph.Formatting, document.Styles["Normal"].Paragraph })
        {
            raw.LineSpacingIsSet.Should().BeFalse();
            raw.SpaceBeforeIsSet.Should().BeFalse();
            raw.SpaceAfterIsSet.Should().BeFalse();
        }
        var effective = DocumentFormattingProbePlanner.Resolve(document, paragraph, 0);
        effective.Run.FontFamily.Should().Be("Aptos");
        effective.Run.FontSizePt.Should().Be(12);
        effective.Paragraph.LineSpacing.Should().Be(278 / 240d);
        effective.Paragraph.LineSpacingIsSet.Should().BeTrue();
        effective.Paragraph.SpaceAfterPt.Should().Be(8);
        effective.Paragraph.SpaceAfterIsSet.Should().BeTrue();
        effective.Paragraph.SpaceBeforeIsSet.Should().BeFalse();
        paragraph.Runs.Should().BeEmpty();
        paragraph.StyleId.Should().BeNull();
    }

    [Fact]
    public void Native_page_policy_is_letter_with_one_inch_margins_and_compatibility_15()
    {
        var document = FreeWNewBlankDocumentFactory.Create();

        document.CompatibilityMode.Should().Be(15);
        document.Page.WidthPt.Should().Be(612);
        document.Page.HeightPt.Should().Be(792);
        document.Page.MarginLeftPt.Should().Be(72);
        document.Page.MarginRightPt.Should().Be(72);
        document.Page.MarginTopPt.Should().Be(72);
        document.Page.MarginBottomPt.Should().Be(72);
    }

    [Fact]
    public void Application_policy_does_not_change_generic_model_or_builtin_template_factories()
    {
        _ = FreeWNewBlankDocumentFactory.Create();
        var generic = TextDocument.CreateEmpty();
        var templateBlank = BuiltInDocumentTemplates.Find(BuiltInDocumentTemplates.BlankId)!.Create();

        foreach (var document in new[] { generic, templateBlank })
        {
            document.DefaultRun.FontFamily.Should().Be("Calibri");
            document.DefaultRun.FontSizePt.Should().Be(11);
            document.DefaultParagraph.Should().Be(ParagraphFormatting.Default);
            document.UseWordApplicationDefaultLineSpacing.Should().BeTrue();
            document.UseWordApplicationDefaultRunFormatting.Should().BeTrue();
            document.Styles["Normal"].IsDefault.Should().BeFalse();
        }
    }

    [Fact]
    public void Separate_native_documents_do_not_share_mutable_catalog_or_page_state()
    {
        var first = FreeWNewBlankDocumentFactory.Create();
        var second = FreeWNewBlankDocumentFactory.Create();
        first.Page.WidthPt = 400;
        first.Styles["Normal"].Paragraph = ParagraphFormatting.Default with { SpaceAfterPt = 20, SpaceAfterIsSet = true };
        first.Paragraphs.Single().Runs.Add(new Run("First only"));

        second.Page.WidthPt.Should().Be(612);
        second.PlainText.Should().BeEmpty();
        DocumentParagraphFormattingResolver.Resolve(second, second.Paragraphs.Single()).SpaceAfterPt.Should().Be(8);
    }
}
