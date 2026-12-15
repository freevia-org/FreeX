using System.Windows;
using System.Windows.Controls;
using FreeX.App.Presentation.DataAnalysis;
using FreeX.App.Presentation.Dialogs;
using FreeX.App.Services;
using Free.Shared.AppServices;
using Microsoft.Extensions.DependencyInjection;
using FreeX.Core.Calc.AnalysisToolPak;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public partial class MainWindow
{
    // Excel remembers each tool's last settings for the session; so does FreeX.
    private readonly Dictionary<AnalysisToolKind, DataAnalysisDialogValues> _dataAnalysisValues = [];
    private AnalysisToolKind? _lastDataAnalysisTool;

    private void DataAnalysisBtn_Click(object sender, RoutedEventArgs e)
    {
        var picker = new DataAnalysisDialog(_lastDataAnalysisTool) { Owner = this };
        if (picker.ShowDialog() != true || picker.SelectedTool is not { } tool)
            return;

        _lastDataAnalysisTool = tool;
        DataAnalysisPlan? accepted = null;
        var dialog = new DataAnalysisToolDialog(
            tool,
            _dataAnalysisValues.GetValueOrDefault(tool),
            request =>
            {
                var plan = DataAnalysisPlanner.CreatePlan(_workbook, _currentSheetId, request);
                if (!plan.IsReady)
                    return plan.ErrorMessage ?? UiText.Get("DataAnalysis_SelectToolMessage");
                if (plan.OverwritesExistingData && plan.OutputRange is { } range
                    && DialogMessageHelper.ShowMessage(
                        this,
                        UiText.Format("DataAnalysis_OverwritePrompt", FormatDataAnalysisRange(range)),
                        UiText.Get(DataAnalysisToolCatalog.Get(tool).ResourceKey),
                        UserMessageButtons.OkCancel,
                        UserMessageIcon.Warning) != UserMessageResult.Ok)
                {
                    return string.Empty;
                }

                accepted = plan;
                return null;
            },
            BeginDataAnalysisRangeSelection) { Owner = this };
        var confirmed = dialog.ShowDialog() == true;
        _dataAnalysisValues[tool] = dialog.Values;
        if (!confirmed || accepted is null)
            return;

        if (accepted.CreatesNewWorkbook)
        {
            OpenDataAnalysisWorkbook(accepted, UiText.Get(DataAnalysisToolCatalog.Get(tool).ResourceKey));
            return;
        }

        var result = _session.ExecuteDataAnalysisPlan(accepted);
        if (!result.Success)
        {
            _messageService.ShowWarning(
                result.ErrorMessage ?? UiText.Get("DataAnalysis_SelectToolMessage"),
                UiText.Get(DataAnalysisToolCatalog.Get(tool).ResourceKey));
            return;
        }

        _currentSheetId = _session.ActiveSheet.Id;
        _groupedSheetIds.Clear();
        _groupedSheetIds.Add(_currentSheetId);
        _sheetGroupAnchor = _currentSheetId;
        ApplyWorkbookSessionSelectionToRenderer();
        UpdateViewport();
        PruneCorrectedValidationCircles();
        RefreshSheetTabs();
        RefreshStatusBar();
    }

    private void BeginDataAnalysisRangeSelection(DataAnalysisToolDialog dialog, TextBox target) =>
        BeginDialogRangeSelection(
            dialog,
            collapseDialog: true,
            selectedRange => dialog.ApplyRangeSelection(target, FormatDataAnalysisRange(selectedRange)));

    /// <summary>$A$1:$B$9, sheet-qualified when the range is not on the active sheet (as Excel's RefEdit does).</summary>
    private string FormatDataAnalysisRange(GridRange range)
    {
        var text = DialogRangeSelectionFormatter.Format(
            range,
            DialogRangeSelectionFormat.AbsoluteRange,
            new DialogRangeSelectionFormatContext(null, null, _options.UseR1C1ReferenceStyle));
        return range.Start.Sheet != _currentSheetId && _workbook.GetSheet(range.Start.Sheet) is { } sheet
            ? SheetNameFormatter.QuoteIfNeeded(sheet.Name) + "!" + text
            : text;
    }

    /// <summary>
    /// "New Workbook" output: like Excel, the result opens as a new, unsaved workbook (Book2, ...)
    /// in its own window. Built here, then handed to an independent window (the same DI path
    /// startup and recovery use) once that window has loaded.
    /// </summary>
    private void OpenDataAnalysisWorkbook(DataAnalysisPlan plan, string toolName)
    {
        var workbook = WorkbookFactory.CreateFromAppOptions(
            _options,
            _newWorkbookNameSequence.Next(),
            Free.Shared.AppServices.Windows.WindowsDefaultPaperSizeResolver.Resolve());
        if (!DataAnalysisWorkbookBuilder.Fill(plan, workbook) || App.Services is null)
        {
            _messageService.ShowWarning(plan.ErrorMessage ?? toolName, toolName);
            return;
        }

        var window = App.Services.GetRequiredService<MainWindow>();
        var autosaveStore = AutosaveSnapshotStore.CreateDefault(
            App.Services.GetRequiredService<IApplicationDataPathProvider>());
        window.AttachAutosaveService(new AutosaveService(autosaveStore), autosaveStore);
        window.Show();
        window.Activate();
        // After the window's own Loaded work (which sets up its initial workbook) has run.
        _ = window.Dispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            () =>
            {
                window.AdoptWorkbookAsInitial(workbook);
                window.HideStartScreen();
                window.MarkWorkbookDirty();
            });
    }
}
