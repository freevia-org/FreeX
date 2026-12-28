using FreeX.App.Presentation.PivotUI;
using FreeX.Core.Model;

using System.Diagnostics;

namespace FreeX.App.Avalonia;

/// <summary>
/// Real handlers for the lower-effort PivotTable Analyze contextual-tab commands that reuse existing Core
/// commands without a new dialog: Field Settings, Show Details, Clear, Select
/// (move the selection onto the pivot's target range), and the +/-
/// Buttons display toggle. Each resolves the active pivot through
/// <see cref="MainWindow.ResolveInsertControlPivot"/> (the same fallback the other Analyze handlers use) and
/// reports an honest status when no pivot/value cell applies, mirroring the WPF host's
/// PivotTable{Clear,Select,ShowDetails,Field}Btn handlers.
/// </summary>
public sealed partial class MainWindow
{
    // ── Analyze ▸ Active Field ▸ Field Settings ──────────────────────────────────

    /// <summary>
    /// Field Settings opens the selected value field in the field pane. A single value field
    /// can be resolved without a pane selection.
    /// </summary>
    private void OpenActivePivotFieldSettings()
    {
        if (!TryResolvePivotApplicationTarget(out var applicationTarget))
            return;

        var pivot = applicationTarget.PivotTable;
        if (pivot.DataFields.Count == 0)
        {
            RefreshShell(UiText.Get("PivotAnalyze_FieldSettingsNoValueField"));
            return;
        }

        var index = ReferenceEquals(_pivotPaneSelectedOwner, pivot) &&
                    _pivotPaneSelectedField is { Bucket: PivotFieldBucket.Values, DataFieldIndex: { } selectedIndex } &&
                    selectedIndex >= 0 && selectedIndex < pivot.DataFields.Count &&
                    pivot.DataFields[selectedIndex].SourceFieldIndex == _pivotPaneSelectedField.SourceFieldIndex &&
                    (string.IsNullOrWhiteSpace(pivot.DataFields[selectedIndex].Name) ||
                     pivot.DataFields[selectedIndex].Name == _pivotPaneSelectedField.Caption)
            ? selectedIndex
            : pivot.DataFields.Count == 1 ? 0 : (int?)null;
        if (index is null)
        {
            RefreshShell(UiText.Get("PivotLoc_SelectValueFieldForSettings"));
            return;
        }

        var headers = PivotApplication.ReadSourceHeaders(
            new PivotApplicationTarget(_session.ActiveSheet, pivot));
        var field = pivot.DataFields[index.Value];
        var caption = string.IsNullOrWhiteSpace(field.Name)
            ? PivotFieldListPaneBuilder.FieldCaption(headers, field.SourceFieldIndex)
            : field.Name;

        var target = new PivotHeaderDropdownTargetModel(
            pivot.Name,
            caption,
            field.SourceFieldIndex,
            PivotHeaderArea.Value,
            IsActive: false,
            DataFieldIndex: index);

        _ = TryOpenPivotFieldSettings(pivot, headers, target, PivotHeaderMenuAction.ValueFieldSettings);
    }

    // ── Analyze ▸ Actions ▸ Clear / Select ───────────────────────────────────────

    /// <summary>Clear — empties the active pivot's rendered layout through the shared application session.</summary>
    private void ClearActivePivotTable()
    {
        if (!TryResolvePivotApplicationTarget(out var target))
            return;

        ApplyPivotApplicationPlan(PivotApplication.PlanClear(target));
    }

    /// <summary>Clear All — takes every field off the active pivot, leaving the empty report.</summary>
    private void ClearAllActivePivotTable()
    {
        if (!TryResolvePivotApplicationTarget(out var target))
            return;

        ApplyPivotApplicationPlan(PivotApplication.PlanClearAll(target));
    }

    /// <summary>Select — moves the selection onto the active pivot's full target range.</summary>
    private void SelectActivePivotTable()
    {
        if (!TryResolvePivotApplicationTarget(out var target))
            return;

        ApplyPivotApplicationPlan(PivotApplication.PlanSelect(target));
    }

    // ── Analyze ▸ Active Field ▸ Show Details ────────────────────────────────────

    /// <summary>
    /// Show Details — drills the active cell into a new detail worksheet. The command behind the shared plan
    /// adds the detail sheet and returns its anchor, so
    /// the shared application session switches to it automatically.
    /// </summary>
    private void ShowActivePivotDetails()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;

        var plan = PivotApplication.PlanShowDetails(
            _session.ActiveSheet.Id,
            _session.SelectedRange);
        if (!plan.CanApply)
        {
            RefreshShell(UiText.Get("PivotAnalyze_ShowDetailsPrompt"));
            return;
        }

        ApplyPivotApplicationPlan(plan);
    }

    /// <summary>
    /// Mirrors the WPF grid's double-click precedence: a value cell inside a PivotTable drills into a
    /// new detail worksheet before the ordinary inline-cell editor is opened. Returns false when the
    /// active selection is not a PivotTable cell so the caller can continue into inline editing.
    /// </summary>
    internal bool TryShowPivotTableDetailsFromDoubleClick(CellAddress? pointerAddress = null)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return false;

        if (pointerAddress is { } clicked && clicked.Sheet != _session.ActiveSheet.Id)
            return false;

        var targetRange = pointerAddress is { } cell ? new GridRange(cell, cell) : _session.SelectedRange;
        var plan = PivotApplication.PlanShowDetails(_session.ActiveSheet.Id, targetRange);
        if (!plan.CanApply)
            return false;

        if (pointerAddress is { } address)
        {
            _pivotDetailsDoubleClickHandledAddress = address;
            _pivotDetailsDoubleClickHandledTimestamp = Stopwatch.GetTimestamp();
        }

        var outcome = PivotApplication.Execute(plan);
        if (!outcome.Success)
        {
            ShowPivotApplicationIssue(outcome.Message);
            return true;
        }

        ApplyPivotApplicationOutcome(outcome);
        return true;
    }

    private bool ConsumePivotDetailsDoubleClickSuppression(CellAddress address)
    {
        if (_pivotDetailsDoubleClickHandledAddress != address)
            return false;

        var elapsed = Stopwatch.GetElapsedTime(_pivotDetailsDoubleClickHandledTimestamp);
        _pivotDetailsDoubleClickHandledAddress = null;
        _pivotDetailsDoubleClickHandledTimestamp = 0;
        return elapsed <= TimeSpan.FromMilliseconds(500);
    }

    // ── Analyze ▸ Show ▸ +/- Buttons ─────────────────────────────────────────────

    /// <summary>
    /// +/- Buttons — toggles <see cref="PivotTableModel.ShowExpandCollapseButtons"/> through a shared
    /// design-options plan while carrying the layout/style flags untouched.
    /// </summary>
    private void TogglePivotExpandCollapseButtons()
    {
        if (!TryBeginPivotOption(out var pivot))
            return;

        var value = !pivot!.ShowExpandCollapseButtons;
        ApplyPivotApplicationPlan(
            PlanPivotDesignOptions(
                pivot,
                PivotOptionsPlanner.CaptureDesignValues(pivot),
                showExpandCollapseButtons: value),
            value ? UiText.Get("PivotAnalyze_PlusMinusOn") : UiText.Get("PivotAnalyze_PlusMinusOff"));
    }
}
