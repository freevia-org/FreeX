using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private bool ApplyRepeatableDrawingChange(
        DrawingObjectTargetKind kind,
        string title,
        Func<SheetId, Guid, IWorkbookCommand> buildCommand,
        string successStatus,
        string failurePrefix,
        bool requireAnchorMatch = false,
        Guid? initialObjectId = null)
    {
        var result = _session.ExecuteRepeatableCommandPreservingSelection(() =>
        {
            // A drag identifies its starting object directly. Subsequent repeats resolve the
            // current selection so the command can be applied to another picture.
            var objectId = initialObjectId ?? _selectedDrawingObjectId ?? Guid.Empty;
            initialObjectId = null;
            var selected = DrawingTargetResolver.GetTargetDrawingObject(
                _session.ActiveSheet, _session.SelectedRange.Start, kind,
                objectId, includePictures: true, allowFallback: !requireAnchorMatch);
            var anchor = selected?.Anchor ?? _session.SelectedRange.Start;
            var commands = _session.GetCurrentGroupedEditSheetIds().Select(sheetId =>
            {
                var target = DrawingTargetResolver.GetTargetDrawingObject(
                    _session.Workbook.GetSheet(sheetId), anchor, kind,
                    requireAnchorMatch && sheetId != _session.ActiveSheet.Id
                        ? Guid.Empty : objectId,
                    includePictures: true, allowFallback: !requireAnchorMatch);
                return buildCommand(sheetId, target?.Id ?? Guid.Empty);
            }).ToArray();
            return commands.Length == 1 ? commands[0] : new CompositeWorkbookCommand(title, commands);
        });
        if (!result.Success)
        {
            ShowEditIssue(result.ErrorMessage ?? UiText.Format("InsertLoc_DrawingCommandFailed", failurePrefix));
            return false;
        }
        RefreshShell(successStatus);
        return true;
    }
}
