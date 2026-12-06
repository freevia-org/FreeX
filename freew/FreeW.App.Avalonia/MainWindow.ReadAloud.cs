using Avalonia;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private ReadAloudWindow? _readAloudWindow;

    private void ShowReadAloudControls()
    {
        if (!OperatingSystem.IsMacOS()) return;
        if (_readAloudWindow is { } existing) { existing.Activate(); return; }
        var controls = new ReadAloudWindow(EnsureReadAloudSession(), MacSpeechEngine.GetInstalledVoicesAsync);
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
}
