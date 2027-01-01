using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.IO;
using System.Xml.Linq;

namespace FreeW.App.Presentation.Tests;

public sealed class TrackedHeaderFooterNumberingTests
{
    [Theory]
    [InlineData(HeaderFooterSlotKind.Header)]
    [InlineData(HeaderFooterSlotKind.Footer)]
    public void Tracked_decoration_keeps_numbering_through_undo_and_rejection(HeaderFooterSlotKind slot)
    {
        var document = TextDocument.CreateEmpty();
        document.Preserved.OriginalNumbering = XElement.Parse("""
            <w:numbering xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:abstractNum w:abstractNumId="1">
                <w:multiLevelType w:val="multilevel"/>
                <w:lvl w:ilvl="0"><w:start w:val="1"/><w:numFmt w:val="decimal"/>
                  <w:lvlText w:val="%1."/></w:lvl>
                <w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="decimal"/>
                  <w:lvlText w:val="%2."/></w:lvl>
              </w:abstractNum>
              <w:abstractNum w:abstractNumId="5">
                <w:multiLevelType w:val="multilevel"/>
                <w:lvl w:ilvl="1"><w:start w:val="1"/><w:numFmt w:val="chicago"/>
                  <w:lvlText w:val="Article %2."/><w:lvlJc w:val="left"/></w:lvl>
              </w:abstractNum>
              <w:num w:numId="1"><w:abstractNumId w:val="1"/></w:num>
              <w:num w:numId="12"><w:abstractNumId w:val="5"/></w:num>
            </w:numbering>
            """);
        var story = new HeaderFooter("Numbered");
        var paragraph = story.Paragraphs[0];
        var numbering = new PreservedNumbering(12, 1);
        paragraph.PreservedNumbering = numbering;
        HeaderFooterDialogPlanner.SetSlot(document.FinalSectionHeadersFooters, slot, story);
        document.TrackRevisions = true;
        var context = new TestContext(document);
        var command = new EditHeaderFooterModelParagraphCommand(
            document.FinalSectionHeadersFooters, slot, 0,
            p => p.Formatting = p.Formatting with { BorderIsSet = true, Border = new ParagraphBorder("#123456", 1) });

        command.Apply(context);
        Assert.Equal(numbering, paragraph.ParagraphFormatRevision!.PreviousPreservedNumbering);
        Assert.True(paragraph.ParagraphFormatRevision.HasPreviousNumberingState);

        using var stream = new MemoryStream();
        DocxWriter.Write(document, stream);
        stream.Position = 0;
        var reopened = DocxReader.Read(stream);
        var reopenedStory = HeaderFooterDialogPlanner.GetSlot(reopened.FinalSectionHeadersFooters, slot)!;
        var reopenedParagraph = reopenedStory.Paragraphs[0];
        var reopenedNumbering = reopenedParagraph.PreservedNumbering;
        Assert.NotNull(reopenedNumbering);
        Assert.Equal(reopenedNumbering, reopenedParagraph.ParagraphFormatRevision!.PreviousPreservedNumbering);
        TrackChanges.RejectAll(reopened);
        Assert.Equal(reopenedNumbering, reopenedParagraph.PreservedNumbering);
        Assert.Null(reopenedParagraph.Formatting.Border);

        command.Revert(context);
        Assert.Null(paragraph.ParagraphFormatRevision);
        Assert.Equal(numbering, paragraph.PreservedNumbering);
        command.Apply(context);
        TrackChanges.RejectAll(document);
        Assert.Null(paragraph.ParagraphFormatRevision);
        Assert.Equal(numbering, paragraph.PreservedNumbering);
        Assert.Null(paragraph.Formatting.Border);
    }

    private sealed class TestContext(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document { get; } = document;
    }
}
