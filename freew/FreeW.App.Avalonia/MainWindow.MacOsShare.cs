using FreeW.App.Localization;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private readonly MacOsDocumentShareSheet _macOsDocumentShareSheet = new();

    private async Task ShareCurrentDocumentAsync()
    {
        var outcome = await MacOsDocumentShareWorkflow.ExecuteAsync(
            () => _fileWorkflow.CurrentPath,
            () => _fileWorkflow.IsDirty,
            File.Exists,
            SaveAsync,
            SaveAsAsync,
            path => _macOsDocumentShareSheet.ShowAsync(this, path),
            OpenFolderInShell);
        if (outcome == DocumentShareOutcome.Unavailable)
            _status.Text = UiText.Get("MacMenu_ShareUnavailable");
    }
}
