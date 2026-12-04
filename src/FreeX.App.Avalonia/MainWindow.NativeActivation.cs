using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    // Weak keys let sibling views recognize the same startup placeholder without retaining
    // closed documents. Explicit New, templates, recovered and opened workbooks are not marked.
    private static readonly ConditionalWeakTable<Workbook, object> NativeStartupPlaceholders = new();
    private bool _nativeFileActivationPending;

    private void TrackNativeStartupPlaceholder(StartupWorkbookLoadResult? source)
    {
        if (source is { SourcePath: null, OpenedAsTemplate: false, IsFallback: false })
            NativeStartupPlaceholders.GetValue(_session.Workbook, static _ => new object());
    }

    internal bool CanReuseStartupPlaceholderForNativeActivation =>
        NativeStartupPlaceholders.TryGetValue(_session.Workbook, out _) &&
        _session.CurrentFilePath is null &&
        !_session.IsDirty && _session.DirtyGeneration == 0 && _session.UndoStackVersion == 0 &&
        _session.FormulaEditAddress is null && _inlineCellEditAddress is null &&
        !_isOpening && !_isSaving && !_nativeFileActivationPending &&
        !OwnedWindows.Any(window => window.IsVisible) &&
        !WindowRegistry.HasOtherWindowForDocument(this);

    internal void BeginNativeFileActivation() => _nativeFileActivationPending = true;
    internal void EndNativeFileActivation() => _nativeFileActivationPending = false;

    internal static MainWindow? FindRegisteredWorkbookWindow()
    {
        var visible = WindowRegistry.VisibleWindows;
        var target = visible.FirstOrDefault(window => window.IsActive)
            ?? visible.FirstOrDefault(window => window.WindowState != WindowState.Minimized)
            ?? visible.FirstOrDefault();
        return target ?? WindowRegistry.HiddenWindows.FirstOrDefault();
    }

    internal static MainWindow? ActivateRegisteredWorkbookWindow()
    {
        var target = FindRegisteredWorkbookWindow();
        target?.ActivateForNativeWorkbookOpen();
        return target;
    }

    internal void ActivateForNativeWorkbookOpen()
    {
        if (WindowRegistry.HiddenWindows.Contains(this))
            WindowRegistry.Unhide(this);
        else
            ActivateWorkbookWindow();
    }

    internal IReadOnlyList<IStorageItem> ResolveNativeActivatedFiles(IReadOnlyList<IStorageItem> files) =>
        files.Where(file => TryResolveOpenableLocalWorkbookPath([file], out _, out _, out _)).ToArray();
}
