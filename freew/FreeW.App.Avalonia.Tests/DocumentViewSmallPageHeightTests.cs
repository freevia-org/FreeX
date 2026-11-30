using System.Reflection;
using Avalonia;
using Avalonia.Headless;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewSmallPageHeightTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(240, 1, false)]
    [InlineData(240, 2, false)]
    [InlineData(240, 1, true)]
    [InlineData(240, 2, true)]
    [InlineData(299, 1, false)]
    [InlineData(299, 2, false)]
    [InlineData(300, 1, false)]
    [InlineData(300, 2, false)]
    [InlineData(301, 1, false)]
    [InlineData(301, 2, false)]
    [InlineData(360, 2, false)]
    [InlineData(792, 1, false)]
    [InlineData(792, 2, false)]
    public Task BodyLineBoxesFitTheAuthoredHeightAndRetainEverySourceLabel(double heightPt, int columns, bool collapsed) => Session.Dispatch(() =>
    {
        var document = Document(heightPt, columns, collapsed);
        var original = document.Blocks.ToArray();
        var view = new DocumentView();
        view.LoadDocument(document);
        view.Measure(new Size(900, 5000));
        var surface = (DocumentViewSurfacePlan)typeof(DocumentView)
            .GetField("_surfacePlan", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
        var capacity = (heightPt - 72) * 4 / 3;
        var linesPerColumn = (int)Math.Floor((heightPt - 72) / 12);

        surface.TextAreaHeightDip.Should().BeApproximately(capacity, 0.000001);
        for (var block = 0; block < 40; block++)
        {
            var glyph = view.GetPlacedForBlock(block).First();
            var page = surface.PageIndexFromPageSpaceY(glyph.Y);
            page.Should().Be(block / (linesPerColumn * columns));
            var bodyTop = glyph.Y - surface.PageTopDip(page) - surface.MarginTopDip;
            bodyTop.Should().BeGreaterThanOrEqualTo(-0.000001);
            (bodyTop + 16).Should().BeLessThanOrEqualTo(capacity + 0.000001);
        }
        var pdf = view.BuildPdfContent();
        var expected = original.Cast<Paragraph>().Select(p => p.PlainText).Order(StringComparer.Ordinal);
        pdf.Pages.SelectMany(p => p.Ops).OfType<PdfText>().Select(t => t.Text).Order(StringComparer.Ordinal)
            .Should().Equal(expected);
        if (!collapsed)
            foreach (var text in pdf.Pages.SelectMany(p => p.Ops).OfType<PdfText>())
                (heightPt - text.Y).Should().BeInRange(36, heightPt - 36);
        view.BuildPdfContent().Pages.Count.Should().Be(pdf.Pages.Count);
        document.Blocks.Should().Equal(original);
        document.Page.HeightPt.Should().Be(heightPt);
    }, CancellationToken.None);

    private static TextDocument Document(double heightPt, int columns, bool collapsed)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.DefaultRun = document.DefaultRun with { FontFamily = "Arial", FontSizePt = 11 };
        document.Page.HeightPt = heightPt;
        document.Page.MarginTopPt = document.Page.MarginBottomPt = 36;
        document.Page.ColumnCount = columns;
        document.Page.ColumnSpacingPt = 36;
        document.DoNotDisplayPageBoundaries = collapsed;
        for (var index = 0; index < 40; index++)
            document.Blocks.Add(new Paragraph($"Anchor{index:D3}")
            {
                Formatting = ParagraphFormatting.Default with
                {
                    SpaceBeforePt = 0, SpaceBeforeIsSet = true,
                    SpaceAfterPt = 0, SpaceAfterIsSet = true,
                    LineRule = LineSpacingRule.Exact, LineHeightPt = 12,
                    KeepWithNext = false, KeepLinesTogether = false,
                    WidowControl = false, WidowControlIsSet = true,
                }
            });
        return document;
    }
}
