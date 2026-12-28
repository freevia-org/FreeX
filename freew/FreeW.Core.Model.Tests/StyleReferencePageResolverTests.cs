using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class StyleReferencePageResolverTests
{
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
