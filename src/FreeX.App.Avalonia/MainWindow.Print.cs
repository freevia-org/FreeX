using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Free.Shared.AppServices.Printing;
using Free.Shared.Shell;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Dialogs;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>
/// File ▸ Print for the Avalonia shell (the WPF host already prints; this brings the cross-platform shell
/// to parity). All non-UI logic is shared and portable so macOS inherits it: scope selection comes from
/// <see cref="WorkbookExportScopePlanner"/>, the page/copy/range/collate decisions from
/// <see cref="PrintJobPlanner"/>, and the document is rendered through the same
/// <see cref="PortablePdfExportPlanner"/> + <see cref="Pdf.AvaloniaPdfDocumentExporter"/> path that File ▸
/// Export to PDF uses — Print is "render the print-ready document, then spool it" rather than a second
/// rendering engine.
///
/// The OS spooler call sits behind the canonical <see cref="IPlatformPrintService"/> seam. Windows uses
/// <see cref="Free.Shared.AppServices.Windows.WindowsPrintService"/> and Linux/macOS use
/// <see cref="CupsPrintService"/>. When no printer service is available, Print degrades to writing the
/// print-ready PDF to a file the user picks, so the feature still produces correct output everywhere.
///
/// This file is UI + platform glue only; it deliberately holds no selection/validation logic of its own.
/// </summary>
public sealed partial class MainWindow
{
    internal static bool HasPrintSelection(GridRange? selectedRange) => selectedRange is not null;

    /// <summary>
    /// Directory that contains the workbook's saved file, with a trailing separator, for the
    /// print/export header/footer <c>&amp;Z</c> / <c>&amp;[Path]</c> tokens
    /// (R15-header-footer-print-titles-2); empty when the workbook has never been saved.
    /// </summary>
    private string ResolveWorkbookDirectoryForHeaderFooter() =>
        PagePrintTextPlanner.ResolveWorkbookDirectoryTokenValue(_session.CurrentFilePath);

    private static AvaloniaCompactDialogChromeStyle PrintDialogChromeStyle => new(FormulaBarFontFamily);

    private async Task ShowPrintDialogAsync()
    {
        if (_isOpening || _isSaving)
            return;

        if (!TryCommitPendingFormulaEdit())
            return;

        ClearSelectedDrawingObject();

        var session = _session;
        var sheet = session.ActiveSheet;
        var selectedRange = session.SelectedRange;
        var selectedRanges = session.SelectedRanges.ToArray();
        var groupedSheetIds = GetGroupedPrintSheetIds();
        bool IsPrintTargetCurrent()
        {
            if (_isOpening || _isSaving || !ReferenceEquals(_session, session) ||
                !ReferenceEquals(_session.ActiveSheet, sheet) || _session.SelectedRange != selectedRange ||
                !_session.SelectedRanges.SequenceEqual(selectedRanges))
                return false;

            var currentGroup = GetGroupedPrintSheetIds();
            return groupedSheetIds is null
                ? currentGroup is null
                : currentGroup is not null && groupedSheetIds.SetEquals(currentGroup);
        }

        var scopePlan = WorkbookExportScopePlanner.Build(
            _session.Workbook, HasPrintSelection(_session.SelectedRange), AvaloniaExportSurface);

        if (!scopePlan.CanExport)
        {
            ShowEditIssue(UiText.Get("Print_Unavailable"));
            return;
        }

        var discovery = _printService.IsSupported
            ? await _printService.DiscoverAsync()
            : new PrinterDiscoveryResult(PrinterDiscoveryStatus.Unavailable, [], null);
        // Printer discovery can outlive a workbook or selection change.
        if (!IsPrintTargetCurrent())
            return;

        await ShowPrintDialogCoreAsync(scopePlan, discovery, IsPrintTargetCurrent);
    }

