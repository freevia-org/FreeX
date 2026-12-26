using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private void ApplyRepeatableDrawingChange(
        DrawingObjectTargetKind kind,
        string title,
        Func<SheetId, Guid, IWorkbookCommand> buildCommand,
        string successStatus,
        string failurePrefix,
        bool requireAnchorMatch = false)
    {
        var result = _session.ExecuteRepeatableCommandPreservingSelection(() =>
        {
            var selected = DrawingTargetResolver.GetTargetDrawingObject(
                _session.ActiveSheet, _session.SelectedRange.Start, kind,
                _selectedDrawingObjectId ?? Guid.Empty, includePictures: true);
            var anchor = selected?.Anchor ?? _session.SelectedRange.Start;
            var commands = _session.GetCurrentGroupedEditSheetIds().Select(sheetId =>
            {
                var target = DrawingTargetResolver.GetTargetDrawingObject(
                    _session.Workbook.GetSheet(sheetId), anchor, kind,
                    requireAnchorMatch && sheetId != _session.ActiveSheet.Id
                        ? Guid.Empty : _selectedDrawingObjectId ?? Guid.Empty,
                    includePictures: true, allowFallback: !requireAnchorMatch);
                return buildCommand(sheetId, target?.Id ?? Guid.Empty);
            }).ToArray();
            return commands.Length == 1 ? commands[0] : new CompositeWorkbookCommand(title, commands);
        });
        if (!result.Success)
        {
            ShowEditIssue(result.ErrorMessage ?? UiText.Format("InsertLoc_DrawingCommandFailed", failurePrefix));
            return;
        }
        RefreshShell(successStatus);
    }
}
