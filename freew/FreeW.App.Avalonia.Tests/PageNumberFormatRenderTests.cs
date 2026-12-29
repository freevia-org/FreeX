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
    public async Task NumericPictureSwitchesApplyToLivePageFields()
    {
        string[]? pages = null;
        await Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph
            {
                Runs = { Run.ComplexFieldRun(" PAGE \\# \"000000\" ", "old"), new Run("/"),
                    Run.ComplexFieldRun(" NUMPAGES \\# \"0.00\" ", "old") }
            });
            doc.Blocks.Add(new Paragraph("Second")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            pages = view.BuildPdfContent().Pages.Select(page =>
                string.Concat(page.Ops.OfType<PdfText>().Select(op => op.Text))).ToArray();
        }, CancellationToken.None);
        pages.Should().HaveCount(2);
        pages![0].Should().Contain("000001/2.00");
    }

    [Fact]
    public async Task NestedTablePageFieldsAndBookmarksUsePlacedPagesInPdf()
    {
        string[][]? pages = null;
        await Session.Dispatch(() =>
        {
            var doc = TextDocument.CreateEmpty();
            doc.Blocks.Clear();
            var first = new Paragraph
            {
                Runs = { new Run("First "), Run.ComplexFieldRun(" PAGEREF nested \\p ", "old") }
            };
            first.BookmarkNames.Add("first");
            doc.Blocks.Add(first);
            doc.Blocks.Add(new Paragraph("Second")
            {
                Formatting = ParagraphFormatting.Default with { PageBreakBefore = true }
            });
            var inner = Table.Create(1, 1);
            var paragraph = inner.Rows[0].Cells[0].Paragraphs[0];
            paragraph.Runs.Clear();
            paragraph.Runs.Add(Run.PageNumberField());
            paragraph.Runs.Add(new Run("/"));
            paragraph.Runs.Add(Run.ComplexFieldRun(" PAGEREF first \\p ", "old"));
            paragraph.BookmarkNames.Add("nested");
            var outer = Table.Create(1, 1);
            outer.Rows[0].Cells[0].NestedTables.Add(inner);
            doc.Blocks.Add(outer);
            var view = new DocumentView();
            view.LoadDocument(doc);
            view.Measure(new Size(816, 4000));
            pages = view.BuildPdfContent().Pages
                .Select(page => page.Ops.OfType<PdfText>().Select(op => op.Text).ToArray()).ToArray();
        }, CancellationToken.None);

        pages.Should().HaveCount(2);
        string.Concat(pages![0]).Should().Contain("First on page 2");
        string.Concat(pages[1]).Should().Contain("2/on page 1");
    }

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
