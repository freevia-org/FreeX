using System.IO;

namespace FreeW.Core.IO.Tests;

public class StyleRevisionRoundTripTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("OldStyle", false)]
    [InlineData(null, true)]
    [InlineData("OldStyle", true)]
    public void StyleOnlyChanges_RoundTripAndResolve(string? previousStyle, bool accept)
    {
        var document = new TextDocument { TrackRevisions = true };
        var paragraph = new Paragraph();
        paragraph.StyleId = previousStyle;
        var source = new Run("sample") { StyleId = previousStyle };
        var changed = new Run("sample") { StyleId = "NewStyle" };
        StyleFormattingRevisionPlanner.TrackRunChange(source, changed, document, "Editor", null);
        paragraph.Runs.Add(changed);
        document.Blocks.Add(paragraph);
        StyleFormattingRevisionPlanner.ApplyParagraphStyle(paragraph, "NewStyle", document, "Editor", null);

        using var stream = new MemoryStream();
        DocxWriter.Write(document, stream);
        stream.Position = 0;
        var reloaded = DocxReader.Read(stream);
        var reloadedParagraph = reloaded.Paragraphs.Single();
        var reloadedRun = reloadedParagraph.Runs.Single();
        reloadedRun.FormatRevision!.HasPreviousStyleId.Should().BeTrue();
        reloadedRun.FormatRevision.PreviousStyleId.Should().Be(previousStyle);
        reloadedParagraph.ParagraphFormatRevision!.HasPreviousStyleId.Should().BeTrue();
        reloadedParagraph.ParagraphFormatRevision.PreviousStyleId.Should().Be(previousStyle);

        var entries = RevisionList.Enumerate(reloaded).ToArray();
        entries.Should().HaveCount(2);
        foreach (var entry in entries)
            (accept ? RevisionList.Accept(reloaded, entry) : RevisionList.Reject(reloaded, entry)).Should().BeTrue();
        reloadedRun.StyleId.Should().Be(accept ? "NewStyle" : previousStyle);
        reloadedParagraph.StyleId.Should().Be(accept ? "NewStyle" : previousStyle);
        reloadedRun.FormatRevision.Should().BeNull();
        reloadedParagraph.ParagraphFormatRevision.Should().BeNull();
    }
}
