using Avalonia.Input;

namespace FreeW.App.Avalonia;

internal static class FreeWKeyboardGestures
{
    internal static ReadAloudKeyboardAction? ReadAloudAction(KeyEventArgs args, bool isMacOS)
    {
        if (!isMacOS) return null;
        if (args.Key == Key.Space && args.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Alt))
            return ReadAloudKeyboardAction.Start;
        if (args.KeyModifiers != KeyModifiers.Alt) return null;
        return args.Key switch
        {
            Key.Space => ReadAloudKeyboardAction.PlayPause,
            Key.Up => ReadAloudKeyboardAction.Previous,
            Key.Down => ReadAloudKeyboardAction.Next,
            _ => null,
        };
    }

    // Resolve the native primary chord before Meta is folded into Control. In particular,
    // physical Control+D on macOS is not the Font-dialog gesture.
    internal static bool IsFontDialog(KeyEventArgs args, bool isMacOS) =>
        args.Key == Key.D && args.KeyModifiers == (isMacOS ? KeyModifiers.Meta : KeyModifiers.Control);

    // Keep Command distinct until this macOS gesture has been resolved; normalizing it to
    // Control first loses the distinction from the Windows Ctrl+Shift+Z gesture.
    internal static bool IsCommandRedo(KeyEventArgs args) =>
        args.Key == Key.Z && args.KeyModifiers == (KeyModifiers.Meta | KeyModifiers.Shift);
}

internal enum ReadAloudKeyboardAction { Start, PlayPause, Previous, Next }
