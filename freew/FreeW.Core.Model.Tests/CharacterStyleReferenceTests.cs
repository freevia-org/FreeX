using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class CharacterStyleReferenceTests
{
    private static TextDocument CreateDocument()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Styles["Term"] = new DocumentStyle { Id = "Term", Name = "Dictionary Term", Type = StyleType.Character };
        return document;
    }

    private static Run Term(string text) => new(text) { StyleId = "Term" };

    [Fact]
    public void BodySearchesAroundFieldWithinParagraphAndJoinsAdjacentStyledRuns()
    {
        var document = CreateDocument();
        var paragraph = new Paragraph();
        var field = Run.ComplexFieldRun(" STYLEREF \"Dictionary Term\" ", "cached");
        paragraph.Runs.Add(Term("alpha"));
        paragraph.Runs.Add(Term("bet"));
        paragraph.Runs.Add(new Run(" "));
        paragraph.Runs.Add(field);
        paragraph.Runs.Add(new Run(" "));
        paragraph.Runs.Add(Term("next"));
        document.Blocks.Add(paragraph);

        Assert.Equal("alphabet", ComplexFieldEngine.Recompute(document, 0, field));
    }

    [Theory]
    [InlineData(false, "first")]
    [InlineData(true, "last")]
    public void HeaderSelectsFirstOrLastCharacterStyleOnPage(bool last, string expected)
    {
        var document = CreateDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Term("first"));
        paragraph.Runs.Add(new Run(" between "));
        paragraph.Runs.Add(Term("last"));
        document.Blocks.Add(paragraph);
        var field = new ComplexField(last ? @" STYLEREF Term \l " : " STYLEREF Term ");

        Assert.Equal(expected, StyleReferencePageResolver.Resolve(document, field, 0, [0], "cached"));
        Assert.Equal("cached", StyleReferencePageResolver.Resolve(document, field, 0,
            [new StyleReferencePageSpan(0, 1)], "cached"));
    }

    [Theory]
    [InlineData(true, "above")]
    [InlineData(false, "below")]
    public void PositionSwitch_UsesCharacterStyleLocation(bool before, string expected)
    {
        var document = CreateDocument();
        var paragraph = new Paragraph();
        var field = Run.ComplexFieldRun(@" STYLEREF Term \p ", "cached");
        if (before) paragraph.Runs.Add(Term("term"));
        paragraph.Runs.Add(field);
        if (!before) paragraph.Runs.Add(Term("term"));
        document.Blocks.Add(paragraph);

        Assert.Equal(expected, ComplexFieldEngine.Recompute(document, 0, field));
    }

    [Theory]
    [InlineData(true, "above")]
    [InlineData(false, "below")]
    public void PositionSwitch_UsesParagraphStyleLocation(bool before, string expected)
    {
        var document = CreateDocument();
        var heading = new Paragraph("Heading") { StyleId = "Heading1" };
        var field = Run.ComplexFieldRun(@" STYLEREF 1 \p ", "cached");
        var paragraph = new Paragraph();
        paragraph.Runs.Add(field);
        document.Blocks.Add(before ? heading : paragraph);
        document.Blocks.Add(before ? paragraph : heading);

        Assert.Equal(expected, ComplexFieldEngine.Recompute(document, before ? 1 : 0, field));
    }
}
