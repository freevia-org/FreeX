namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    /// <summary>Opens About FreeX for the macOS application menu, owned by this window.</summary>
    internal void OpenAboutFromApplicationMenu() => RunGuarded(ShowAboutDialogAsync);
}
