using Avalonia.Controls;
using FreeW.App.Presentation;

namespace FreeW.App.Avalonia;

public sealed partial class App
{
    internal void InstallMacOsApplicationMenu(Func<MainWindow?> resolveOwner)
    {
        ArgumentNullException.ThrowIfNull(resolveOwner);
        MainWindow? LiveOwner() => resolveOwner() is { IsVisible: true } window ? window : null;
        var about = new MainWindow.MacOsMenuCommand(
            () => LiveOwner()?.OpenAboutFromMacOsMenu(),
            // No document is opened or retained just to show About. With no live owner the
            // command is unavailable; the normal desktop lifetime closes after its last window.
            () => LiveOwner() is not null);
        var menu = new NativeMenu
        {
            Items =
            {
                new NativeMenuItem { Header = FreeWAboutDialogPresentation.WindowTitle, Command = about },
            },
        };
        menu.NeedsUpdate += (_, _) => about.Refresh();
        // Do not disable or re-create the framework's Services, Hide, or Quit entries. Supplying
        // the product menu replaces only its fallback About Avalonia item before native export.
        NativeMenu.SetMenu(this, menu);
    }
}
