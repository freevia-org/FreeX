using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private ReadAloudWindow? _readAloudWindow;

    private void ShowReadAloudControls()
    {
        if (!OperatingSystem.IsMacOS()) return;
        if (_readAloudWindow is { } existing) { existing.Activate(); return; }
        var controls = new ReadAloudWindow(EnsureReadAloudSession(), MacSpeechEngine.GetInstalledVoicesAsync);
        controls.AddHandler(InputElement.KeyDownEvent, OnReadAloudKeyDown, RoutingStrategies.Tunnel);
        _readAloudWindow = controls;
        controls.Closed += (_, _) =>
        {
            if (ReferenceEquals(_readAloudWindow, controls)) _readAloudWindow = null;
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
        if (action is null) return;
        if (action == ReadAloudKeyboardAction.Start) ShowReadAloudControls();
        // Option+Space/Up/Down keep their ordinary editor meaning outside Read Aloud mode.
        if (_readAloudWindow is not { IsVisible: true } controls) return;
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
        args.Handled = true;
        RefreshRibbonCommandStates();
    }
}