    private async Task ShowPrintDialogCoreAsync(
        WorkbookExportScopePlan scopePlan,
        PrinterDiscoveryResult discovery,
        Func<bool> isPrintTargetCurrent)
    {
        var selectedScope = scopePlan.DefaultScope;
        var selectedSides = PrintPreviewSidesMode.OneSided;
        ComboBox? destinationPicker = null;
        var canSpool = _printService.IsSupported && discovery.IsAvailable;
        var dialogDiscovery = canSpool
            ? discovery
            : discovery with { Message = UiText.Get("Print_NoPrinterNote") };
        var selection = await AvaloniaPrintDialogWorkflow.ShowAsync(
            this,
            dialogDiscovery,
            static () => new FreeXPrintDialogWindow(),
            new AvaloniaPrintDialogOptions
            {
                Width = 420,
                ChoiceMinWidth = 220,
                AutomationIds = new AvaloniaPrintDialogAutomationIds(
                    Printer: "PrintPrinterComboBox",
                    Copies: "PrintCopies",
                    PageRange: "PrintPageRange",
                    Collation: "PrintCollate",
                    Submit: "PrintConfirmButton",
                    Dialog: "PrintDialog",
                    Cancel: "PrintCancelButton",
                    FirstPage: "PrintPagesFrom",
                    LastPage: "PrintPagesTo"),
                Collation = AvaloniaPrintDialogCollation.Selectable,
                PageRangeKinds = [PrintPageRangeKind.All, PrintPageRangeKind.Range],
                CreatePrinterAccessory = canSpool ? (owner, printer) =>
                {
                    // The shared dialog builds this selector before the product scope/sides controls.
                    destinationPicker = printer;
                    return CreatePrintDialogPrinterPropertiesButton(owner, printer);
                } : null,
                CreateAdditionalContent = () => CreatePrintScopePanel(
                    scopePlan,
                    scope => selectedScope = scope,
                    // Sides only mean something to a real printer queue, not to the Save-as-PDF fallback.
                    canSpool ? sides => selectedSides = sides : null,
                    destinationPicker),
                AllowSubmissionWithoutPrinter = true,
                SaveAsPdfLabel = UiText.Get("Print_SaveAsPdfButton")
                    .Replace("_", string.Empty, StringComparison.Ordinal).TrimEnd('.'),
                ShowOrientation = false,
                Text = BuildPrintDialogText(canSpool),
            });

        if (selection is null || !isPrintTargetCurrent())
            return;

        var usePrinter = canSpool && selection.DestinationKind == PrintDestinationKind.Printer;
        var effectiveRange = selection.EffectivePageRange;
        var request = BuildPrintJobRequest(
            selectedScope,
            effectiveRange.Kind == PrintPageRangeKind.All
                ? PrintJobPageRangeKind.AllPages
                : PrintJobPageRangeKind.PageRange,
            effectiveRange.FirstPage,
            effectiveRange.LastPage,
            selection.Copies,
            selection.Collate) with
        {
            Sides = usePrinter
                ? selectedSides switch
                {
                    PrintPreviewSidesMode.TwoSidedLongEdge => PrintSides.TwoSidedLongEdge,
                    PrintPreviewSidesMode.TwoSidedShortEdge => PrintSides.TwoSidedShortEdge,
                    _ => PrintSides.OneSided,
                }
                : PrintSides.PrinterDefault,
        };

        await ExecutePrintJobAsync(
            request,
            usePrinter ? selection.PrinterName : null,
            usePrinter);
    }

    private static AvaloniaPrintDialogText BuildPrintDialogText(bool canSpool) =>
        new(
            UiText.Get("Print_Title"),
            UiText.Get("Print_PrinterHeader"),
            UiText.Get("Print_CopiesLabel"),
            UiText.Get("Print_PagesHeader"),
            UiText.Get("Print_PagesFrom"),
            UiText.Get("Print_PagesTo"),
            string.Empty,
            string.Empty,
            [UiText.Get("Print_PagesAll"), UiText.Get("Print_PagesRange")],
            [string.Empty],
            UiText.Get("Print_Collate"),
            canSpool ? UiText.Get("Print_PrintButton") : UiText.Get("Print_SaveAsPdfButton"),
            UiText.Get("Print_CancelButton"),
            new PrintDialogText(
                UiText.Get("Print_ReadyStatus"),
                UiText.Get("Print_NoPrinterNote"),
                UiText.Get("Print_CopiesOutOfRange"),
                UiText.Get("Print_FirstPageInvalid"),
                UiText.Get("Print_LastPageBeforeFirstPage")));

