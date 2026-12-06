using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using FreeX.App.Localization;
using FreeX.App.Presentation.Shell;

namespace FreeX.App.Avalonia;

public sealed partial class App
{
    /// <summary>
    /// Supplies FreeX's own About item for the macOS application menu, replacing the framework's
    /// fallback "About Avalonia". Avalonia still adds Services, Hide, Hide Others, Show All and Quit.
    /// </summary>
    private void InstallMacOsApplicationMenu() => NativeMenu.SetMenu(this, CreateMacOsApplicationMenu());

    internal NativeMenu CreateMacOsApplicationMenu()
    {
        var plan = NativeMenuCatalog.GetMenuItem(NativeMenuItemId.About);
        var about = new NativeMenuItem { Header = plan.UsesResourceKey ? UiText.Get(plan.Label) : plan.Label };
        about.Click += (_, _) => ResolveApplicationMenuOwner()?.OpenAboutFromApplicationMenu();
        return new NativeMenu { Items = { about } };
    }

    private MainWindow? ResolveApplicationMenuOwner()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;

        var windows = desktop.Windows.OfType<MainWindow>().Where(window => window.IsVisible).ToArray();
        return windows.FirstOrDefault(window => window.IsActive)
            ?? ((desktop.MainWindow as MainWindow) is { IsVisible: true } main ? main : windows.FirstOrDefault());
    }
}
