using Free.Shared.AppServices.Printing;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public enum WorkbookPrintExecutionOutcome
{
    Succeeded,
    Canceled,
    NotReady,
    Failed
}

public sealed record WorkbookPrintFallbackResult(
    WorkbookPrintExecutionOutcome Outcome,
    string StatusText,
    string? Path = null,
    Exception? Exception = null)
{
    public bool Succeeded => Outcome == WorkbookPrintExecutionOutcome.Succeeded;

    public static WorkbookPrintFallbackResult Success(string statusText, string path) =>
        new(WorkbookPrintExecutionOutcome.Succeeded, statusText, path);

    public static WorkbookPrintFallbackResult Canceled(string statusText = "Print canceled.") =>
        new(WorkbookPrintExecutionOutcome.Canceled, statusText);

    public static WorkbookPrintFallbackResult Failure(string statusText, Exception? exception = null) =>
        new(WorkbookPrintExecutionOutcome.Failed, statusText, Exception: exception);
}

public sealed record WorkbookPrintRenderResult(
    byte[] DocumentBytes,
    IReadOnlyList<string> ImageDiagnostics);

public sealed record WorkbookPrintWorkflowPlan(
    PrintExportHostReadinessPlan Readiness,
    PortablePdfExportPlan? PortablePdfPlan)
{
    public bool IsReady => Readiness.NativePrintPlan.JobPlan.IsReady;
    public PrintPaperSize? PrinterPaper { get; init; }
}

public sealed record WorkbookPrintExecutionResult(
    WorkbookPrintExecutionOutcome Outcome,
    WorkbookPrintWorkflowPlan Plan,
    string StatusText,
    PrintSubmissionResult? Submission = null,
    WorkbookPrintFallbackResult? Fallback = null,
    WorkbookPrintRenderResult? RenderedDocument = null,
    Exception? Exception = null)
{
    public bool Succeeded => Outcome == WorkbookPrintExecutionOutcome.Succeeded;
}

/// <summary>
/// Plans and routes portable print execution. Native dialogs, PDF rendering, printer APIs, and fallback
/// pickers remain host delegates; this type owns readiness, render-before-route ordering, and outcomes.
/// </summary>
public static class WorkbookPrintWorkflow
{
    public static WorkbookPrintWorkflowPlan CreatePlan(
        Workbook workbook,
        bool hasSelection,
        PrintJobRequest request,
        PrintExportHostCapabilities host)
    {
        var readiness = PrintExportHostReadinessPlanner.Create(workbook, hasSelection, request, host, out var portablePlan);
        var nativePlan = readiness.NativePrintPlan;
        var job = nativePlan.JobPlan;
        if (!job.IsReady)
            portablePlan = null;
        var printerPaper = ResolvePrinterPaper(workbook, portablePlan, job.FirstPage, job.LastPage);

        // A printer receives the full document and a separate page-range ticket. The saved PDF
        // has no ticket, so apply the selected pages to the document itself on that route.
        if (nativePlan.RouteKind == PrintExportNativePrintRouteKind.PrintReadyPdfFallback &&
            portablePlan is { IsReady: true } &&
            (job.FirstPage > 1 || job.LastPage < portablePlan.TotalPageCount))
        {
            portablePlan = PortablePdfExportPlanner.ApplyPageRange(
                portablePlan, new ExportPageRange(job.FirstPage, job.LastPage));
        }

        // A saved PDF has no printer ticket to express copies or collation.
        if (nativePlan.RouteKind == PrintExportNativePrintRouteKind.PrintReadyPdfFallback &&
            portablePlan is { IsReady: true })
            portablePlan = PortablePdfExportPlanner.ApplyPrintCopies(portablePlan, job.Copies, job.Collate);

        return new WorkbookPrintWorkflowPlan(readiness, portablePlan)
        {
            PrinterPaper = printerPaper
        };
    }

    private static PrintPaperSize? ResolvePrinterPaper(
        Workbook workbook, PortablePdfExportPlan? plan, int firstPage, int lastPage)
    {
        if (plan is not { IsReady: true } || firstPage < 1 || lastPage < firstPage)
            return null;

        PrintPaperSize? paper = null;
        foreach (var page in plan.PageRequests.Skip(firstPage - 1).Take(lastPage - firstPage + 1))
        {
            var sheet = workbook.GetSheet(page.PrintRange.Start.Sheet);
            if (sheet is null)
                return null;
            // A printer ticket specifies physical media independently of page orientation.
            var size = WorksheetPageLayout.GetPageSizeInches(sheet.PaperSize, WorksheetPageOrientation.Portrait);
            var current = new PrintPaperSize(Math.Min(size.Width, size.Height) * 72, Math.Max(size.Width, size.Height) * 72);
            if (paper is not null && paper != current)
                return null; // A single media ticket cannot describe mixed paper sizes.
            paper = current;
        }
        return paper;
    }

