using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using FreeW.App.Localization;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private void AddMacOsEditMenu(NativeMenu menu)
    {
        var edit = new NativeMenu();
        void Add(string label, FreeWKeyboardCommand command, Key key, KeyModifiers modifiers = KeyModifiers.Meta)
        {
            var item = new NativeMenuItem
            {
                Header = UiText.Get(label),
                Gesture = new KeyGesture(key, modifiers),
            };
            item.Click += (_, _) => ExecuteMacOsEditCommand(command);
            edit.Items.Add(item);
        }

        Add("MacMenu_Undo", FreeWKeyboardCommand.Undo, Key.Z);
        Add("MacMenu_Redo", FreeWKeyboardCommand.Redo, Key.Z, KeyModifiers.Meta | KeyModifiers.Shift);
        edit.Items.Add(new NativeMenuItemSeparator());
        Add("MacMenu_Cut", FreeWKeyboardCommand.Cut, Key.X);
        Add("MacMenu_Copy", FreeWKeyboardCommand.Copy, Key.C);
        Add("MacMenu_Paste", FreeWKeyboardCommand.Paste, Key.V);
        edit.Items.Add(new NativeMenuItemSeparator());
        Add("MacMenu_SelectAll", FreeWKeyboardCommand.SelectAll, Key.A);
        menu.Items.Add(new NativeMenuItem { Header = UiText.Get("MacMenu_Edit"), Menu = edit });
    }

    internal void ExecuteMacOsEditCommand(FreeWKeyboardCommand command)
    {
        // Native menus must respect the focused input, including inputs in editable combo templates.
        if (TryExecuteMacOsTextInputCommand(FocusManager?.GetFocusedElement(), command))
            return;

        _applicationCommands.Execute(command);
    }

    internal static bool TryExecuteMacOsTextInputCommand(IInputElement? focused, FreeWKeyboardCommand command)
    {
        var textBox = focused as TextBox
            ?? (focused as global::Avalonia.Visual)?.GetVisualAncestors().OfType<TextBox>().FirstOrDefault();
        if (textBox is not null)
        {
            switch (command)
            {
                case FreeWKeyboardCommand.Undo when !textBox.IsReadOnly: textBox.Undo(); break;
                case FreeWKeyboardCommand.Redo when !textBox.IsReadOnly: textBox.Redo(); break;
                case FreeWKeyboardCommand.Cut when !textBox.IsReadOnly: textBox.Cut(); break;
                case FreeWKeyboardCommand.Copy: textBox.Copy(); break;
                case FreeWKeyboardCommand.Paste when !textBox.IsReadOnly: textBox.Paste(); break;
                case FreeWKeyboardCommand.SelectAll: textBox.SelectAll(); break;
            }
            // A read-only input still owns the command. Do not send it to the document.
            return true;
        }

        return false;
    }
}
