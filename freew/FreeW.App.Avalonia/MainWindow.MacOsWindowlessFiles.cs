using FreeW.App.Presentation.Shell;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    internal void NewFromMacOsApplicationMenu() =>
        _applicationCommands.Execute(FreeWKeyboardCommand.NewDocument);

    internal Task<bool> OpenFromMacOsApplicationMenuAsync() => OpenAsync();

    internal bool IsPristineForMacOsApplicationMenu =>
        IsVisible && !_fileWorkflow.IsDirty && _fileWorkflow.CurrentPath is null;
}
