using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using FreeW.App.Localization;

namespace FreeW.App.Avalonia;

public sealed partial class App
{
    internal NativeMenu CreateMacOsApplicationMenu()
    {
        var files = CreateWindowlessFileItems();
        var about = new NativeMenuItem { Header = UiText.Get("MacMenu_About") };
        about.Click += (_, _) => ResolveApplicationMenuOwner()?.OpenAboutFromApplicationMenu();
        var settings = CreateSettingsMenuItem(() => ResolveApplicationMenuOwner()?.OpenSettingsFromApplicationMenu());
        var quit = new NativeMenuItem
        {
            Header = UiText.Get("MacMenu_Quit"),
            Gesture = new KeyGesture(Key.Q, KeyModifiers.Meta),
            Command = new ApplicationMenuCommand(() =>
            {
                if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                    desktop.TryShutdown();
            })
        };
        return new NativeMenu { Items = { files.New, files.Open, _windowlessSeparator,
            about, new NativeMenuItemSeparator(), settings,
            new NativeMenuItemSeparator(), quit } };
    }

    internal static NativeMenuItem CreateSettingsMenuItem(Action openSettings) => new()
    {
        Header = UiText.Get("MacMenu_Settings"),
        Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta),
        Command = new ApplicationMenuCommand(openSettings)
    };

    private MainWindow? ResolveApplicationMenuOwner() =>
        ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? ResolveApplicationMenuOwner(desktop.Windows.OfType<MainWindow>(), desktop.MainWindow as MainWindow,
                window => window.IsVisible, window => window.IsActive)
            : null;

    internal static T? ResolveApplicationMenuOwner<T>(
        IEnumerable<T> windows, T? main, Func<T, bool> isVisible, Func<T, bool> isActive) where T : class
    {
        var visible = windows.Where(isVisible).ToArray();
        return visible.FirstOrDefault(isActive)
            ?? (main is not null && isVisible(main) ? main : visible.FirstOrDefault());
    }

    private sealed class ApplicationMenuCommand(Action execute) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => execute();
    }
}
