using FluentAssertions;
using Free.Shared.AppServices.Printing;
using Free.Shared.Pdf;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class WorkbookPrintWorkflowTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ExecutePortableAsync_UsesRenderedPaperForSelectedPages(bool mixed, bool secondPageOnly)
    {
        var workbook = PrintableWorkbook();
        var first = workbook.Sheets[0];
        first.PaperSize = WorksheetPaperSize.Letter;
        var second = workbook.AddSheet("Second");
        second.PrintArea = GridRange.Parse("A1:C4", second.Id);
        second.PaperSize = mixed ? WorksheetPaperSize.Legal : WorksheetPaperSize.Letter;
        second.PageOrientation = WorksheetPageOrientation.Landscape;
        var request = new PrintJobRequest(WorkbookExportPrintScope.VisibleWorkbook);
        if (secondPageOnly)
            request = request with { PageRangeKind = PrintJobPageRangeKind.PageRange, FromPage = 2, ToPage = 2 };
        var plan = WorkbookPrintWorkflow.CreatePlan(workbook, false, request,
            PrintExportHostCapabilities.AvaloniaPortable(true, true));
        var service = new RecordingPrintService([]) { Handling = PrintRangeAndOrientationHandling.PrinterSubmission };

        var result = await WorkbookPrintWorkflow.ExecutePortableAsync(plan, "office", "Budget",
            (_, _) => Task.FromResult(new WorkbookPrintRenderResult([1, 2, 3], [])),
            service, (_, _) => throw new InvalidOperationException("Unexpected fallback."));

        result.Succeeded.Should().BeTrue();
        service.SubmittedSelection!.Scaling.Should().Be(PrintPageScaling.ActualSize);
        var expected = mixed && !secondPageOnly ? null : new PrintPaperSize(612, mixed ? 1008 : 792);
        service.SubmittedSelection.Paper.Should().Be(expected);
    }

    [Theory]
    [InlineData(PrintRangeAndOrientationHandling.PreparedPdf)]
    [InlineData(PrintRangeAndOrientationHandling.PrinterSubmission)]
    public async Task ExecutePortableAsync_HandsSelectedPagesToTheBackendThatCanApplyThem(
        PrintRangeAndOrientationHandling handling)
    {
        var workbook = PrintableWorkbook();
        workbook.Sheets[0].RowPageBreaks.Add(2);
        workbook.Sheets[0].RowPageBreaks.Add(3);
        var plan = WorkbookPrintWorkflow.CreatePlan(
            workbook, false,
            new PrintJobRequest(WorkbookExportPrintScope.ActiveSheet,
                PageRangeKind: PrintJobPageRangeKind.PageRange, FromPage: 2, ToPage: 2),
            PrintExportHostCapabilities.AvaloniaPortable(true, true));
        var service = new RecordingPrintService([]) { Handling = handling };
        PortablePdfExportPlan? rendered = null;
        var result = await WorkbookPrintWorkflow.ExecutePortableAsync(
            plan, "office", "Budget",
            (pdf, _) =>
            {
                rendered = pdf;
                return Task.FromResult(new WorkbookPrintRenderResult([1, 2, 3], []));
            },
            service, (_, _) => throw new InvalidOperationException("Unexpected fallback."));

        result.Succeeded.Should().BeTrue();
        var selection = service.SubmittedSelection!;
        if (handling == PrintRangeAndOrientationHandling.PreparedPdf)
        {
            rendered!.PageRequests.Should().ContainSingle().Which
                .OriginalDocumentPagination.Should().Be((2, 3));
            selection.EffectivePageRange.Should().Be(PrintPageRange.All);
        }
        else
        {
            rendered!.TotalPageCount.Should().Be(3);
            selection.EffectivePageRange.Should().Be(PrintPageRange.Single(2));
        }
    }

    [Theory]
    [InlineData("office", "office", true)]
    [InlineData(" OFFICE ", "office", true)]
    [InlineData("office", "warehouse", false)]
    [InlineData(null, "office", false)]
    public async Task ExecutePortableAsync_PrinterRouteSubmitsOptionsOnlyForTheSelectedQueue(
        string? printerId,
        string optionsPrinter,
        bool expectOptions)
    {
        var events = new List<string>();
        var printService = new RecordingPrintService(events);
        var workbook = PrintableWorkbook();
        workbook.Sheets[0].RowPageBreaks.Add(2);
        workbook.Sheets[0].RowPageBreaks.Add(3);
        var printerOptions = new PrinterOptionSelection(optionsPrinter, new Dictionary<string, string>
        {
            ["ColorModel"] = "Gray",
        });
        var plan = WorkbookPrintWorkflow.CreatePlan(
            workbook,
            hasSelection: false,
            new PrintJobRequest(
                WorkbookExportPrintScope.ActiveSheet,
                Copies: 2,
                Collate: false,
                PageRangeKind: PrintJobPageRangeKind.PageRange,
                FromPage: 2,
                ToPage: 3)
            {
                Sides = PrintSides.TwoSidedShortEdge,
                PrinterOptions = printerOptions,
            },
            PrintExportHostCapabilities.AvaloniaPortable(
                canSubmitToPlatformPrinter: true,
                hasPrinterDestination: true));

        var result = await WorkbookPrintWorkflow.ExecutePortableAsync(
            plan,
            printerId,
            jobTitle: "Budget",
            (portable, _) =>
            {
                events.Add("render");
                portable.IsReady.Should().BeTrue();
                return Task.FromResult(new WorkbookPrintRenderResult(
                    [1, 2, 3],
                    ["picture warning"]));
            },
            printService,
            (_, _) => throw new InvalidOperationException("Printer route must not save fallback."));

        result.Succeeded.Should().BeTrue();
        result.StatusText.Should().Be("Sent to office.");
        result.RenderedDocument!.ImageDiagnostics.Should().Equal("picture warning");
        events.Should().Equal("render", "submit");
        printService.SubmittedPath.Should().NotBeNull();
        File.Exists(printService.SubmittedPath!).Should().BeFalse();
        var submitted = printService.SubmittedSelection!;
        submitted.PrinterName.Should().Be(printerId?.Trim());
        submitted.Copies.Should().Be(2);
        submitted.Collate.Should().BeFalse();
        submitted.Sides.Should().Be(PrintSides.TwoSidedShortEdge);
        submitted.EffectivePageRange.Should().Be(PrintPageRange.Between(2, 3));
        submitted.JobTitle.Should().Be("Budget");
        submitted.PrinterOptions.Should().BeSameAs(expectOptions ? printerOptions : null);
    }

    [Fact]
    public async Task ExecutePortableAsync_NoPrinterRoutesRenderedBytesToFallback()
    {
        var workbook = PrintableWorkbook();
        var plan = WorkbookPrintWorkflow.CreatePlan(
            workbook,
            hasSelection: false,
            new PrintJobRequest(WorkbookExportPrintScope.ActiveSheet),
            PrintExportHostCapabilities.AvaloniaPortable());

        var result = await WorkbookPrintWorkflow.ExecutePortableAsync(
            plan,
            printerId: null,
            jobTitle: "Budget",
            (_, _) => Task.FromResult(new WorkbookPrintRenderResult([4, 5], [])),
            new UnexpectedPrintService(),
            (bytes, _) =>
            {
                bytes.Should().Equal(4, 5);
                return Task.FromResult(WorkbookPrintFallbackResult.Success("saved", "print.pdf"));
            });

        result.Succeeded.Should().BeTrue();
        result.Fallback!.Path.Should().Be("print.pdf");
    }

    [Theory]
    [InlineData(true, 2, 3, 2, 3)]
    [InlineData(false, 2, 2, 3, 3)]
    public void CreatePlan_PdfFallbackHonorsCopiesAndCollation(bool collate, int a, int b, int c, int d)
    {
        var workbook = PrintableWorkbook();
        var sheet = workbook.Sheets[0];
        sheet.RowPageBreaks.Add(2);
        sheet.RowPageBreaks.Add(3);
        sheet.PageFooter = new WorksheetHeaderFooter("", "Page &P of &N", "");
        var plan = WorkbookPrintWorkflow.CreatePlan(
            workbook, false,
            new PrintJobRequest(WorkbookExportPrintScope.ActiveSheet, Copies: 2, Collate: collate,
                PageRangeKind: PrintJobPageRangeKind.PageRange, FromPage: 2, ToPage: 3),
            PrintExportHostCapabilities.AvaloniaPortable());

        var pdf = plan.PortablePdfPlan!;
        pdf.PageRequests.Select(page => page.SheetPageNumber).Should().Equal(a, b, c, d);
        pdf.PageRequests.Select(page => page.ExportPageNumber).Should().Equal(1, 2, 3, 4);
        pdf.PageRequests.Select(page => page.OriginalDocumentPagination!.Value.PageNumber)
            .Should().Equal(a, b, c, d);
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdf);
        document.Pages.Should().HaveCount(4);
        document.Pages.Select(page => page.Ops.OfType<PdfText>().Select(text => text.Text)
            .Single(text => text.StartsWith("Page ", StringComparison.Ordinal)))
            .Should().Equal(new[] { a, b, c, d }.Select(number => $"Page {number} of 3"));
        using var output = new MemoryStream();
        PortablePdfDocumentExporter.Save(workbook, pdf, output);
        output.Length.Should().BeGreaterThan(0);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public void CreatePlan_KeepsOnlyTheSelectedPagesInThePdfFallback(bool hasPrinter, int expectedPdfPages)
    {
        var workbook = PrintableWorkbook();
        var sheet = workbook.Sheets[0];
        sheet.RowPageBreaks.Add(2);
        sheet.RowPageBreaks.Add(3);

        var plan = WorkbookPrintWorkflow.CreatePlan(
            workbook,
            hasSelection: false,
            new PrintJobRequest(
                WorkbookExportPrintScope.ActiveSheet,
                PageRangeKind: PrintJobPageRangeKind.PageRange,
                FromPage: 2,
                ToPage: 2),
            PrintExportHostCapabilities.AvaloniaPortable(
                canSubmitToPlatformPrinter: hasPrinter,
                hasPrinterDestination: hasPrinter));

        plan.Readiness.NativePrintPlan.JobPlan.Should().Match<PrintJobPlan>(job =>
            job.IsReady && job.TotalPageCount == 3 && job.FirstPage == 2 && job.LastPage == 2);
        plan.PortablePdfPlan!.TotalPageCount.Should().Be(expectedPdfPages);
        if (!hasPrinter)
        {
            var outputPage = plan.PortablePdfPlan.PageRequests.Should().ContainSingle().Which;
            outputPage.ExportPageNumber.Should().Be(1);
            outputPage.SheetPageNumber.Should().Be(2);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreatePlan_PrintsTheSelectedCommentPageInWorkbookOrder(bool hasPrinter)
    {
        var workbook = PrintableWorkbook();
        var sheet = workbook.Sheets[0];
        sheet.PrintComments = WorksheetPrintComments.AtEnd;
        sheet.SetPrintAreas([GridRange.Parse("A1:B2", sheet.Id), GridRange.Parse("D4:E5", sheet.Id)]);
        sheet.HiddenRows.Add(2);
        sheet.Comments[new CellAddress(sheet.Id, 1, 1)] = "Printed first-area note";
        sheet.Comments[new CellAddress(sheet.Id, 4, 4)] = "Printed second-area note";
        sheet.Comments[new CellAddress(sheet.Id, 2, 1)] = "Hidden row note";
        sheet.Comments[new CellAddress(sheet.Id, 4, 1)] = "Between print areas";
        var secondSheet = workbook.AddSheet("Second worksheet");
        secondSheet.SetCell(new CellAddress(secondSheet.Id, 1, 1), new TextValue("Next worksheet"));

        var plan = WorkbookPrintWorkflow.CreatePlan(
            workbook,
            hasSelection: false,
            new PrintJobRequest(
                WorkbookExportPrintScope.VisibleWorkbook,
                PageRangeKind: PrintJobPageRangeKind.PageRange,
                FromPage: 3,
                ToPage: 3),
            PrintExportHostCapabilities.AvaloniaPortable(
                canSubmitToPlatformPrinter: hasPrinter,
                hasPrinterDestination: hasPrinter));

        var job = plan.Readiness.NativePrintPlan.JobPlan;
        job.IsReady.Should().BeTrue();
        job.TotalPageCount.Should().Be(4);
        job.FirstPage.Should().Be(3);
        job.LastPage.Should().Be(3);
        var pdfPlan = plan.PortablePdfPlan!;
        pdfPlan.TotalPageCount.Should().Be(hasPrinter ? 4 : 1);
        var pageIndex = hasPrinter ? 2 : 0;
        var appendix = pdfPlan.PageRequests[pageIndex];
        appendix.IsCommentSummaryPage.Should().BeTrue();
        appendix.CommentSummaryEntries.Select(entry => entry.Text)
            .Should().Equal("Printed first-area note", "Printed second-area note");

        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan);
        document.Pages[pageIndex].Ops.OfType<PdfText>().Select(run => run.Text)
            .Should().Equal("Comments", "A1: Printed first-area note", "D4: Printed second-area note");

        using var portablePdf = new MemoryStream();
        PortablePdfDocumentExporter.Save(workbook, pdfPlan, portablePdf);
        var pdf = System.Text.Encoding.Latin1.GetString(portablePdf.ToArray());
        pdf.Should().Contain("A1: Printed first-area note").And.Contain("D4: Printed second-area note");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreatePlan_PrintsTheSelectedBlankPageWithItsPageSetup(bool hasPrinter)
    {
        var workbook = PrintableWorkbook();
        var blank = workbook.AddSheet("Blank");
        blank.PaperSize = WorksheetPaperSize.Letter;
        blank.PageOrientation = WorksheetPageOrientation.Landscape;
        blank.PageFooter = new WorksheetHeaderFooter("", "Page &P of &N", "");
        var appendix = workbook.AddSheet("Appendix");
        appendix.SetCell(CellAddress.Parse("A1", appendix.Id), new TextValue("Appendix content"));

        var plan = WorkbookPrintWorkflow.CreatePlan(
            workbook,
            hasSelection: false,
            new PrintJobRequest(
                WorkbookExportPrintScope.VisibleWorkbook,
                PageRangeKind: PrintJobPageRangeKind.PageRange,
                FromPage: 2,
                ToPage: 2),
            PrintExportHostCapabilities.AvaloniaPortable(
                canSubmitToPlatformPrinter: hasPrinter,
                hasPrinterDestination: hasPrinter));

        var job = plan.Readiness.NativePrintPlan.JobPlan;
        job.IsReady.Should().BeTrue();
        job.TotalPageCount.Should().Be(3);
        job.FirstPage.Should().Be(2);
        job.LastPage.Should().Be(2);
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, plan.PortablePdfPlan!);
        document.Pages.Should().HaveCount(hasPrinter ? 3 : 1);
        var page = document.Pages[hasPrinter ? 1 : 0];
        page.WidthPoints.Should().Be(792);
        page.HeightPoints.Should().Be(612);
        page.Ops.OfType<PdfText>().Select(run => run.Text).Should().Equal("Page 2 of 3");
    }

    [Fact]
    public void CreatePlan_MatchesWindowsCommentAppendixPagination()
    {
        var workbook = PrintableWorkbook();
        var sheet = workbook.Sheets[0];
        sheet.PrintComments = WorksheetPrintComments.AtEnd;
        sheet.PageMargins = WorksheetPageMargins.Normal;
        sheet.PrintArea = GridRange.Parse("A1:AI1", sheet.Id);
        for (uint col = 1; col <= 35; col++)
            sheet.Comments[new CellAddress(sheet.Id, 1, col)] = "Note";

        WorksheetPrintRenderPlanner.TryBuild(sheet, null, false, out var windowsPlan).Should().BeTrue();
        var windowsSummaryPages = WorksheetPrintPageContentPlanner.BuildCommentSummaryPages(sheet, windowsPlan!);
        windowsSummaryPages.Should().ContainSingle();

        var plan = WorkbookPrintWorkflow.CreatePlan(
            workbook, hasSelection: false, new PrintJobRequest(WorkbookExportPrintScope.ActiveSheet),
            PrintExportHostCapabilities.AvaloniaPortable());
        var portableEntries = plan.PortablePdfPlan!.PageRequests.Where(request => request.IsCommentSummaryPage)
            .Should().ContainSingle().Which.CommentSummaryEntries;
        portableEntries.Select(entry => (entry.Address, entry.Text, Lines: string.Join("\n", entry.Lines ?? [])))
            .Should().Equal(windowsSummaryPages[0].Entries.Select(
                entry => (entry.Address, entry.Text, Lines: string.Join("\n", entry.Lines ?? []))));
    }

    [Fact]
    public async Task ExecutePortableAsync_InvalidRequestStopsBeforeRendering()
    {
        var workbook = PrintableWorkbook();
        var plan = WorkbookPrintWorkflow.CreatePlan(
            workbook,
            hasSelection: false,
            new PrintJobRequest(WorkbookExportPrintScope.ActiveSheet, Copies: 0),
            PrintExportHostCapabilities.AvaloniaPortable());

        var result = await WorkbookPrintWorkflow.ExecutePortableAsync(
            plan,
            printerId: null,
            jobTitle: "Budget",
            (_, _) => throw new InvalidOperationException("Invalid print must not render."),
            new UnexpectedPrintService(),
            (_, _) => throw new InvalidOperationException("Invalid print must not save."));

        result.Outcome.Should().Be(WorkbookPrintExecutionOutcome.NotReady);
        result.StatusText.Should().Contain("at least one copy");
    }

    private static Workbook PrintableWorkbook()
    {
        var workbook = new Workbook("Budget");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:C4", sheet.Id);
        return workbook;
    }

    private sealed class RecordingPrintService(List<string> events) : IPlatformPrintService
    {
        public bool IsSupported => true;
        public PrintRangeAndOrientationHandling Handling { get; init; }
        public PrintRangeAndOrientationHandling RangeAndOrientationHandling => Handling;

        public string? SubmittedPath { get; private set; }

        public PrintSelection? SubmittedSelection { get; private set; }

        public Task<PrinterDiscoveryResult> DiscoverAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new PrinterDiscoveryResult(
                PrinterDiscoveryStatus.Available,
                [new PrinterInfo("office", IsDefault: true)],
                "office"));

        public Task<PrintSubmissionResult> SubmitAsync(
            string pdfPath,
            PrintSelection selection,
            CancellationToken cancellationToken = default)
        {
            events.Add("submit");
            SubmittedPath = pdfPath;
            SubmittedSelection = selection;
            File.Exists(pdfPath).Should().BeTrue();
            File.ReadAllBytes(pdfPath).Should().Equal(1, 2, 3);
            return Task.FromResult(new PrintSubmissionResult(
                PrintSubmissionStatus.Submitted,
                "office"));
        }
    }

    private sealed class UnexpectedPrintService : IPlatformPrintService
    {
        public bool IsSupported => true;

        public Task<PrinterDiscoveryResult> DiscoverAsync(
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Fallback route must not discover printers.");

        public Task<PrintSubmissionResult> SubmitAsync(
            string pdfPath,
            PrintSelection selection,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Fallback route must not submit.");
    }
}
