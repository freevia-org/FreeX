using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private async Task ShowHyperlinkForTargetAsync(CellAddress? contextAddress)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;

        var session = _session;
        if (contextAddress is null && _selectedDrawingObjectKind == SelectionPaneObjectKind.Chart &&
            _selectedDrawingObjectId is { } chartId)
        {
            await ShowChartHyperlinkDialogAsync(session, chartId);
            return;
        }
        if (contextAddress is null && _selectedDrawingObjectKind is { } drawingKind &&
            drawingKind is SelectionPaneObjectKind.Shape or SelectionPaneObjectKind.TextBox or SelectionPaneObjectKind.Picture &&
            _selectedDrawingObjectId is { } objectId)
        {
            await ShowDrawingHyperlinkDialogAsync(session, drawingKind, objectId);
            return;
        }
        var address = contextAddress ?? HyperlinkDialogPlanner.ResolveCellTarget(session.SelectedRange, session.ActiveCell);
        if (address.Sheet != session.ActiveSheet.Id)
            return;
        var sheet = session.ActiveSheet;
        var targetSheetIds = session.GetCurrentGroupedEditSheetIds().ToArray();
        var prefill = HyperlinkDialogPrefill.FromCell(sheet, address);
        var plan = await ShowHyperlinkInputDialogWithPrefillAsync(prefill);
        if (plan is null || _isOpening || _isSaving || !ReferenceEquals(_session, session) ||
            session.ActiveSheet.Id != address.Sheet || session.Workbook.GetSheet(address.Sheet) is null ||
            !targetSheetIds.ToHashSet().SetEquals(session.GetCurrentGroupedEditSheetIds()) ||
            targetSheetIds.Any(id => session.Workbook.GetSheet(id) is null))
        {
            return;
        }

        // Insert/Edit changes one cell per grouped sheet. Removal remains a selection-wide action.
        // Freeze the dialog's address rather than re-reading selection after its asynchronous lifetime.
        var metadata = new HyperlinkMetadata(plan.LinkType, plan.ScreenTip, plan.Bookmark);
        var initialExecution = true;
        IWorkbookCommand CreateCommand()
        {
            if (_isOpening || _isSaving || !ReferenceEquals(_session, session))
                return new FailedWorkbookCommand(UiText.Get("MainLoc_InsertHyperlinkFailed"));

            var target = initialExecution ? address :
                HyperlinkDialogPlanner.ResolveCellTarget(session.SelectedRange, session.ActiveCell);
            var sheetIds = initialExecution ? targetSheetIds : session.GetCurrentGroupedEditSheetIds();
            initialExecution = false;
            if (session.AuthorizeHyperlinkInsertion(target) is { } protectionFailure)
                return new FailedWorkbookCommand(protectionFailure.ErrorMessage ?? UiText.Get("MainLoc_InsertHyperlinkFailed"));
            var commands = sheetIds.Select(sheetId => (IWorkbookCommand)new SetHyperlinkCommand(
                sheetId, new CellAddress(sheetId, target.Row, target.Col), plan.Target, plan.DisplayText, metadata)).ToArray();
            return commands.Length == 1 ? commands[0] : new CompositeWorkbookCommand("Insert Hyperlink", commands);
        }

        // WPF preserves every selected area and repeats the accepted link at the then-current
        // active cell/grouped sheets. Only the initial execution uses the dialog's frozen target.
        var result = session.ExecuteRepeatableCommandPreservingSelection(CreateCommand);
        if (!result.Success)
        {
            ShowEditIssue(result.ErrorMessage ?? UiText.Get("MainLoc_InsertHyperlinkFailed"));
            return;
        }

        RefreshShell(UiText.Format("MainLoc_InsertedHyperlinkFor", FormatCellReference(address)));
    }

    private async Task ShowChartHyperlinkDialogAsync(WorkbookSession session, Guid chartId)
    {
        var sheet = session.ActiveSheet;
        var chart = sheet.Charts.FirstOrDefault(item => item.Id == chartId);
        if (chart is null)
            return;

        var link = chart.Hyperlink;
        var kind = link is null ? HyperlinkTargetKind.ExistingFileOrWebPage
            : string.IsNullOrEmpty(link.TargetMode) || string.Equals(link.TargetMode, "Internal", StringComparison.OrdinalIgnoreCase)
                ? HyperlinkTargetKind.PlaceInThisDocument
            : link.Target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                ? HyperlinkTargetKind.EmailAddress : HyperlinkTargetKind.ExistingFileOrWebPage;
        var prefill = new HyperlinkDialogPrefill(kind, link?.Target ?? "", chart.Title ?? chart.Name ?? "", link?.Tooltip ?? "", "");
        var plan = await ShowHyperlinkInputDialogWithPrefillAsync(prefill, drawingObject: true);
        if (plan is null || _isOpening || _isSaving || !ReferenceEquals(_session, session) ||
            session.ActiveSheet.Id != sheet.Id || !sheet.Charts.Contains(chart))
            return;

        var target = plan.Target;
        if (plan.LinkType != HyperlinkTargetKind.PlaceInThisDocument && !string.IsNullOrWhiteSpace(plan.Bookmark))
            target = target.Split('#')[0] + "#" + plan.Bookmark.TrimStart('#');
        var updated = new DrawingObjectHyperlink(target,
            plan.LinkType == HyperlinkTargetKind.PlaceInThisDocument ? null : "External",
            string.IsNullOrWhiteSpace(plan.ScreenTip) ? null : plan.ScreenTip);
        var result = session.ExecuteReviewCommand(new SetChartHyperlinkCommand(sheet.Id, chartId, updated));
        if (!result.Success)
            ShowEditIssue(result.ErrorMessage ?? UiText.Get("MainLoc_InsertHyperlinkFailed"));
        else
            RefreshShell(UiText.Get("MainWindow_Header_Hyperlink"));
    }

    private static object? FindHyperlinkDrawingObject(Sheet sheet, SelectionPaneObjectKind kind, Guid id) => kind switch
    {
        SelectionPaneObjectKind.Shape => sheet.DrawingShapes.FirstOrDefault(item => item.Id == id),
        SelectionPaneObjectKind.TextBox => sheet.TextBoxes.FirstOrDefault(item => item.Id == id),
        SelectionPaneObjectKind.Picture => sheet.Pictures.FirstOrDefault(item => item.Id == id),
        _ => null
    };

    private async Task ShowDrawingHyperlinkDialogAsync(WorkbookSession session, SelectionPaneObjectKind kind, Guid id)
    {
        var sheet = session.ActiveSheet;
        var drawing = FindHyperlinkDrawingObject(sheet, kind, id);
        if (drawing is null)
            return;
        var link = GetDrawingObjectHyperlink(kind, id);
        var targetKind = link is null ? HyperlinkTargetKind.ExistingFileOrWebPage
            : string.IsNullOrEmpty(link.TargetMode) || string.Equals(link.TargetMode, "Internal", StringComparison.OrdinalIgnoreCase)
                ? HyperlinkTargetKind.PlaceInThisDocument
            : link.Target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                ? HyperlinkTargetKind.EmailAddress : HyperlinkTargetKind.ExistingFileOrWebPage;
        var prefill = new HyperlinkDialogPrefill(targetKind, link?.Target ?? "", "", link?.Tooltip ?? "", "");
        var plan = await ShowHyperlinkInputDialogWithPrefillAsync(prefill, drawingObject: true);
        if (plan is null || _isOpening || _isSaving || !ReferenceEquals(_session, session) ||
            session.ActiveSheet.Id != sheet.Id || !ReferenceEquals(FindHyperlinkDrawingObject(sheet, kind, id), drawing))
            return;
        var target = plan.Target;
        if (plan.LinkType != HyperlinkTargetKind.PlaceInThisDocument && !string.IsNullOrWhiteSpace(plan.Bookmark))
            target = target.Split('#')[0] + "#" + plan.Bookmark.TrimStart('#');
        var updated = new DrawingObjectHyperlink(target,
            plan.LinkType == HyperlinkTargetKind.PlaceInThisDocument ? null : "External",
            string.IsNullOrWhiteSpace(plan.ScreenTip) ? null : plan.ScreenTip);
        var result = session.ExecuteReviewCommand(new SetDrawingObjectHyperlinkCommand(sheet.Id, kind, id, updated));
        if (!result.Success)
            ShowEditIssue(result.ErrorMessage ?? UiText.Get("MainLoc_InsertHyperlinkFailed"));
        else
            RefreshShell(UiText.Get("MainWindow_Header_Hyperlink"));
    }
}
