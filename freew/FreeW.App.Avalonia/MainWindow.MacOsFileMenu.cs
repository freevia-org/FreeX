using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using FreeW.App.Localization;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    internal void OpenAboutFromApplicationMenu() => RunUiTask(OpenAboutAsync);
    internal void OpenSettingsFromApplicationMenu() => RunUiTask(OpenOptionsAsync);

    internal NativeMenu CreateMacOsFileMenu()
    {
        NativeMenuItem Command(string label, FreeWKeyboardCommand command, Key key, KeyModifiers modifiers = KeyModifiers.Meta)
        {
            var item = new NativeMenuItem { Header = UiText.Get(label), Gesture = new KeyGesture(key, modifiers) };
            item.Click += (_, _) => _applicationCommands.Execute(command);
            return item;
        }

        var file = new NativeMenu();
        file.Items.Add(Command("Common_New", FreeWKeyboardCommand.NewDocument, Key.N));
        file.Items.Add(Command("File_OpenCommand", FreeWKeyboardCommand.OpenDocument, Key.O));
        file.Items.Add(CreateMacOsOpenRecentItem());
        file.Items.Add(new NativeMenuItemSeparator());
        file.Items.Add(Command("File_SaveCommand", FreeWKeyboardCommand.SaveDocument, Key.S));
        file.Items.Add(Command("MacMenu_SaveAs", FreeWKeyboardCommand.SaveDocumentAs, Key.S, KeyModifiers.Meta | KeyModifiers.Shift));
        file.Items.Add(new NativeMenuItemSeparator());
        var close = new NativeMenuItem { Header = UiText.Get("MacMenu_Close"), Gesture = new KeyGesture(Key.W, KeyModifiers.Meta) };
        close.Click += (_, _) => Close();
        file.Items.Add(close);
        file.Items.Add(new NativeMenuItemSeparator());
        file.Items.Add(CreateMacOsPageSetupItem(() => RunUiTask(() => OpenPageSetupDialogAsync())));
        file.Items.Add(CreateMacOsExportPdfItem(() => RunUiTask(ExportPdfAsync)));
        file.Items.Add(Command("Print_Title", FreeWKeyboardCommand.PrintDocument, Key.P));
        var menu = new NativeMenu { Items = { new NativeMenuItem { Header = UiText.Get("MacMenu_File"), Menu = file } } };
        AddMacOsEditMenu(menu);
        AddMacOsViewMenu(menu);
        AddMacOsWindowMenu(menu);
        return menu;
    }

    internal static NativeMenuItem CreateMacOsExportPdfItem(Action export) => new()
    {
        Header = UiText.Get("File_ExportPdfPickerTitle"),
        Command = new ExportPdfMenuCommand(export)
    };

    private sealed class ExportPdfMenuCommand(Action export) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => export();
    }
}
