using System.Windows.Input;
using Avalonia.Controls;
using FreeW.App.Localization;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    internal static NativeMenuItem CreateMacOsPageSetupItem(Action open) => new()
    {
        Header = UiText.Get("MacMenu_PageSetup"),
        Command = new PageSetupMenuCommand(open)
    };

    private sealed class PageSetupMenuCommand(Action open) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => open();
    }
}
