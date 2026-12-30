using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using FreeW.App.Localization;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private void AddMacOsWindowMenu(NativeMenu menu)
    {
        IReadOnlyList<MainWindow> Windows() =>
            Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
                ? desktop.Windows.OfType<MainWindow>()
                    .Where(window => window.IsVisible || window.WindowState == WindowState.Minimized)
                    .ToArray()
                : [];

        var windowMenu = CreateMacOsWindowMenu(
            Windows,
            window => window.Title ?? string.Empty,
            window => ReferenceEquals(window, this),
            ActivateDocumentWindow,
            () => WindowState = WindowState.Minimized,
            OpenNewWindow,
            ArrangeAllWindows,
            () => Windows().Contains(this));
        menu.Items.Add(new NativeMenuItem { Header = UiText.Get("MacMenu_Window"), Menu = windowMenu });
    }

    /// <summary>
    /// Builds the native Window menu from a fresh document snapshot each time macOS requests it.
    /// The callbacks recheck membership because a document can close while the menu is open.
    /// </summary>
    internal static NativeMenu CreateMacOsWindowMenu<T>(
        Func<IReadOnlyList<T>> windows,
        Func<T, string> title,
        Func<T, bool> isCurrent,
        Action<T> activate,
        Action minimize,
        Action newWindow,
        Action arrange,
        Func<bool> hasOwner) where T : class
    {
        NativeMenuItem ActionItem(string label, Action action, KeyGesture? gesture = null) => new()
        {
            Header = UiText.Get(label),
            Gesture = gesture,
            Command = new WindowMenuCommand(() =>
            {
                if (hasOwner())
                    action();
            })
        };

        var menu = new NativeMenu();
        menu.Items.Add(ActionItem("MacMenu_Minimize", minimize, new KeyGesture(Key.M, KeyModifiers.Meta)));
        menu.Items.Add(ActionItem("MacMenu_NewWindow", newWindow));
        menu.Items.Add(ActionItem("MacMenu_ArrangeAll", arrange));

        void Refresh() => RefreshMacOsWindowMenu(menu, windows, title, isCurrent, activate);

        Refresh();
        menu.NeedsUpdate += (_, _) => Refresh();
        return menu;
    }

    internal static void RefreshMacOsWindowMenu<T>(
        NativeMenu menu,
        Func<IReadOnlyList<T>> windows,
        Func<T, string> title,
        Func<T, bool> isCurrent,
        Action<T> activate) where T : class
    {
        while (menu.Items.Count > 3)
            menu.Items.RemoveAt(menu.Items.Count - 1);

        var documents = windows();
        if (documents.Count == 0)
            return;

        menu.Items.Add(new NativeMenuItemSeparator());
        foreach (var document in documents)
        {
            var target = document;
            menu.Items.Add(new NativeMenuItem
            {
                Header = title(target),
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = isCurrent(target),
                Command = new WindowMenuCommand(() =>
                {
                    if (windows().Any(window => ReferenceEquals(window, target)))
                        activate(target);
                })
            });
        }
    }

    private sealed class WindowMenuCommand(Action execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => execute();
    }
}