    private Control CreatePrintScopePanel(
        WorkbookExportScopePlan scopePlan,
        Action<WorkbookExportPrintScope> selectScope,
        Action<PrintPreviewSidesMode>? selectSides = null,
        ComboBox? destinationPicker = null)
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(CreatePrintSectionHeader(UiText.Get("Print_ScopeHeader")));
        foreach (var option in scopePlan.Scopes)
        {
            var radio = new RadioButton
            {
                GroupName = "PrintScope",
                Content = FormatPrintScopeLabel(option.Scope, option.IsAvailable),
                IsEnabled = option.IsAvailable,
                IsChecked = option.IsDefault,
                Margin = new Thickness(0, 2),
            };
            StripContentMnemonic(radio);
            AvaloniaCompactDialogChrome.ApplyRadioButton(
                radio,
                PrintDialogChromeStyle);
            AutomationProperties.SetAutomationId(radio, "PrintScope_" + option.Scope);
            var capturedScope = option.Scope;
            radio.IsCheckedChanged += (_, _) =>
            {
                if (radio.IsChecked == true)
                    selectScope(capturedScope);
            };
            panel.Children.Add(radio);
        }

        if (selectSides is not null)
        {
            var sidesOptions = PrintPreviewToolbarStatePlanner.CreateSidesOptions(
                new PrintSettingsTextResolver(UiText.Get, (key, args) => UiText.Format(key, args)));
            var sidesHeader = UiText.Get("PrintPreview_SidesSectionLabel")
                .Replace("_", string.Empty, StringComparison.Ordinal)
                .TrimEnd(':');
            panel.Children.Add(CreatePrintSectionHeader(sidesHeader));
            var sidesBox = new ComboBox
            {
                ItemsSource = sidesOptions.Select(option => option.Text).ToArray(),
                SelectedIndex = 0,
                MinWidth = 220,
                FontSize = 12,
                FontFamily = FormulaBarFontFamily,
            };
            AutomationProperties.SetAutomationId(sidesBox, "PrintSides");
            AutomationProperties.SetName(sidesBox, sidesHeader);
            sidesBox.SelectionChanged += (_, _) =>
                selectSides(PrintPreviewToolbarStatePlanner.SidesIndexToMode(sidesBox.SelectedIndex));
            if (destinationPicker is not null)
            {
                void UpdateSidesAvailability() => sidesBox.IsEnabled = destinationPicker.SelectedItem is string;
                UpdateSidesAvailability();
                destinationPicker.SelectionChanged += (_, _) => UpdateSidesAvailability();
            }
            panel.Children.Add(sidesBox);
        }

