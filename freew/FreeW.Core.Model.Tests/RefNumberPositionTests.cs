namespace FreeW.Core.Model.Tests;

public class RefNumberPositionTests
{
    [Theory]
    [InlineData("n", false, "1) above")]
    [InlineData("n", true, "1) below")]
    [InlineData("w", false, "1 above")]
    [InlineData("w", true, "1 below")]
    public void NumberAndPosition_ComposeBothSwitches(string numberSwitch, bool fieldFirst, string expected)
    {
        var doc = new TextDocument();
        var target = new Paragraph("Target")
        {
            BookmarkName = "target",
            StyleId = "Heading1",
            Formatting = ParagraphFormatting.Default with { ListKind = ListKind.Number }
        };
        var field = Run.ComplexFieldRun($" REF target \\{numberSwitch} \\p \\h ", "stale");
        var reference = new Paragraph();
        reference.Runs.Add(field);
        doc.Blocks.Add(fieldFirst ? reference : target);
        doc.Blocks.Add(fieldFirst ? target : reference);
        ComplexFieldEngine.Recompute(doc, fieldFirst ? 0 : 1, field).Should().Be(expected);
    }

    [Fact]
    public void NumberAndPosition_UnresolvedNumberKeepsEntireCachedResult()
    {
        var doc = new TextDocument();
        doc.Blocks.Add(new Paragraph("Not numbered") { BookmarkName = "target" });
        var field = Run.ComplexFieldRun(@" REF target \n \p ", "cached number above");
        var paragraph = new Paragraph();
        paragraph.Runs.Add(field);
        doc.Blocks.Add(paragraph);
        ComplexFieldEngine.Recompute(doc, 1, field).Should().Be("cached number above");
    }
}
