using System.Windows.Input;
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
        Add("MacMenu_PasteAndMatchFormatting", FreeWKeyboardCommand.PasteTextOnly, Key.V, KeyModifiers.Meta | KeyModifiers.Shift);
        edit.Items.Add(new NativeMenuItemSeparator());
        Add("MacMenu_SelectAll", FreeWKeyboardCommand.SelectAll, Key.A);
        edit.Items.Add(new NativeMenuItemSeparator());
        edit.Items.Add(CreateMacOsFindMenu(command => _applicationCommands.Execute(command)));
        menu.Items.Add(new NativeMenuItem { Header = UiText.Get("MacMenu_Edit"), Menu = edit });
    }

    // macOS uses Command+Shift+Z for Redo and Command+Shift+V for plain-text paste.
    // Handle the routed key as well as the native menu gesture, which is not guaranteed
    // to reach the application on every Avalonia backend.
    internal static bool TryDispatchMacOsEditShortcut(
        bool isMacOS, Key key, KeyModifiers modifiers, Action<FreeWKeyboardCommand> execute)
    {
        if (!isMacOS || modifiers != (KeyModifiers.Meta | KeyModifiers.Shift))
            return false;

        var command = key switch
        {
            Key.Z => FreeWKeyboardCommand.Redo,
            Key.V => FreeWKeyboardCommand.PasteTextOnly,
            _ => (FreeWKeyboardCommand?)null
        };
        if (command is null)
            return false;

        execute(command.Value);
        return true;
    }

    internal static NativeMenuItem CreateMacOsFindMenu(Action<FreeWKeyboardCommand> execute)
    {
        var find = new NativeMenu();
        find.Items.Add(new NativeMenuItem
        {
            Header = UiText.Get("MacMenu_FindDialog"),
            Gesture = new KeyGesture(Key.F, KeyModifiers.Meta),
            Command = new FindMenuCommand(() => execute(FreeWKeyboardCommand.Find))
        });
        // Command+H belongs to macOS Hide. Keep Replace available through the menu.
        find.Items.Add(new NativeMenuItem
        {
            Header = UiText.Get("MacMenu_ReplaceDialog"),
            Command = new FindMenuCommand(() => execute(FreeWKeyboardCommand.Replace))
        });
        return new NativeMenuItem { Header = UiText.Get("MacMenu_Find"), Menu = find };
    }

    private sealed class FindMenuCommand(Action execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => execute();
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
                case FreeWKeyboardCommand.Paste when !textBox.IsReadOnly:
                case FreeWKeyboardCommand.PasteTextOnly when !textBox.IsReadOnly: textBox.Paste(); break;
                case FreeWKeyboardCommand.SelectAll: textBox.SelectAll(); break;
            }
            // A read-only input still owns the command. Do not send it to the document.
            return true;
        }

        return false;
    }
}
