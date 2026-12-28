using Avalonia.Controls;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    /// <summary>Opens About FreeX for the macOS application menu, owned by this window.</summary>
    internal void OpenAboutFromApplicationMenu() => RunGuarded(ShowAboutDialogAsync);

    internal void RefreshNativeWorkbookWindowList(NativeMenu menu, int commandCount)
    {
        while (menu.Items.Count > commandCount)
            menu.Items.RemoveAt(menu.Items.Count - 1);

        var windows = WindowRegistry.VisibleWindows;
        if (windows.Count == 0)
            return;

        menu.Items.Add(new NativeMenuItemSeparator());
        foreach (var window in windows)
        {
            var item = new NativeMenuItem
            {
                Header = window.Title ?? "FreeX",
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = ReferenceEquals(window, this),
            };
            item.Click += (_, _) =>
            {
                if (window.WindowState == WindowState.Minimized)
                    window.WindowState = WindowState.Normal;
                window.Activate();
            };
            menu.Items.Add(item);
        }
    }
}
