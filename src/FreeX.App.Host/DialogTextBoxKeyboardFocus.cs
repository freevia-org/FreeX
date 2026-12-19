using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FreeX.App.Host;

/// <summary>
/// In Excel's dialogs, moving to a text box with the keyboard (Tab or its access key) selects
/// its whole text, so typing replaces it. WPF leaves the caret where it was, so typing a
/// reference after Alt+R was inserted in front of the old one. Single-line dialog text boxes
/// now select all when they get focus from the keyboard. The main window is left alone.
/// </summary>
internal static class DialogTextBoxKeyboardFocus
{
    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(TextBox), UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnGotKeyboardFocus));

    private static void OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not TextBox { AcceptsReturn: false } textBox ||
            !ReferenceEquals(e.NewFocus, textBox) ||
            InputManager.Current.MostRecentInputDevice is not KeyboardDevice ||
            Window.GetWindow(textBox) is null or MainWindow)
        {
            return;
        }

        textBox.SelectAll();
    }
}
