using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class StyleReferencePageResolverTests
{
    [Theory]
    [InlineData("n", "1")]
    [InlineData("w", "1.1")]
    public void HeaderNumberSwitch_UsesCurrentOrFullOutlineContext(string numberSwitch, string expected)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("Chapter") { StyleId = "Heading1" });
        document.Blocks.Add(new Paragraph("Section") { StyleId = "Heading2" });
        var field = new ComplexField($" STYLEREF 2 \\{numberSwitch} ");

        Assert.Equal(expected, StyleReferencePageResolver.Resolve(document, field, 0, [0, 0], "cached"));
    }

    [Theory]
    [InlineData(0, false, "First")]
    [InlineData(0, true, "Second")]
    [InlineData(1, false, "Second")]
    [InlineData(1, true, "Second")]
    [InlineData(2, false, "Third")]
    [InlineData(3, false, "Third")]
    public void HeaderStyleRef_SearchesCurrentPageThenBackThenForward(int page, bool last, string expected)
    {
        var document = CreateDocument();
        var field = new ComplexField(last ? @" STYLEREF 1 \l " : " STYLEREF 1 ");

        var result = StyleReferencePageResolver.Resolve(document, field, page, [0, 0, 1, 2, 3], "cached");

        Assert.Equal(expected, result);
        Assert.Equal("First", ((Paragraph)document.Blocks[0]).PlainText);
    }

    [Fact]
    public void BeforeFirstMatch_SearchesForward()
    {
        var document = CreateDocument();
        Assert.Equal("First", StyleReferencePageResolver.Resolve(
            document, new ComplexField(@" STYLEREF ""Heading 1"" "), 0, [1, 1, 2, 3, 4], "cached"));
    }

    [Fact]
    public void UnknownPageOrLockedField_PreservesCachedResult()
    {
        var document = CreateDocument();
        var field = new ComplexField(" STYLEREF 1 ");
        Assert.Equal("cached", StyleReferencePageResolver.Resolve(document, field, 1, [0, -1, 1, 2, 3], "cached"));
        Assert.Equal("cached", StyleReferencePageResolver.Resolve(document, field, 1, [0], "cached"));
        Assert.Equal("cached", StyleReferencePageResolver.Resolve(document, field.WithLock(true), 1, [0, 0, 1, 2, 3], "cached"));
    }

    [Theory]
    [InlineData(1, false, "First")]
    [InlineData(2, false, "First")]
    [InlineData(2, true, "Second")]
    [InlineData(3, false, "Second")]
    [InlineData(4, false, "Second")]
    [InlineData(5, false, "Third")]
    public void HeaderStyleRef_SearchesEveryPageOfASpanningParagraph(int page, bool last, string expected)
    {
        var field = new ComplexField(last ? @" STYLEREF 1 \l " : " STYLEREF 1 ");
        StyleReferencePageSpan[] spans = [new(0, 2), new(2, 3), new(3, 3), new(5, 5), new(5, 5)];

        Assert.Equal(expected, StyleReferencePageResolver.Resolve(CreateDocument(), field, page, spans, "cached"));
    }

    [Fact]
    public void InvalidSpanningLayout_PreservesCachedResult()
    {
        StyleReferencePageSpan[] spans = [new(2, 1), new(2, 3), new(3, 3), new(5, 5), new(5, 5)];
        Assert.Equal("cached", StyleReferencePageResolver.Resolve(
            CreateDocument(), new ComplexField(" STYLEREF 1 "), 2, spans, "cached"));
    }

    private static TextDocument CreateDocument()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("First") { StyleId = "Heading1" });
        document.Blocks.Add(new Paragraph("Second") { StyleId = "Heading1" });
        document.Blocks.Add(new Paragraph("Body"));
        document.Blocks.Add(new Paragraph("Third") { StyleId = "Heading1" });
        document.Blocks.Add(new Paragraph("End"));
        return document;
    }
}
