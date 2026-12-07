using Avalonia.Controls;
using Avalonia.Input;
using FreeX.Core.Commands;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>
/// Interactive border drawing by click/drag over cells.
///
/// Mirrors the WPF shell's border-draw mode (MainWindow.HomeFormatting.cs / MainWindow.Selection.cs):
/// while active, pointer-down begins a drag-selection and pointer-up applies the selected mode,
/// line style, and color through
/// <see cref="FreeX.App.Services.WorkbookSession.SetSelectedRangeDrawBorder"/>.
/// </summary>
public partial class MainWindow
{
    private readonly BorderPickerSession _borderPickerSession = new();

    private bool IsBorderDrawModeActive => _borderPickerSession.IsDrawModeActive;

    private void BeginBorderDrawMode(BorderDrawMode mode)
    {
        if (_isOpening || _isSaving)
            return;

        if (!TryCommitPendingFormulaEdit())
            return;

        if (_session.IsFormatPainterActive)
            CancelFormatPainter();

        _borderDrawPressEdge = null;
        // Excel keeps the pencil/eraser on until Esc or until the same command is clicked again.
        if (!_borderPickerSession.ToggleDrawMode(mode))
        {
            RefreshShell(UiText.Get("DrawBorder_ModeCancelledStatus"));
            return;
        }

        RefreshShell($"{BorderDrawPlanner.CommandTitle(mode)} — drag across cells; Esc cancels.");
    }

    // Set on pointer-down in draw mode when the press landed on a cell's gridline: a click there
    // draws or erases just that line (freehand Draw Border) instead of the cell's outline.
    private (CellAddress Address, BorderEdge Edge)? _borderDrawPressEdge;

    private void RecordBorderDrawPress(Control cell, CellAddress address, PointerEventArgs args)
    {
        var position = args.GetPosition(cell);
        _borderDrawPressEdge = BorderDrawPlanner.TryHitEdge(
                position.X,
                position.Y,
                cell.Bounds.Width,
                cell.Bounds.Height,
                out var edge)
            ? (address, edge)
            : null;
    }

    internal void CancelBorderDrawMode()
    {
        if (!IsBorderDrawModeActive)
            return;

        _borderPickerSession.CancelDrawMode();
        _borderDrawPressEdge = null;
        RefreshShell(UiText.Get("DrawBorder_ModeCancelledStatus"));
    }

    internal void ApplyBorderDrawMode()
    {
        var pressEdge = _borderDrawPressEdge;
        _borderDrawPressEdge = null;
        if (!_borderPickerSession.TryGetDrawPlan(out var plan))
            return;

        var selected = _session.SelectedRange;
        var rangeReference = FormatRangeReference(selected);
        var result = pressEdge is { } edgeHit &&
                     BorderDrawPlanner.IsStrokeAlongEdge(selected, edgeHit.Address, edgeHit.Edge)
            ? _session.SetEdgeLineDrawBorder(selected, edgeHit.Edge, plan.Mode, plan.Style, plan.Color)
            : _session.SetSelectedRangeDrawBorder(plan.Mode, plan.Style, plan.Color);
        if (!result.Success)
        {
            RefreshShell(_statusText.Text ?? UiText.Get("MainLoc_Ready"));
            ShowEditIssue(result.ErrorMessage ?? UiText.Get("DrawBorder_FailedMessage"));
            return;
        }

        RefreshShell(UiText.Format("DrawBorder_AppliedStatusFormat", rangeReference));
    }
}
