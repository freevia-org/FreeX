using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentParagraphDocumentDefaultsCascadeTests
{
    [Theory]
    [InlineData(278, false)]
    [InlineData(278, true)]
    [InlineData(276, false)]
    [InlineData(276, true)]
    public void Absent_default_style_and_direct_spacing_inherit_authored_document_defaults(int line, bool otherDirectFormatting)
    {
        var document = WithDefaults(line);
        var rawStyle = ParagraphFormatting.Default;
        document.Styles["Normal"] = new DocumentStyle
        {
            Id = "Normal", Name = "Normal", IsDefault = true, Paragraph = rawStyle,
        };
        var paragraph = new Paragraph
        {
            Formatting = otherDirectFormatting
                ? ParagraphFormatting.Default with { Alignment = TextAlignment.Center }
                : ParagraphFormatting.Default,
        };
        var rawDirect = paragraph.Formatting;

        AssertDefaults(DocumentParagraphFormattingResolver.Resolve(document, paragraph), line);
        document.Styles["Normal"].Paragraph.Should().Be(rawStyle);
        paragraph.Formatting.Should().Be(rawDirect, "resolution does not author direct properties");
    }

    [Theory]
    [InlineData(278)]
    [InlineData(276)]
    public void Absent_ancestor_chain_preserves_document_defaults_and_style_intrinsics(int line)
    {
        var document = WithDefaults(line);
        document.Styles["Base"] = new DocumentStyle
        {
            Id = "Base", Name = "Base",
            Paragraph = ParagraphFormatting.Default with { KeepWithNext = true },
        };
        document.Styles["Child"] = new DocumentStyle
        {
            Id = "Child", Name = "Child", BasedOnStyleId = "Base",
            Paragraph = ParagraphFormatting.Default with { IndentLeftPt = 18 },
        };

        var resolved = DocumentParagraphFormattingResolver.Resolve(document, new Paragraph { StyleId = "Child" });

        AssertDefaults(resolved, line);
        resolved.KeepWithNext.Should().BeTrue();
        resolved.IndentLeftPt.Should().Be(18);
    }

    [Theory]
    [InlineData(240, false)]
    [InlineData(276, false)]
    [InlineData(240, true)]
    [InlineData(276, true)]
    public void Authored_style_or_direct_line_rule_overrides_document_default(int line, bool direct)
    {
        var document = WithDefaults(278);
        var authored = ParagraphFormatting.Default with { LineSpacing = line / 240d, LineSpacingIsSet = true };
        document.Styles["Normal"] = new DocumentStyle
        {
            Id = "Normal", Name = "Normal", IsDefault = true,
            Paragraph = direct ? ParagraphFormatting.Default : authored,
        };
        var paragraph = new Paragraph { Formatting = direct ? authored : ParagraphFormatting.Default };

        var resolved = DocumentParagraphFormattingResolver.Resolve(document, paragraph);

        resolved.LineSpacing.Should().Be(line / 240d);
        resolved.LineSpacingIsSet.Should().BeTrue();
        resolved.SpaceAfterPt.Should().Be(8);
        resolved.SpaceAfterIsSet.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_276_remains_distinct_from_an_implicit_115_placeholder(bool styled)
    {
        var document = TextDocument.CreateEmpty();
        document.DefaultParagraph = ParagraphFormatting.Default with { LineSpacingIsSet = true };
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", IsDefault = styled };

        var resolved = DocumentParagraphFormattingResolver.Resolve(document, new Paragraph());

        resolved.LineSpacing.Should().Be(1.15);
        resolved.LineSpacingIsSet.Should().BeTrue();
        ImportedWordLineSpacingPlanner.UsesApplicationDefaultLineSpacing(document, resolved).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Empty_or_run_only_authoritative_defaults_do_not_invent_a_line_rule(bool styled)
    {
        var document = TextDocument.CreateEmpty();
        document.UseWordApplicationDefaultLineSpacing = false;
        document.DefaultParagraph = ParagraphFormatting.Default with { SpaceAfterPt = 0 };
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", IsDefault = styled };

        var resolved = DocumentParagraphFormattingResolver.Resolve(document, new Paragraph());

        resolved.LineSpacing.Should().Be(1.15, "this is an absent model placeholder, not authored 276");
        resolved.LineSpacingIsSet.Should().BeFalse();
        ImportedWordLineSpacingPlanner.UsesApplicationDefaultLineSpacing(document, resolved).Should().BeFalse(
            "the authoritative empty document-default root selects native specification-single behavior");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Legacy_programmatic_nondefault_values_remain_usable_without_presence_flags(bool styled)
    {
        var document = TextDocument.CreateEmpty();
        var legacy = ParagraphFormatting.Default with { LineSpacing = 2, SpaceAfterPt = 10 };
        document.Styles["Legacy"] = new DocumentStyle { Id = "Legacy", Name = "Legacy", Paragraph = legacy };
        var paragraph = new Paragraph
        {
            StyleId = styled ? "Legacy" : null,
            Formatting = styled ? ParagraphFormatting.Default : legacy,
        };

        var resolved = DocumentParagraphFormattingResolver.Resolve(document, paragraph);

        resolved.LineSpacing.Should().Be(2);
        resolved.LineSpacingIsSet.Should().BeFalse();
        resolved.SpaceAfterPt.Should().Be(10);
        resolved.SpaceAfterIsSet.Should().BeFalse();
    }

    [Theory]
    [InlineData(240)]
    [InlineData(276)]
    public void Inherited_numeric_paragraph_line_does_not_override_an_authored_style(int line)
    {
        var document = WithDefaults(278);
        document.Styles["Explicit"] = new DocumentStyle
        {
            Id = "Explicit", Name = "Explicit",
            Paragraph = ParagraphFormatting.Default with { LineSpacing = line / 240d, LineSpacingIsSet = true },
        };
        var paragraph = new Paragraph
        {
            StyleId = "Explicit",
            Formatting = document.DefaultParagraph with { LineSpacingIsSet = false },
        };

        var resolved = DocumentParagraphFormattingResolver.Resolve(document, paragraph);

        resolved.LineSpacing.Should().Be(line / 240d);
        resolved.LineSpacingIsSet.Should().BeTrue();
    }

    [Fact]
    public void Inherited_numeric_paragraph_line_retains_document_default_presence()
    {
        var document = WithDefaults(278);
        document.Styles["Normal"] = new DocumentStyle { Id = "Normal", Name = "Normal", IsDefault = true };
        var paragraph = new Paragraph { Formatting = document.DefaultParagraph with { LineSpacingIsSet = false } };

        var resolved = DocumentParagraphFormattingResolver.Resolve(document, paragraph);

        resolved.LineSpacing.Should().Be(278 / 240d);
        resolved.LineSpacingIsSet.Should().BeTrue();
    }

    [Fact]
    public void Generic_native_model_defaults_and_run_formatting_remain_unchanged()
    {
        var document = TextDocument.CreateEmpty();
        var paragraph = document.Paragraphs.Single();

        DocumentParagraphFormattingResolver.Resolve(document, paragraph).Should().Be(ParagraphFormatting.Default);
        document.UseWordApplicationDefaultLineSpacing.Should().BeTrue();
        document.UseWordApplicationDefaultRunFormatting.Should().BeTrue();
        document.DefaultRun.FontFamily.Should().Be("Calibri");
        document.DefaultRun.FontSizePt.Should().Be(11);
        document.DefaultParagraph.LineSpacing.Should().Be(1.15);
        document.DefaultParagraph.LineSpacingIsSet.Should().BeFalse();
        DocumentRunFormattingResolver.Resolve(document, paragraph, RunFormatting.Default).Should().Be(document.DefaultRun);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Authored_style_or_direct_spacing_axes_override_only_their_document_axes(bool direct)
    {
        var document = WithDefaults(278);
        var authored = ParagraphFormatting.Default with
        {
            SpaceBeforePt = 3, SpaceBeforeIsSet = true,
            SpaceAfterPt = 0, SpaceAfterIsSet = true,
        };
        document.Styles["Normal"] = new DocumentStyle
        {
            Id = "Normal", Name = "Normal", IsDefault = true,
            Paragraph = direct ? ParagraphFormatting.Default : authored,
        };

        var resolved = DocumentParagraphFormattingResolver.Resolve(document,
            new Paragraph { Formatting = direct ? authored : ParagraphFormatting.Default });

        resolved.SpaceBeforePt.Should().Be(3);
        resolved.SpaceBeforeIsSet.Should().BeTrue();
        resolved.SpaceAfterPt.Should().Be(0);
        resolved.SpaceAfterIsSet.Should().BeTrue();
        resolved.LineSpacing.Should().Be(278 / 240d);
        resolved.LineSpacingIsSet.Should().BeTrue();
    }

    private static TextDocument WithDefaults(int line)
    {
        var document = TextDocument.CreateEmpty();
        document.DefaultParagraph = ParagraphFormatting.Default with
        {
            LineSpacing = line / 240d, LineSpacingIsSet = true,
            SpaceBeforePt = 0, SpaceBeforeIsSet = true,
            SpaceAfterPt = 8, SpaceAfterIsSet = true,
        };
        return document;
    }

    private static void AssertDefaults(ParagraphFormatting formatting, int line)
    {
        formatting.LineSpacing.Should().Be(line / 240d);
        formatting.LineSpacingIsSet.Should().BeTrue();
        formatting.SpaceBeforePt.Should().Be(0);
        formatting.SpaceBeforeIsSet.Should().BeTrue();
        formatting.SpaceAfterPt.Should().Be(8);
        formatting.SpaceAfterIsSet.Should().BeTrue();
    }
}
