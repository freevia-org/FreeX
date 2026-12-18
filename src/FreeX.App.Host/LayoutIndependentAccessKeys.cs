using System.Windows;
using System.Windows.Input;

namespace FreeX.App.Host;

/// <summary>
/// Makes dialog access keys (Alt+S for "_Source") follow the key pressed rather than the character
/// the keyboard layout types, as Excel does. WPF matches access keys against the WM_SYSCHAR
/// character, so with a Bulgarian or Russian layout Alt+S arrives as "с" and "_Source" never fires.
/// The access key is processed on key down by its Latin letter instead; handling the key down
/// stops WPF from also processing the character. The main window is left alone: its Alt key tips
/// already route by key.
/// </summary>
internal static class LayoutIndependentAccessKeys
{
    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyDownEvent, new KeyEventHandler(OnPreviewKeyDown));

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || sender is MainWindow || sender is not Window window ||
            e.Key != Key.System || Keyboard.Modifiers != ModifierKeys.Alt)
        {
            return;
        }

        var letter = LatinAccessKeyFor(e.SystemKey);
        if (letter is null)
            return;

        if (PresentationSource.FromVisual(window) is not { } scope || !AccessKeyManager.IsKeyRegistered(scope, letter))
            return;

        AccessKeyManager.ProcessKey(scope, letter, isMultiple: false);
        e.Handled = true;
    }

    internal static string? LatinAccessKeyFor(Key key) => key switch
    {
        >= Key.A and <= Key.Z => ((char)('A' + (key - Key.A))).ToString(),
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        _ => null,
    };

}
