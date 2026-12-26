using System.Threading;
using Avalonia.Headless;
using FreeW.App.Avalonia;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Free.Shared.Pdf;

namespace FreeW.App.Avalonia.Tests;

public sealed class DocumentViewMirrorIndentTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task PdfUsesPhysicalPageParityForContinuedParagraph(bool mirrored) => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var formatting = ParagraphFormatting.Default with
        {
            MirrorIndents = mirrored, IndentLeftPt = 12, IndentRightPt = 36
        };
        var paragraph = new Paragraph { Formatting = formatting };
        paragraph.Runs.Add(new Run("First"));
        paragraph.Runs.Add(new Run(string.Empty) { IsPageBreak = true });
        paragraph.Runs.Add(new Run("Second"));
        doc.Blocks.Add(paragraph);
        var view = new DocumentView();
        view.LoadDocument(doc);
        var pages = view.BuildPdfContent().Pages;
        var firstX = pages[0].Ops.OfType<PdfText>().Min(op => op.X);
        var secondX = pages[1].Ops.OfType<PdfText>().Min(op => op.X);
        (firstX - secondX).Should().BeApproximately(mirrored ? 24 : 0, 1);
    }, CancellationToken.None);

    [Fact]
    public Task PdfAppliesMirrorCompatibilityOnBothPhysicalPages() => Session.Dispatch(() =>
    {
        var doc = TextDocument.CreateEmpty();
        doc.DoNotFlipMirrorIndents = true;
        doc.Blocks.Clear();
        var paragraph = new Paragraph { Formatting = new ParagraphFormatting
        {
            MirrorIndents = true, IndentLeftPt = 12, IndentRightPt = 36
        }};
        paragraph.Runs.Add(new Run("First"));
        paragraph.Runs.Add(new Run(string.Empty) { IsPageBreak = true });
        paragraph.Runs.Add(new Run("Second"));
        doc.Blocks.Add(paragraph);
        var view = new DocumentView();
        view.LoadDocument(doc);
        var pages = view.BuildPdfContent().Pages;
        var firstX = pages[0].Ops.OfType<PdfText>().Min(op => op.X);
        var secondX = pages[1].Ops.OfType<PdfText>().Min(op => op.X);
        (firstX - secondX).Should().BeApproximately(-24, 1);
    }, CancellationToken.None);
}
