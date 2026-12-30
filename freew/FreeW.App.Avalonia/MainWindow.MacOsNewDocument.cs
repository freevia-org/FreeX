namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    // macOS New creates a separate document, leaving the current window and its
    // unsaved changes alone. Template commands continue through the file workflow.
    internal MainWindow OpenBlankMacOsDocumentWindow()
    {
        var window = new MainWindow([], _options, _optionsStore, suppressStartupRecoveryOffer: true);
        window.Show();
        return window;
    }
}
