using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class StyleNumberingLevelIndentTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Resolve_uses_numbering_indent_from_default_or_based_on_style(bool useDefault)
    {
        var document = TextDocument.CreateEmpty();
        document.Styles.Clear();
        document.Styles["Base"] = new DocumentStyle
        {
            Id = "Base", Name = "Base", IsDefault = useDefault,
            Paragraph = new ParagraphFormatting
            {
                ListKind = ListKind.Number, ListLevel = 1,
                ListLevelIndentLeftPt = 72, ListLevelFirstLineIndentPt = -18,
                IndentLeftPt = 12, IndentLeftIsSet = true,
                FirstLineIndentPt = -6, FirstLineIndentIsSet = true
            }
        };
        document.Styles["Child"] = new DocumentStyle
        {
            Id = "Child", Name = "Child", BasedOnStyleId = "Base",
            Paragraph = new ParagraphFormatting { SpaceAfterPt = 8, SpaceAfterIsSet = true }
        };
        var paragraph = new Paragraph
        {
            StyleId = useDefault ? null : "Child",
            Formatting = new ParagraphFormatting { SpaceBeforePt = 3, SpaceBeforeIsSet = true }
        };
        var resolved = DocumentParagraphFormattingResolver.Resolve(document, paragraph);
        resolved.ListKind.Should().Be(ListKind.Number);
        resolved.IndentLeftPt.Should().Be(72);
        resolved.FirstLineIndentPt.Should().Be(-18);

        paragraph.Formatting = paragraph.Formatting with
        {
            IndentLeftPt = 24, IndentLeftIsSet = true,
            FirstLineIndentPt = 0, FirstLineIndentIsSet = true
        };
        resolved = DocumentParagraphFormattingResolver.Resolve(document, paragraph);
        resolved.IndentLeftPt.Should().Be(24);
        resolved.FirstLineIndentPt.Should().Be(0);
    }
}