    public static async Task<WorkbookPrintExecutionResult> ExecutePortableAsync(
        WorkbookPrintWorkflowPlan plan,
        string? printerId,
        string jobTitle,
        Func<PortablePdfExportPlan, CancellationToken, Task<WorkbookPrintRenderResult>> renderPdfAsync,
        IPlatformPrintService printService,
        Func<byte[], CancellationToken, Task<WorkbookPrintFallbackResult>> saveFallbackAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(renderPdfAsync);
        ArgumentNullException.ThrowIfNull(printService);
        ArgumentNullException.ThrowIfNull(saveFallbackAsync);

        if (!plan.IsReady)
        {
            return new WorkbookPrintExecutionResult(
                WorkbookPrintExecutionOutcome.NotReady,
                plan,
                plan.Readiness.NativePrintPlan.StatusText);
        }

        if (plan.PortablePdfPlan is not { IsReady: true } portablePlan)
        {
            return new WorkbookPrintExecutionResult(
                WorkbookPrintExecutionOutcome.NotReady,
                plan,
                plan.PortablePdfPlan?.StatusText ?? "Portable print output is not available.");
        }

        try
        {
            if (plan.Readiness.NativePrintPlan.RouteKind == PrintExportNativePrintRouteKind.PlatformPrinter)
            {
                var job = plan.Readiness.NativePrintPlan.JobPlan;
                WorkbookPrintRenderResult? platformRenderedDocument = null;
                var requestedPrinter = string.IsNullOrWhiteSpace(printerId) ? null : printerId.Trim();
                var printerOptions = job.Request.PrinterOptions;
                var requestedSelection = new PrintSelection(
                    PrinterName: requestedPrinter,
                    Copies: job.Copies,
                    PageRange: job.FirstPage == job.LastPage
                        ? PrintPageRange.Single(job.FirstPage)
                        : PrintPageRange.Between(job.FirstPage, job.LastPage),
                    Collate: job.Collate,
                    JobTitle: jobTitle)
                {
                    Sides = job.Request.Sides,
                    Paper = plan.PrinterPaper,
                    Scaling = PrintPageScaling.ActualSize,
                    PrinterOptions = requestedPrinter is not null &&
                        string.Equals(requestedPrinter, printerOptions?.PrinterName, StringComparison.OrdinalIgnoreCase)
                            ? printerOptions
                            : null,
                };
                // A shell handoff cannot express page ranges. Prepare the selected pages in
                // the PDF, then let the shared submission workflow clear the range for the
                // backend. CUPS receives the full document and its original page ticket.
                var submissionPdfPlan = printService.RangeAndOrientationHandling == PrintRangeAndOrientationHandling.PreparedPdf
                    ? PortablePdfExportPlanner.ApplyPageRange(portablePlan, new ExportPageRange(job.FirstPage, job.LastPage))
                    : portablePlan;
                var portableExecution = await new PortablePrintSubmissionWorkflow(printService).ExecuteAsync(
                    static (intent, _) => Task.FromResult<PrintSelection?>(intent.RequestedSelection),
                    async (output, _, token) =>
                    {
                        platformRenderedDocument = await renderPdfAsync(submissionPdfPlan, token).ConfigureAwait(true);
                        await output.WriteAsync(platformRenderedDocument.DocumentBytes, token).ConfigureAwait(true);
                    },
                    requestedSelection,
                    cancellationToken).ConfigureAwait(true);
                var submission = portableExecution.Submission ?? new PrintSubmissionResult(
                    PrintSubmissionStatus.Failed,
                    requestedSelection.PrinterName,
                    Message: portableExecution.Operation.Exception?.Message);
                var statusText = FormatSubmissionStatus(submission);
                return new WorkbookPrintExecutionResult(
                    portableExecution.Status == OperationStatus.Completed
                        ? WorkbookPrintExecutionOutcome.Succeeded
                        : portableExecution.Status == OperationStatus.Cancelled
                            ? WorkbookPrintExecutionOutcome.Canceled
                            : WorkbookPrintExecutionOutcome.Failed,
                    plan,
                    statusText,
                    Submission: submission,
                    RenderedDocument: platformRenderedDocument,
                    Exception: portableExecution.Operation.Exception);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var renderedDocument = await renderPdfAsync(portablePlan, cancellationToken).ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            var fallback = await saveFallbackAsync(renderedDocument.DocumentBytes, cancellationToken).ConfigureAwait(true);
            return new WorkbookPrintExecutionResult(
                fallback.Outcome,
                plan,
                fallback.StatusText,
                Fallback: fallback,
                RenderedDocument: renderedDocument,
                Exception: fallback.Exception);
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            return new WorkbookPrintExecutionResult(
                WorkbookPrintExecutionOutcome.Canceled,
                plan,
                "Print canceled.",
                Exception: ex);
        }
        catch (Exception ex)
        {
            return new WorkbookPrintExecutionResult(
                WorkbookPrintExecutionOutcome.Failed,
                plan,
                $"Print failed: {ex.Message}",
                Exception: ex);
        }
    }

    private static string FormatSubmissionStatus(PrintSubmissionResult submission)
    {
        if (submission.Succeeded)
        {
            var target = string.IsNullOrWhiteSpace(submission.PrinterName)
                ? "the default printer"
                : submission.PrinterName;
            return $"Sent to {target}.";
        }

        return string.IsNullOrWhiteSpace(submission.Message)
            ? "Printing failed."
            : submission.Message;
    }
}
