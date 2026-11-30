using Avalonia;
using Avalonia.Headless;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewParagraphAfterBoundaryTests
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
    private const double Scale = 4d / 3;

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task FinalAfterAtAnExactlyFilledFrameDoesNotCreateABlankPage(bool shaped) => Run(() =>
    {
        var document = Document(shaped); var original = ((Paragraph)document.Blocks[0]).Formatting;
        var view = Layout(document); var glyphs = view.GetPlacedForBlock(0);
        glyphs.Select(glyph => glyph.Y).Distinct().Should().HaveCount(6);
        glyphs.Should().OnlyContain(glyph => Math.Abs(glyph.LineHeight - 12 * Scale) < .001);
        glyphs.Max(glyph => glyph.Y + glyph.LineHeight).Should()
            .BeApproximately(view.RenderedPageOriginForTest(0).Y + (144 - 36) * Scale, .001);
        view.PageCount.Should().Be(1, "all six exact12pt lines occupy the authored72pt frame; after spacing has no glyph or following line");
        ((Paragraph)document.Blocks[0]).Formatting.Should().Be(original);
    });

    [Theory]
    [InlineData(false, 1)] [InlineData(true, 1)]
    [InlineData(false, 2)] [InlineData(true, 2)]
    public Task AfterAtAFullSlotDoesNotLeadTheFollowingPageOrColumn(bool shaped, int columns) => Run(() =>
    {
        var document = Document(shaped); document.Page.ColumnCount = columns; document.Page.ColumnSpacingPt = 18;
        document.Blocks.Add(Paragraph(shaped ? "next😀" : "next", 0));
        var view = Layout(document); var first = view.GetPlacedForBlock(0)[0]; var next = view.GetPlacedForBlock(1)[0];
        view.PageCount.Should().Be(columns == 1 ? 2 : 1);
        next.Y.Should().BeApproximately(columns == 1
            ? view.RenderedPageOriginForTest(1).Y + 36 * Scale : first.Y, .001,
            "paragraph-after belongs to the completed slot, rather than leading the following slot");
        if (columns == 2) next.X.Should().BeApproximately(view.LayoutColumnBand(1).Left, .001);
    });

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task OrdinaryWithinPageAfterSpacingIsRetained(bool shaped) => Run(() =>
    {
        var document = Document(shaped); document.Blocks.Clear();
        document.Blocks.Add(Paragraph(shaped ? "first😀" : "first", 10));
        document.Blocks.Add(Paragraph(shaped ? "next😀" : "next", 0));
        var view = Layout(document);
        (view.GetPlacedForBlock(1)[0].Y - view.GetPlacedForBlock(0)[0].Y).Should().BeApproximately(22 * Scale, .001);
        view.PageCount.Should().Be(1);
    });

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public Task AfterOverflowFromOneTwipOfRemainingSpaceEndsAtTheSameBoundary(bool shaped) => Run(() =>
    {
        var document = Document(shaped); document.Page.HeightPt = 144.05;
        var view = Layout(document);
        view.GetPlacedForBlock(0).Select(glyph => glyph.Y).Distinct().Should().HaveCount(6);
        view.PageCount.Should().Be(1);
    });

    private static TextDocument Document(bool shaped)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear();
        document.DefaultRun = RunFormatting.Default with { FontFamily = "Arial", FontSizePt = 11 };
        document.Page.WidthPt = 360; document.Page.HeightPt = 144;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = document.Page.MarginLeftPt = document.Page.MarginRightPt = 36;
        document.Blocks.Add(Paragraph(string.Join("\n", Enumerable.Repeat(shaped ? "line😀" : "line", 6)), 10));
        return document;
    }
    private static Paragraph Paragraph(string text, double after) => new(text) { Formatting = new ParagraphFormatting
    { LineRule = LineSpacingRule.Exact, LineHeightPt = 12, LineSpacingIsSet = true,
        SpaceBeforePt = 0, SpaceBeforeIsSet = true, SpaceAfterPt = after, SpaceAfterIsSet = true } };
    private static DocumentView Layout(TextDocument document)
    { var view = new DocumentView(); view.LoadDocument(document); view.Measure(new Size(900, 3000)); return view; }
    private static Task Run(Action action) => Session.Dispatch(action, CancellationToken.None);
}