        return panel;
    }

    private sealed class FreeXPrintDialogWindow : AvaloniaDialogWindow
    {
        public FreeXPrintDialogWindow()
            : base(PrintDialogChromeStyle)
        {
        }
    }

    private PrintJobRequest BuildPrintJobRequest(
        WorkbookExportPrintScope scope,
        PrintJobPageRangeKind pageRangeKind,
        int? fromPage,
        int? toPage,
        int copies,
        bool collate)
    {
        var selectedRange = scope == WorkbookExportPrintScope.SelectedRange
            ? _session.SelectedRange
            : (GridRange?)null;

        var groupedSheetIds = scope == WorkbookExportPrintScope.ActiveSheet ? GetGroupedPrintSheetIds() : null;
        return new PrintJobRequest(
            groupedSheetIds is null ? scope : WorkbookExportPrintScope.GroupedSheets,
            copies,
            collate,
            pageRangeKind,
            fromPage,
            toPage,
            ActiveSheetIndex: ResolveActiveSheetIndex(),
            SelectedRange: selectedRange)
        {
            GroupedSheetIds = groupedSheetIds,
            SelectedRanges = scope == WorkbookExportPrintScope.SelectedRange && _session.SelectedRanges.Count > 1
                ? _session.SelectedRanges.ToArray() : null
        };
    }

    private IReadOnlySet<SheetId>? GetGroupedPrintSheetIds() =>
        _session.IsWorkbookGrouped ? _session.GetCurrentGroupedEditSheetIds().ToHashSet() : null;

    /// <summary>
    /// Renders the chosen scope to a print-ready PDF (the same exporter File ▸ Export uses), then either
    /// spools it through <see cref="IPlatformPrintService"/> or, when no spooler is available, falls back to the
    /// save-file picker so the print-ready document still reaches the user.
    /// </summary>
    private async Task ExecutePrintJobAsync(PrintJobRequest request, string? printerId, bool canSpool, Window? printOwner = null)
    {
        if (_isSaving)
            return;

        var workflowPlan = WorkbookPrintWorkflow.CreatePlan(
            _session.Workbook,
            HasPrintSelection(_session.SelectedRange),
            request with { PrinterOptions = canSpool ? GetPrinterJobOptions(printerId) : null },
            PrintExportHostCapabilities.AvaloniaPortable(
                canSubmitToPlatformPrinter: canSpool,
                hasPrinterDestination: !string.IsNullOrWhiteSpace(printerId),
                surface: AvaloniaExportSurface));
        var platformPrinterRoute = workflowPlan.Readiness.NativePrintPlan.RouteKind ==
            PrintExportNativePrintRouteKind.PlatformPrinter;
        if (platformPrinterRoute)
        {
            // r607: spooling renders the live workbook to PDF, so sibling windows sharing it must
            // decline edits for the duration too -- same race as a save.
            SetSavingAndTellSiblings(true);
            _statusText.Text = UiText.Get("Print_Spooling");
            _statusText.Foreground = Brush(67, 113, 83);
        }

        WorkbookPrintExecutionResult result;
        try
        {
            result = await WorkbookPrintWorkflow.ExecutePortableAsync(
                workflowPlan,
                printerId,
                BuildPrintJobTitle(),
                RenderPrintReadyPdfAsync,
                _printService,
                (bytes, token) => SavePrintReadyPdfAsync(bytes, token, printOwner));
        }
        finally
        {
            if (platformPrinterRoute)
            {
                SetSavingAndTellSiblings(false);
            }
        }

        if (result.Succeeded)
        {
            var imageDiagnostics = result.RenderedDocument?.ImageDiagnostics ?? [];
            if (result.Submission is { } submission)
                RefreshShell(AppendImageDiagnosticsSuffix(
                    UiText.Format("Print_Sent", result.StatusText),
                    imageDiagnostics));
            else if (result.Fallback is { } fallback)
                RefreshShell(AppendImageDiagnosticsSuffix(fallback.StatusText, imageDiagnostics));
            return;
        }

        if (result.Outcome == WorkbookPrintExecutionOutcome.Canceled &&
            string.IsNullOrWhiteSpace(result.StatusText))
        {
            return;
        }

        var message = result.Exception is not null
            ? UiText.Format("Print_RenderFailed", result.Exception.Message)
            : result.StatusText;
        ShowExportIssue(message);
        if (printOwner is { IsVisible: true })
        {
            try
            {
                await AvaloniaUserMessageDialog.ShowWarningAsync(printOwner, message, printOwner.Title ?? UiText.Get("Print_Title"));
            }
            catch (InvalidOperationException) when (!printOwner.IsVisible)
            {
                // Preview closed during submission; the workbook status retains the failure.
            }
        }
    }

    private Task<WorkbookPrintRenderResult> RenderPrintReadyPdfAsync(
        PortablePdfExportPlan exportPlan,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var pdfBuffer = new MemoryStream();
        var outcome = Pdf.AvaloniaPdfDocumentExporter.Save(
            _session.Workbook,
            exportPlan,
            pdfBuffer,
            options: null,
            workbookDirectory: ResolveWorkbookDirectoryForHeaderFooter());
        return Task.FromResult(new WorkbookPrintRenderResult(
            pdfBuffer.ToArray(),
            outcome.Result.ImageDiagnostics));
    }

    private static string AppendImageDiagnosticsSuffix(
        string statusText,
        IReadOnlyList<string> imageDiagnostics) =>
        imageDiagnostics.Count == 0
            ? statusText
            : $"{statusText} ({imageDiagnostics.Count} image warning{(imageDiagnostics.Count == 1 ? "" : "s")})";

    /// <summary>
    /// No-spooler fallback: write the print-ready PDF where the user chooses. This keeps Print useful on
    /// hosts without CUPS.
    /// </summary>
    private async Task<WorkbookPrintFallbackResult> SavePrintReadyPdfAsync(
        byte[] documentBytes,
        CancellationToken cancellationToken,
        Window? pickerOwner = null)
    {
        if (!TryBeginFileOperation())
            return WorkbookPrintFallbackResult.Canceled(statusText: "");

        try
        {
            if (!(pickerOwner ?? this).StorageProvider.CanSave)
            {
                return WorkbookPrintFallbackResult.Failure(UiText.Get("Print_NoSpoolerNoSave"));
            }

            var storageFile = await ShowPortablePdfSavePickerAsync(UiText.Get("Print_SaveAsPdfButton"), pickerOwner);

            if (storageFile is null)
                return WorkbookPrintFallbackResult.Canceled(statusText: "");

            using (storageFile)
            {
                var path = storageFile.LocalPath;
                if (string.IsNullOrWhiteSpace(path))
                {
                    return WorkbookPrintFallbackResult.Failure(UiText.Get("Print_RequiresLocalPath"));
                }

                var exportTargetPlan = ExportFilePickerPlanner.BuildPortablePdfSaveTargetPlan(path, File.Exists);
                if (exportTargetPlan.ShouldConfirmNormalizedOverwrite &&
                    !await ConfirmNormalizedOverwriteAsync(
                        exportTargetPlan.Path,
                        NormalizedOverwriteTargetKind.Pdf, pickerOwner))
                {
                    return WorkbookPrintFallbackResult.Canceled(UiText.Get("Print_SaveCanceled"));
                }

                try
                {
                    var accessIdentity = await _workbookFileAccessService.CreateIdentityAsync(path, storageFile.StorageFile);
                    using var access = await _workbookFileAccessService.BeginAccessAsync(
                        (pickerOwner ?? this).StorageProvider, accessIdentity);
                    path = exportTargetPlan.Path;
                    var exportExecution = await AtomicExportExecutorFactory.Create()
                        .ExecuteAsync<int>(
                            path,
                            async (output, token) =>
                            {
                                await output.WriteAsync(documentBytes.AsMemory(), token).ConfigureAwait(false);
                                return documentBytes.Length;
                            },
                            cancellationToken);
                    if (!exportExecution.Succeeded)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        throw exportExecution.Exception ?? new IOException(
                            exportExecution.Error?.Detail.Message ??
                            exportExecution.Validation?.Detail.ToString() ??
                            "File export did not complete.");
                    }
                    return WorkbookPrintFallbackResult.Success(
                        UiText.Format("Print_SavedPdf", Path.GetFileName(path)),
                        path);
                }
                catch (Exception ex)
                {
                    return WorkbookPrintFallbackResult.Failure(
                        UiText.Format("Print_RenderFailed", ex.Message),
                        ex);
                }
            }
        }
        finally
        {
            EndFileOperation();
        }
    }

    private string BuildPrintJobTitle()
    {
        var name = Path.GetFileNameWithoutExtension(_session.DisplayName);
        return string.IsNullOrWhiteSpace(name) ? "FreeX" : name;
    }

    private string FormatPrintScopeLabel(WorkbookExportPrintScope scope, bool isAvailable) =>
        scope switch
        {
            WorkbookExportPrintScope.SelectedRange => isAvailable
                ? UiText.Get("Print_ScopeSelection")
                : UiText.Get("Print_ScopeSelectionUnavailable"),
            WorkbookExportPrintScope.VisibleWorkbook => UiText.Get("Print_ScopeWorkbook"),
            WorkbookExportPrintScope.ActiveSheet when _session.IsWorkbookGrouped =>
                UiText.Get("PrintPreview_PrintWhatActiveSheets"),
            _ => UiText.Get("Print_ScopeActiveSheet")
        };

    private TextBlock CreatePrintSectionHeader(string text) =>
        new()
        {
            Text = text,
            FontWeight = FontWeight.SemiBold,
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            Foreground = HeaderForeground,
            Margin = new Thickness(0, 6, 0, 0),
        };
}
