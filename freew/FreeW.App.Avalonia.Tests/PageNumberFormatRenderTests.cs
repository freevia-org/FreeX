using System.Threading;
using Avalonia;
using Avalonia.Headless;
using Free.Shared.Pdf;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Tests;

public sealed class PageNumberFormatRenderTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task RepeatedHeaderAndFooterReferencesUseEachPhysicalPage()
    {
        IReadOnlyList<(string Text, double X, double Y, TextAlignment Alignment, double AvailableWidth)>? items = null;
        string[][]? pdfText = null;
        await Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("First"));
            var target = new Paragraph("Target")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            };
            target.BookmarkNames.Add("target");
            doc.Blocks.Add(target);
            doc.Page.PageNumberStartAt = 4;
            doc.Header = new HeaderFooter();
            doc.Header.Paragraphs.Add(new Paragraph
            {
                Runs = { Run.ComplexFieldRun(" PAGEREF target \\p ", "old") }
            });
            doc.Footer = new HeaderFooter();
            doc.Footer.Paragraphs.Add(new Paragraph
            {
                Runs = { Run.ComplexFieldRun(" PAGEREF target \\p ", "old") }
            });
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.HeaderFooterItemsFull;
            pdfText = view.BuildPdfContent().Pages
                .Select(page => page.Ops.OfType<PdfText>().Select(op => op.Text).ToArray()).ToArray();
        }, CancellationToken.None);

        items!.Select(item => item.Text).Should().Equal("on page 5", "on page 5", "below", "above");
        pdfText.Should().HaveCount(2);
        pdfText![0].Should().Contain("on page 5");
        pdfText[1].Should().Contain("below").And.Contain("above");
    }

    [Fact]
    public async Task HeaderFooterPageNumber_UsesSectionStartAtAndFormat()
    {
        IReadOnlyList<(string Text, double X, double Y, TextAlignment Alignment, double AvailableWidth)>? items = null;
        await Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Body text"));
            doc.Page.PageNumberFormat = PageNumberFormat.UpperRoman;
            doc.Page.PageNumberStartAt = 4;

            var footer = new HeaderFooter();
            var para = new Paragraph();
            para.Runs.Add(Run.PageNumberField());
            footer.Paragraphs.Add(para);
            doc.Footer = footer;

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.HeaderFooterItemsFull;
        }, CancellationToken.None);

        items.Should().NotBeNull();
        items!.Select(item => item.Text).Should().Contain("IV");
    }

    [Fact]
    public async Task HeaderFooterPageNumber_IncludesChapterPrefix()
    {
        IReadOnlyList<(string Text, double X, double Y, TextAlignment Alignment, double AvailableWidth)>? items = null;
        await Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph("Chapter One") { StyleId = "Heading1" });
            doc.Blocks.Add(new Paragraph("Body text"));
            doc.Page.PageNumberFormat = PageNumberFormat.UpperRoman;
            doc.Page.PageNumberStartAt = 4;
            doc.Page.PageNumberChapterStyleLevel = 1;
            doc.Page.PageNumberChapterSeparator = PageNumberChapterSeparator.Hyphen;

            var footer = new HeaderFooter();
            var para = new Paragraph();
            para.Runs.Add(Run.PageNumberField());
            footer.Paragraphs.Add(para);
            doc.Footer = footer;

            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            items = view.HeaderFooterItemsFull;
        }, CancellationToken.None);

        items.Should().NotBeNull();
        items!.Select(item => item.Text).Should().Contain("1-IV");
    }
}
