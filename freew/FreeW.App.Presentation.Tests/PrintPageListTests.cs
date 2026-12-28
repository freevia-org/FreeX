using Free.Shared.AppServices.Printing;
using Free.Shared.Pdf;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Presentation.Tests;

public sealed class PrintPageListTests
{
    [Theory]
    [InlineData(PrintRangeAndOrientationHandling.PreparedPdf)]
    [InlineData(PrintRangeAndOrientationHandling.PrinterSubmission)]
    public void Selection_is_rendered_locally_and_never_sent_to_the_printer(PrintRangeAndOrientationHandling handling)
    {
        var session = PrintDialogSession.Start(
            new PrinterDiscoveryResult(PrinterDiscoveryStatus.Available, [new("office")], "office"));
        var selection = session.Submit("office", "1", (int)PrintPageRangeKind.Selection, null, null, 0, true).Selection!;
        selection.SelectionOnly.Should().BeTrue();
        selection.EffectivePageRange.Should().Be(PrintPageRange.All);
        PrintDialogSession.RangeVisibility((int)PrintPageRangeKind.Selection).Should().Be(new PrintDialogRangeVisibility(false, false));
        var handoff = PortablePrintSelectionHandoffPlanner.Build(selection, handling);
        handoff.PdfSelection.SelectionOnly.Should().BeTrue();
        handoff.SubmissionSelection.SelectionOnly.Should().BeFalse();
    }

    [Fact]
    public void Current_page_uses_the_caret_page_without_a_page_number_field()
    {
        var session = PrintDialogSession.Start(
            new PrinterDiscoveryResult(PrinterDiscoveryStatus.Available, [new("office")], "office"));
        var current = (int)PrintPageRangeKind.Current;
        PrintDialogSession.RangeVisibility(current).Should().Be(new PrintDialogRangeVisibility(false, false));
        session.Submit("office", "1", current, null, null, 0, true, 4)
            .Selection!.EffectivePageRange.Should().Be(PrintPageRange.Single(4));
        session.Submit("office", "1", current, null, null, 0, true, null)
            .ValidationIssue.Should().Be(PrintDialogValidationIssue.FirstPageInvalid);
    }

    [Fact]
    public void List_is_normalized_without_expanding_large_ranges()
    {
        PrintPageRange.TryParseList("8, 3-5,1,4-7,2147483647", out var range).Should().BeTrue();
        range!.ToCupsPageList().Should().Be("1,3-8,2147483647");
        range.ResolvePages(5).Should().Equal(1, 3, 4, 5);
        range.ResolvePages(0).Should().Equal(1);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("3-1")]
    [InlineData("1,,3")]
    [InlineData("1-2-3")]
    [InlineData("2147483648")]
    public void Invalid_lists_are_rejected(string text) =>
        PrintPageRange.TryParseList(text, out _).Should().BeFalse();

    [Fact]
    public void Dialog_and_cups_preserve_the_list()
    {
        var discovery = new PrinterDiscoveryResult(PrinterDiscoveryStatus.Available, [new("office")], "office");
        var session = PrintDialogSession.Start(discovery);
        var invalid = session.Submit("office", "1", (int)PrintPageRangeKind.List, "3-1", null, 0, true);
        invalid.ValidationIssue.Should().Be(PrintDialogValidationIssue.PageListInvalid);
        var result = session.Submit("office", "1", (int)PrintPageRangeKind.List, "3,1,5-8", null, 0, true);
        result.Succeeded.Should().BeTrue();
        var job = CupsPrintCommandPlanner.Submit("file.pdf", result.Selection!, "office");
        job.Arguments.Should().ContainInOrder("-P", "1,3,5-8");
    }

    [Fact]
    public void Pdf_selects_pages_and_remaps_outlines()
    {
        PrintPageRange.TryParseList("1,3,5-8", out var range).Should().BeTrue();
        var pages = Enumerable.Range(1, 6).Select(i => new PdfContentPage(600 + i, 800, [])).ToArray();
        var document = new PdfContentDocument(pages, new PdfDocumentProperties
        {
            Outlines = Enumerable.Range(0, 6).Select(i => new PdfOutlineEntry($"Page {i + 1}", i)).ToArray()
        });
        var result = FreeWFixedLayoutPdfPlanner.Apply(document, new PrintSelection(PageRange: range));
        result.Pages.Should().Equal(pages[0], pages[2], pages[4], pages[5]);
        result.Properties!.Outlines.Should().Equal(
            new PdfOutlineEntry("Page 1", 0), new PdfOutlineEntry("Page 3", 1),
            new PdfOutlineEntry("Page 5", 2), new PdfOutlineEntry("Page 6", 3));
    }

    [Fact]
    public void Empty_document_intersection_does_not_print_a_different_page()
    {
        PrintPageRange.TryParseList("9,12-15", out var range).Should().BeTrue();
        var document = new PdfContentDocument([new PdfContentPage(600, 800, [])]);
        var act = () => FreeWFixedLayoutPdfPlanner.Apply(document, new PrintSelection(PageRange: range));
        act.Should().Throw<ArgumentException>();
    }
}
