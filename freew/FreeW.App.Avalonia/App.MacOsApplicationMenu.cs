using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using FreeW.App.Localization;

namespace FreeW.App.Avalonia;

public sealed partial class App
{
    internal NativeMenu CreateMacOsApplicationMenu()
    {
        var about = new NativeMenuItem { Header = UiText.Get("MacMenu_About") };
        about.Click += (_, _) =>
        {
            if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
                return;
            var windows = desktop.Windows.OfType<MainWindow>().Where(window => window.IsVisible).ToArray();
            var owner = windows.FirstOrDefault(window => window.IsActive)
                ?? ((desktop.MainWindow as MainWindow) is { IsVisible: true } main ? main : windows.FirstOrDefault());
            owner?.OpenAboutFromApplicationMenu();
        };
        return new NativeMenu { Items = { about } };
    }
}
