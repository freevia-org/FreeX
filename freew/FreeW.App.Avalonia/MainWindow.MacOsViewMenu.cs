using System.Windows.Input;
using Avalonia.Controls;
using FreeW.App.Localization;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private void AddMacOsViewMenu(NativeMenu menu) =>
        menu.Items.Add(new NativeMenuItem
        {
            Header = UiText.Get("MacMenu_View"),
            Menu = CreateMacOsViewMenu(() => _navPane?.IsVisible == true, ToggleNavigationPane,
                () => RunUiTask(OpenZoomDialogAsync))
        });

    internal static NativeMenu CreateMacOsViewMenu(
        Func<bool> navigationVisible, Action toggleNavigation, Action openZoom)
    {
        var navigation = new NativeMenuItem
        {
            Header = UiText.Get("MacMenu_NavigationPane"),
            ToggleType = MenuItemToggleType.CheckBox
        };
        void Refresh() => navigation.IsChecked = navigationVisible();
        navigation.Command = new ViewMenuCommand(() =>
        {
            toggleNavigation();
            Refresh();
        });
        var menu = new NativeMenu();
        menu.Items.Add(navigation);
        menu.Items.Add(new NativeMenuItem
        {
            Header = UiText.Get("MacMenu_Zoom"),
            Command = new ViewMenuCommand(openZoom)
        });
        Refresh();
        menu.NeedsUpdate += (_, _) => Refresh();
        return menu;
    }

    private sealed class ViewMenuCommand(Action execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => execute();
    }
}
