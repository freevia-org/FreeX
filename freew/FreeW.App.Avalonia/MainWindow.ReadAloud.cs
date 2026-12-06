using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private ReadAloudWindow? _readAloudWindow;
    private readonly HashSet<Key> _readAloudHeldKeys = [];

    private void ShowReadAloudControls()
    {
        if (!OperatingSystem.IsMacOS()) return;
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
}
