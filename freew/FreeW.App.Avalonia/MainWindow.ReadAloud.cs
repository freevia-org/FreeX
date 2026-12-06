using Avalonia;
using Avalonia.Input;
using Avalonia.Controls;
using Avalonia.VisualTree;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using FreeW.App.Presentation.Speech;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private ReadAloudWindow? _readAloudWindow;
    private DocumentView? _readAloudSourceEditor;
    private DocumentView.ReadAloudUiCapture? _readAloudSourceCapture;
    private DocumentView? _readAloudObservedEditor;
    private ReadAloudScope? _readAloudAdmittedScope;
    private ReadAloudSession? _readAloudProgressSession;
    private bool _readAloudSourceRetired;
    private bool _readAloudRibbonExecuted;
    private DocumentView? _readAloudRibbonTarget;
    private readonly HashSet<Key> _readAloudHeldKeys = [];

    private void ShowReadAloudControls()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var source = ResolveReadAloudEditor();
        if (source is not null) RememberReadAloudEditor(source);
        else { _readAloudSourceEditor = null; _readAloudSourceRetired = true; }
        if (_readAloudWindow is { } existing) { existing.Activate(); return; }
        var controls = new ReadAloudWindow(EnsureReadAloudSession(), MacSpeechEngine.GetInstalledVoicesAsync);
        controls.AddHandler(InputElement.KeyDownEvent, OnReadAloudKeyDown, RoutingStrategies.Tunnel);
        controls.AddHandler(InputElement.KeyUpEvent, OnReadAloudKeyUp, RoutingStrategies.Tunnel);
        controls.Deactivated += OnReadAloudWindowDeactivated;
        _readAloudWindow = controls;
        controls.Closed += (_, _) =>
        {
            if (ReferenceEquals(_readAloudWindow, controls)) _readAloudWindow = null;
            _readAloudHeldKeys.Clear();
        };
        controls.Show(this);
        // Keep the floating controls below the ribbon, toward the document's right side.
        controls.Position = new PixelPoint(
            Position.X + (int)(Math.Max(0, Bounds.Width - controls.Width - 24) * RenderScaling),
            Position.Y + (int)(180 * RenderScaling));
    }

    private void OnReadAloudKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Handled) return;
        var action = FreeWKeyboardGestures.ReadAloudAction(args, OperatingSystem.IsMacOS());
        if (action is null) { _readAloudHeldKeys.Remove(args.Key); return; }
        if (action == ReadAloudKeyboardAction.Start) ShowReadAloudControls();
        // Option+Space/Up/Down keep their ordinary editor meaning outside Read Aloud mode.
        if (_readAloudWindow is not { IsVisible: true } controls)
        {
            _readAloudHeldKeys.Remove(args.Key);
            return;
        }
        args.Handled = true;
        // Own the release as well: a focused Button otherwise handles Space-up as a second click.
        // Repeated key-downs while a chord is held must not oscillate play/pause.
        if (!_readAloudHeldKeys.Add(args.Key)) return;
        var session = EnsureReadAloudSession();
        switch (action)
        {
            case ReadAloudKeyboardAction.Start:
                if (session.CommandAvailability.CanStart) session.Start();
                else if (session.CommandAvailability.CanResume) session.Resume();
                break;
            case ReadAloudKeyboardAction.PlayPause: controls.TogglePlayback(); break;
            case ReadAloudKeyboardAction.Previous: session.MovePrevious(); break;
            case ReadAloudKeyboardAction.Next: session.MoveNext(); break;
        }
        RefreshRibbonCommandStates();
    }

    private void OnReadAloudKeyUp(object? sender, KeyEventArgs args)
    {
        if (_readAloudHeldKeys.Remove(args.Key)) args.Handled = true;
    }

    private void OnReadAloudWindowDeactivated(object? sender, EventArgs args) => Dispatcher.UIThread.Post(() =>
    {
        // Preserve ownership when focus moves between the document and its floating controls.
        // Leaving both windows discards keys whose release may be delivered to another app.
        if (!IsActive && _readAloudWindow?.IsActive != true) _readAloudHeldKeys.Clear();
    });

    private DocumentView? ResolveReadAloudEditor()
    {
        if (!Dispatcher.UIThread.CheckAccess()) return null;
        var focused = FocusManager?.GetFocusedElement();
        if (focused is DocumentView editor) return IsLiveReadAloudEditor(editor) ? editor : null;
        // A focused child of an editor is not permission to read the outer body's stale caret.
        if (focused is Visual visual && visual.GetVisualAncestors().OfType<DocumentView>().Any()) return null;
        if (_readAloudSourceRetired) return null;
        var candidate = _readAloudSourceEditor ?? _lastFontEditor ?? _lastFocusedDocumentEditor ?? _editor;
        return IsLiveReadAloudEditor(candidate) ? candidate : null;
    }

    private bool IsLiveReadAloudEditor(DocumentView editor) =>
        (ReferenceEquals(editor, _editor) || ReferenceEquals(editor, _splitEditor) && editor.IsSharedDocumentBindingCurrent
            || ReferenceEquals(editor, _notesPane.CurrentEditor))
        && editor.IsVisible && editor.IsEnabled && ReferenceEquals(TopLevel.GetTopLevel(editor), this);

    private ReadAloudScope? CaptureReadAloudScope()
    {
        var editor = ResolveReadAloudEditor();
        if (editor is null || !editor.TryCaptureReadAloudSource(out var capture)) return null;
        _readAloudObservedEditor?.ClearReadAloudHighlight();
        RememberReadAloudEditor(editor);
        _readAloudSourceCapture = capture;
        if (!ReferenceEquals(_readAloudObservedEditor, editor))
        {
            if (_readAloudObservedEditor is { } previous)
            { previous.DocumentChanged -= StopReadAloudIfSourceInvalid; previous.DetachedFromVisualTree -= OnReadAloudSourceDetached; previous.ViewModeChanged -= StopReadAloudIfSourceInvalid; }
            _readAloudObservedEditor = editor;
            editor.DocumentChanged += StopReadAloudIfSourceInvalid;
            editor.DetachedFromVisualTree += OnReadAloudSourceDetached;
            editor.ViewModeChanged += StopReadAloudIfSourceInvalid;
        }
        ObserveReadAloudProgress();
        _readAloudAdmittedScope = new ReadAloudScope(capture.Scope.Segments,
            () => capture.Scope.IsCurrent && IsLiveReadAloudEditor(editor));
        return _readAloudAdmittedScope;
    }

    private void ObserveReadAloudProgress()
    {
        if (ReferenceEquals(_readAloudProgressSession, _readAloudSession)) return;
        DetachReadAloudProgress();
        _readAloudProgressSession = _readAloudSession;
        if (_readAloudProgressSession is not { } session) return;
        session.SegmentProgress += OnReadAloudSegmentProgress;
        session.SegmentStarted += OnReadAloudSegmentStarted;
        session.StateChanged += OnReadAloudProgressStateChanged;
    }

    private void DetachReadAloudProgress()
    {
        if (_readAloudProgressSession is not { } session) return;
        session.SegmentProgress -= OnReadAloudSegmentProgress;
        session.SegmentStarted -= OnReadAloudSegmentStarted;
        session.StateChanged -= OnReadAloudProgressStateChanged;
        _readAloudProgressSession = null;
    }

    private void OnReadAloudSegmentProgress(ReadAloudProgress progress)
    {
        // Identity checks precede any visual access. Ordinal/text equality cannot authorize a
        // payload from a retired utterance or a same-text scope on another live editor.
        if (!ReferenceEquals(progress.Scope, _readAloudAdmittedScope) || _readAloudAdmittedScope is null
            || !ReferenceEquals(_readAloudProgressSession, _readAloudSession)
            || !Dispatcher.UIThread.CheckAccess() || _readAloudSourceCapture is not { } capture
            || _readAloudObservedEditor is not { } editor || !IsLiveReadAloudEditor(editor)
            || progress.SegmentIndex < 0 || progress.SegmentIndex >= capture.Scope.Segments.Count
            || capture.Scope.Segments[progress.SegmentIndex] != progress.Segment) return;
        editor.ShowReadAloudProgress(capture, progress.SegmentIndex, progress.Range);
    }

    private void OnReadAloudSegmentStarted(ReadAloudSegment segment) => _readAloudObservedEditor?.ClearReadAloudHighlight();
    private void OnReadAloudProgressStateChanged()
    {
        if (_readAloudProgressSession?.IsActive != true) _readAloudObservedEditor?.ClearReadAloudHighlight();
    }

    private void OnReadAloudSourceDetached(object? sender, VisualTreeAttachmentEventArgs args) => StopReadAloudIfSourceInvalid();

    private void RestoreReadAloudRibbonSource()
    {
        var target = _readAloudRibbonTarget;
        _readAloudRibbonExecuted = false;
        _readAloudRibbonTarget = null;
        if (target is not null && IsLiveReadAloudEditor(target)) target.Focus();
    }

    private void RememberReadAloudEditor(DocumentView editor)
    {
        _readAloudSourceEditor = editor;
        _readAloudSourceRetired = false;
    }

    private void StopReadAloudIfSourceInvalid()
    {
        if (!Dispatcher.UIThread.CheckAccess() || _readAloudSourceCapture is not { } capture) return;
        if (capture.Scope.IsCurrent && _readAloudObservedEditor is { } editor && IsLiveReadAloudEditor(editor)) return;
        // Release invalid graphs even after natural completion. A transient Stop for voice changes
        // keeps a valid capture; source invalidation, not playback state, owns these subscriptions.
        ReleaseReadAloudSource(retainCurrentEditor: true);
        _readAloudSession?.Stop();
    }

    private void ReleaseReadAloudSource(bool retainCurrentEditor = false)
    {
        _readAloudObservedEditor?.ClearReadAloudHighlight();
        _readAloudAdmittedScope = null;
        DetachReadAloudProgress();
        var retained = retainCurrentEditor && _readAloudSourceEditor is { } current
            && IsLiveReadAloudEditor(current) ? current : null;
        if (_readAloudObservedEditor is { } editor)
        {
            editor.DocumentChanged -= StopReadAloudIfSourceInvalid;
            editor.DetachedFromVisualTree -= OnReadAloudSourceDetached;
            editor.ViewModeChanged -= StopReadAloudIfSourceInvalid;
        }
        _readAloudObservedEditor = null;
        _readAloudSourceCapture = null;
        _readAloudSourceEditor = retained;
        _readAloudSourceRetired = retained is null;
    }
}
