using FreeX.App.Presentation.Shell;
using FreeX.App.Presentation.FormulaBar;
using Free.Shared.Shell;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>
/// Adapts Avalonia workbook windows to the shared renderer-neutral registry core. Native
/// visibility, activation, and refresh operations remain local to this shell.
/// </summary>
internal sealed class AvaloniaWorkbookWindowRegistry
{
    private readonly WorkbookWindowRegistryCore<MainWindow> _core = new(
        static window => window.DocumentId,
        static _ => true,
        static (window, suffix) => window.ApplyWindowTitleSuffix(suffix));

    internal IReadOnlyList<MainWindow> Windows => _core.Windows;

    internal IReadOnlyList<IFormulaPointModeWorkbookWindow> FormulaPointModeWindows =>
        _core.VisibleWindows.Reverse()
            .Cast<IFormulaPointModeWorkbookWindow>()
            .ToArray();

    internal IReadOnlyList<MainWindow> VisibleWindows => _core.VisibleWindows;

    internal IReadOnlyList<MainWindow> HiddenWindows => _core.HiddenWindows;

    internal int Count => _core.Count;

    internal int VisibleCount => _core.VisibleCount;

    internal int IndexOf(MainWindow window) => _core.IndexOf(window);

    internal bool CanHide(MainWindow window) => _core.CanHide(window);

    internal bool Hide(MainWindow window)
    {
        if (!_core.Hide(window))
            return false;

        window.Hide();
        return true;
    }

    internal bool Unhide(MainWindow window)
    {
        if (!_core.Unhide(window))
            return false;

        window.ActivateWorkbookWindow();
        window.RefreshWindowVisibilityCommandStates();
        NotifyVisibilityChanged(window);
        return true;
    }

    internal IReadOnlyList<WorkbookWindowArrangementTarget<MainWindow>> PlanVisibleArrangement(
        WorkbookWindowArrangement arrangement,
        double workAreaWidth,
        double workAreaHeight,
        WorkbookId? restrictToDocumentId = null) =>
        _core.PlanVisibleArrangement(
            (ShellWindowArrangement)arrangement,
            workAreaWidth,
            workAreaHeight,
            restrictToDocumentId is { } documentId ? window => window.DocumentId == documentId : null);

    internal void Register(MainWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (_core.Register(window))
            NotifyVisibilityChanged(window);
    }

    internal void Unregister(MainWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (_core.Unregister(window))
            NotifyVisibilityChanged(window);
    }

    internal bool HasOtherWindowForDocument(MainWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return _core.HasOtherWindowForDocument(window);
    }

    internal void NotifyWorkbookChanged(MainWindow origin)
    {
        ArgumentNullException.ThrowIfNull(origin);

        _core.Notify(
            origin,
            WorkbookWindowNotificationAudience.SameDocumentExceptOrigin,
            static window => window.RefreshFromSharedWorkbook());
        _core.RefreshWindowNumbering();
    }

    /// <summary>
    /// r607: tells every OTHER window viewing this same document that a save is running here.
    ///
    /// <para>A "New Window" sibling shares this window's <c>WorkbookSession</c> -- <c>NewWindow()</c>
    /// builds it from <c>_session.CreateSiblingView(...)</c> -- so both views enumerate the SAME
    /// <c>Workbook</c>. <c>WorkbookSaveService</c> hands that live workbook to the adapter on a
    /// background thread, and the shell's reentrancy guard is the per-window <c>_isSaving</c> field:
    /// while this window saves, the sibling's copy stays false, every one of its guards passes, and a
    /// keystroke there tears the shared cell dictionaries mid-enumeration.</para>
    ///
    /// <para>The WPF host fixed exactly this (R115-app-host-save-race) with
    /// <c>BroadcastSaveInProgress</c>; the Avalonia host had the same sharing and no broadcast. Same
    /// audience, same shape.</para>
    /// </summary>
    internal void NotifySaveInProgress(MainWindow origin, bool inProgress)
    {
        ArgumentNullException.ThrowIfNull(origin);

        _core.Notify(
            origin,
            WorkbookWindowNotificationAudience.SameDocumentExceptOrigin,
            window => window.ApplySaveInProgress(inProgress));
    }

    internal void RefreshWindowNumbering() => _core.RefreshWindowNumbering();

    internal void NotifyVisibilityChanged(MainWindow origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        _core.Notify(
            origin,
            WorkbookWindowNotificationAudience.AllExceptOrigin,
            static window => window.RefreshWindowVisibilityCommandStates());
    }

    internal void NotifyFormulaBarVisibilityChanged(MainWindow origin, bool visible) =>
        _core.Notify(
            origin,
            WorkbookWindowNotificationAudience.AllExceptOrigin,
            window => window.ApplyFormulaBarVisibility(visible));

    /// <summary>
    /// Broadcasts shared Options chrome changes to every OTHER registered window in the process,
    /// regardless of document. This includes Quick Access Toolbar customization and the
    /// selection-edge Quick Analysis preference, both stored in the process-wide runtime options
    /// session shared by sibling windows.
    /// </summary>
    internal void NotifyQuickAccessToolbarChanged(MainWindow origin)
    {
        ArgumentNullException.ThrowIfNull(origin);
        _core.Notify(
            origin,
            WorkbookWindowNotificationAudience.AllExceptOrigin,
            static window => window.ApplyQuickAccessToolbarChanged());
    }

    // Keep minimized and hidden windows in their existing state. The invoking window
    // is activated last so keyboard focus remains there.
    internal void BringVisibleToFront(MainWindow currentWindow, Action<MainWindow> activate)
    {
        ArgumentNullException.ThrowIfNull(currentWindow);
        ArgumentNullException.ThrowIfNull(activate);
        var visible = VisibleWindows.Where(window => window.WindowState != global::Avalonia.Controls.WindowState.Minimized).ToArray();
        foreach (var window in visible.Where(window => !ReferenceEquals(window, currentWindow)))
            activate(window);
        if (visible.Contains(currentWindow))
            activate(currentWindow);
    }

    internal MainWindow? NextWindowTarget(MainWindow currentWindow, bool forward)
    {
        ArgumentNullException.ThrowIfNull(currentWindow);

        return _core.NextWindowTarget(
            currentWindow,
            forward ? WorkbookWindowCycleDirection.Forward : WorkbookWindowCycleDirection.Backward);
    }

    internal bool SwitchToWindow(MainWindow currentWindow, bool forward)
    {
        return _core.SwitchToWindow(
            currentWindow,
            forward ? WorkbookWindowCycleDirection.Forward : WorkbookWindowCycleDirection.Backward,
            static target => target.ActivateWorkbookWindow());
    }
}
