using Avalonia.Input;

namespace FreeW.App.Avalonia;

internal static class FreeWKeyboardGestures
{
    // Resolve the native primary chord before Meta is folded into Control. In particular,
    // physical Control+D on macOS is not the Font-dialog gesture.
    internal static bool IsFontDialog(KeyEventArgs args, bool isMacOS) =>
        args.Key == Key.D && args.KeyModifiers == (isMacOS ? KeyModifiers.Meta : KeyModifiers.Control);

    // Keep Command distinct until this macOS gesture has been resolved; normalizing it to
    // Control first loses the distinction from the Windows Ctrl+Shift+Z gesture.
    internal static bool IsCommandRedo(KeyEventArgs args) =>
        args.Key == Key.Z && args.KeyModifiers == (KeyModifiers.Meta | KeyModifiers.Shift);
}
