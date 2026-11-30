using FreeW.Core.Model;

namespace FreeW.App.Presentation.Documents;

/// <summary>
/// The application's native blank-document policy. Imported documents and selected templates retain
/// their own formatting; generic model creation does not select an application or Office version.
/// </summary>
public static class FreeWNewBlankDocumentFactory
{
    public static TextDocument Create()
    {
        var document = TextDocument.CreateEmpty();
        document.DefaultRun = new RunFormatting { FontFamily = "Aptos", FontSizePt = 12 };
        document.DefaultParagraph = ParagraphFormatting.Default with
        {
            LineRule = LineSpacingRule.Multiple,
            LineSpacing = 278 / 240d,
            LineSpacingIsSet = true,
            SpaceBeforePt = 0,
            SpaceBeforeIsSet = false,
            SpaceAfterPt = 8,
            SpaceAfterIsSet = true,
        };
        document.UseWordApplicationDefaultLineSpacing = false;
        document.UseWordApplicationDefaultRunFormatting = false;
        document.CompatibilityMode = 15;
        document.Page.WidthPt = 612;
        document.Page.HeightPt = 792;
        document.Page.MarginLeftPt = document.Page.MarginRightPt = 72;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = 72;

        // Normal and the first paragraph own no spacing. The document default supplies the effective
        // 8pt gap; zero here represents absence rather than a direct zero-spacing override.
        var absentSpacing = ParagraphFormatting.Default with { SpaceAfterPt = 0 };
        document.Styles["Normal"] = new DocumentStyle(document.Styles["Normal"])
        {
            IsDefault = true,
            Paragraph = absentSpacing,
        };
        document.Paragraphs.Single().Formatting = absentSpacing;
        return document;
    }
}
