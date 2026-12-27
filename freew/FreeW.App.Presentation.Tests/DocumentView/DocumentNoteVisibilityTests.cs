using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.DocumentView;

public sealed class DocumentNoteVisibilityTests
{
    [Fact]
    public void NoteText_ResolvesHiddenCharacterStyleAndItsBase()
    {
        var document = TextDocument.CreateEmpty();
        document.Styles["HiddenBase"] = new DocumentStyle
        {
            Id = "HiddenBase", Name = "Hidden Base", Type = StyleType.Character, Run = new RunFormatting { Hidden = true }
        };
        document.Styles["HiddenChild"] = new DocumentStyle
        {
            Id = "HiddenChild", Name = "Hidden Child", Type = StyleType.Character, BasedOnStyleId = "HiddenBase"
        };
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run("visible "));
        paragraph.Runs.Add(new Run("secret") { StyleId = "HiddenChild" });

        Assert.Equal("visible ", DocumentNoteRegionPlanner.ResolveVisiblePlainText(document, [paragraph]));
    }

    [Fact]
    public void NoteText_ResolvesHiddenDefaultParagraphStyle()
    {
        var document = TextDocument.CreateEmpty();
        document.Styles.Clear();
        document.Styles["DefaultHidden"] = new DocumentStyle
        {
            Id = "DefaultHidden", Name = "Default Hidden", Type = StyleType.Paragraph, IsDefault = true,
            Run = new RunFormatting { Hidden = true }
        };
        var paragraph = new Paragraph("secret");

        Assert.Equal(string.Empty, DocumentNoteRegionPlanner.ResolveVisiblePlainText(document, [paragraph]));
    }
}
