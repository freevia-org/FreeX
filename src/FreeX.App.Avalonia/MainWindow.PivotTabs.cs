using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>
/// Real handlers for the PivotTable Analyze / Design contextual tabs (activation key <c>pivot.active</c>).
/// Every command here operates on the active PivotTable resolved through
/// <see cref="PivotSourceContext.FindActivePivot"/> (falling back to <see cref="ResolveInsertControlPivot"/>
/// when the selection has drifted off the report, matching the Insert ▸ Slicer/Timeline behavior). Commands
/// that Core genuinely supports are wired end-to-end through the shared pivot application session:
/// Refresh,
/// Insert Slicer / Insert Timeline (reusing the existing <see cref="ShowInsertSlicerDialogAsync"/> /
/// <see cref="ShowInsertTimelineDialogAsync"/> pickers), the Design layout commands (Grand Totals, Subtotals,
/// Report Layout, Blank Rows) and the Design style-option toggles (Banded Rows/Columns, Row/Column Headers,
/// Field Headers) — all of which round-trip through renderer-neutral command plans. The
/// Field List button toggles the shell's pivot field pane. Native dialogs collect user input while the
/// shared session owns command construction, execution outcomes, and refresh policy.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>
    /// Recomputes the PivotTable contextual-tab state from the active cell. This mirrors the WPF
    /// viewport refresh, which reevaluates pivot context whenever selection/navigation changes.
    /// </summary>
    private void RefreshPivotContextualTab()
    {
        RefreshPivotFieldPane();
        _ribbonContextSource.OnPivotActive(
            _selectedDrawingObjectKind is null &&
            PivotSourceContext.FindActivePivot(_session.ActiveSheet, _session.ActiveCell) is not null);
    }

    /// <summary>
    /// When true the user has explicitly closed the PivotTable field pane via the Analyze ▸ Field List
    /// toggle, so the pane stays hidden even when the active cell is inside a pivot. Cleared when the user
    /// toggles it back on. <see cref="RefreshPivotFieldPane"/> honors this flag (see wiring note in the
    /// deliverables) so the choice survives selection moves.
    /// </summary>
    private bool _pivotFieldPaneUserHidden;

    // ── Analyze ▸ Data ─────────────────────────────────────────────────────────

    /// <summary>Refresh PivotTable — re-materializes the active pivot from its cache via the Core command.</summary>
    private void RefreshActivePivotTable()
    {
        if (!TryResolvePivotApplicationTarget(
                out var target,
                missingMessage: UiText.Get("PivotLoc_SelectCellToRefresh")))
            return;

        ApplyPivotApplicationPlan(PivotApplication.PlanRefresh(target));
    }

    // ── Analyze ▸ Filter (reuse the existing Insert Slicer/Timeline pickers) ─────

    /// <summary>Insert Slicer — reuses the shared Insert-tab slicer field picker for the active pivot.</summary>
    private void InsertSlicerForActivePivot() => InsertSlicer();

    /// <summary>Insert Timeline — reuses the shared Insert-tab timeline field picker for the active pivot.</summary>
    private void InsertTimelineForActivePivot() => InsertTimeline();

    // ── Analyze ▸ Show ───────────────────────────────────────────────────────────

    /// <summary>
    /// Field List — toggles the PivotTable field pane. Only meaningful when a pivot is active; when the cell
    /// is not inside a pivot the pane is hidden anyway and the command explains that.
    /// </summary>
    private void TogglePivotFieldList()
    {
        var pivot = PivotSourceContext.FindActivePivot(_session.ActiveSheet, _session.ActiveCell);
        if (pivot is null)
        {
            RefreshShell(UiText.Get("PivotLoc_SelectCellToShowFieldList"));
            return;
        }

        _pivotFieldPaneUserHidden = !_pivotFieldPaneUserHidden;
        RefreshPivotFieldPane();
        RefreshShell(_pivotFieldPaneUserHidden ? UiText.Get("PivotLoc_FieldListHidden") : UiText.Get("PivotLoc_FieldListShown"));
    }

    /// <summary>Field Headers — toggles <see cref="PivotTableModel.ShowFieldHeaders"/> on the active pivot.</summary>
    private void TogglePivotFieldHeaders()
        => ApplyPivotOption(
            pivot => !pivot.ShowFieldHeaders,
            (pivot, value) => pivot with { ShowFieldHeaders = value },
            value => value ? UiText.Get("PivotLoc_FieldHeadersShown") : UiText.Get("PivotLoc_FieldHeadersHidden"));

    // ── Design ▸ Layout ──────────────────────────────────────────────────────────

    /// <summary>Grand Totals — toggles both row and column grand totals on the active pivot.</summary>
    private void TogglePivotGrandTotals()
        => ApplyPivotOption(
            pivot => !(pivot.ShowRowGrandTotals || pivot.ShowColumnGrandTotals),
            (pivot, value) => pivot with { ShowRowGrandTotals = value, ShowColumnGrandTotals = value },
            value => value ? UiText.Get("PivotLoc_GrandTotalsOn") : UiText.Get("PivotLoc_GrandTotalsOff"));

    /// <summary>Subtotals — toggles <see cref="PivotTableModel.ShowSubtotals"/> on the active pivot.</summary>
    private void TogglePivotSubtotals()
        => ApplyPivotOption(
            pivot => !pivot.ShowSubtotals,
            (pivot, value) => pivot with { ShowSubtotals = value },
            value => value ? UiText.Get("PivotLoc_SubtotalsShown") : UiText.Get("PivotLoc_SubtotalsHidden"));

    /// <summary>Blank Rows — toggles <see cref="PivotTableModel.BlankLineAfterItems"/> on the active pivot.</summary>
    private void TogglePivotBlankRows()
        => ApplyPivotOption(
            pivot => !pivot.BlankLineAfterItems,
            (pivot, value) => pivot with { BlankLineAfterItems = value },
            value => value ? UiText.Get("PivotLoc_BlankRowInserted") : UiText.Get("PivotLoc_BlankRowsRemoved"));

    /// <summary>Report Layout — cycles Compact → Outline → Tabular on the active pivot.</summary>
    private void CyclePivotReportLayout()
    {
        if (!TryBeginPivotOption(out var pivot))
            return;

        var next = pivot!.ReportLayout switch
        {
            PivotReportLayout.Compact => PivotReportLayout.Outline,
            PivotReportLayout.Outline => PivotReportLayout.Tabular,
            _ => PivotReportLayout.Compact,
        };

        var options = PivotOptionsPlanner.CaptureDesignValues(pivot) with { ReportLayout = next };
        ApplyPivotApplicationPlan(
            PlanPivotDesignOptions(pivot, options),
            UiText.Format("PivotLoc_ReportLayoutStatus", PivotOptionsPlanner.GetReportLayoutLabel(next)));
    }

    /// <summary>Design ▸ Grand Totals / Subtotals / Report Layout / Blank Rows menu items, as in Excel.</summary>
    private void ApplyPivotDesignMenuItem(string commandId)
    {
        if (!TryBeginPivotOption(out var pivot) ||
            PivotDesignMenuPlanner.Apply(commandId, PivotOptionsPlanner.CaptureDesignValues(pivot!)) is not { } options)
        {
            return;
        }

        ApplyPivotApplicationPlan(PlanPivotDesignOptions(pivot!, options));
    }

    // ── Design ▸ Style Options ──────────────────────────────────────────────────

    /// <summary>Banded Rows — toggles <see cref="PivotTableModel.ShowRowStripes"/> on the active pivot.</summary>
    private void TogglePivotBandedRows()
        => ApplyPivotOption(
            pivot => !pivot.ShowRowStripes,
            (pivot, value) => pivot with { ShowRowStripes = value },
            value => value ? UiText.Get("PivotLoc_BandedRowsOn") : UiText.Get("PivotLoc_BandedRowsOff"));

    /// <summary>Banded Columns — toggles <see cref="PivotTableModel.ShowColumnStripes"/> on the active pivot.</summary>
    private void TogglePivotBandedColumns()
        => ApplyPivotOption(
            pivot => !pivot.ShowColumnStripes,
            (pivot, value) => pivot with { ShowColumnStripes = value },
            value => value ? UiText.Get("PivotLoc_BandedColumnsOn") : UiText.Get("PivotLoc_BandedColumnsOff"));

    /// <summary>Row Headers — toggles <see cref="PivotTableModel.ShowRowHeaders"/> on the active pivot.</summary>
    private void TogglePivotRowHeaders()
        => ApplyPivotOption(
            pivot => !pivot.ShowRowHeaders,
            (pivot, value) => pivot with { ShowRowHeaders = value },
            value => value ? UiText.Get("PivotLoc_RowHeadersShown") : UiText.Get("PivotLoc_RowHeadersHidden"));

    /// <summary>Column Headers — toggles <see cref="PivotTableModel.ShowColumnHeaders"/> on the active pivot.</summary>
    private void TogglePivotColumnHeaders()
        => ApplyPivotOption(
            pivot => !pivot.ShowColumnHeaders,
            (pivot, value) => pivot with { ShowColumnHeaders = value },
            value => value ? UiText.Get("PivotLoc_ColumnHeadersShown") : UiText.Get("PivotLoc_ColumnHeadersHidden"));

    // ── Shared option-mutation plumbing ──────────────────────────────────────────

    /// <summary>
    /// Toggles a single boolean PivotTable option: computes the new value via <paramref name="nextValue"/>,
    /// applies it onto a captured snapshot via <paramref name="mutate"/>, then runs the resulting
    /// shared option plan and reports the outcome via <paramref name="status"/>.
    /// </summary>
    private void ApplyPivotOption(
        Func<PivotTableModel, bool> nextValue,
        Func<PivotDesignOptionsValues, bool, PivotDesignOptionsValues> mutate,
        Func<bool, string> status)
    {
        if (!TryBeginPivotOption(out var pivot))
            return;

        var value = nextValue(pivot!);
        var options = mutate(PivotOptionsPlanner.CaptureDesignValues(pivot!), value);
        ApplyPivotApplicationPlan(PlanPivotDesignOptions(pivot!, options), status(value));
    }

    /// <summary>
    /// Guards a Design/Show option command: rejects while opening/saving or with a pending edit, and resolves
    /// the active pivot (status-reporting when none). Returns false when the command should not proceed.
    /// </summary>
    private bool TryBeginPivotOption(out PivotTableModel? pivot)
    {
        pivot = null;
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return false;

        pivot = ResolveInsertControlPivot();
        if (pivot is null)
        {
            RefreshShell(UiText.Get("PivotLoc_SelectCellToChangeLayout"));
            return false;
        }

        return true;
    }

    private PivotApplicationPlan PlanPivotDesignOptions(
        PivotTableModel pivot,
        PivotDesignOptionsValues values,
        bool? showExpandCollapseButtons = null)
        => PivotApplication.PlanDesignOptions(
            new PivotApplicationTarget(_session.ActiveSheet, pivot),
            values,
            showExpandCollapseButtons);

}
