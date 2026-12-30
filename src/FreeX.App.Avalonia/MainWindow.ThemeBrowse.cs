using System;
using System.IO;
using System.Threading.Tasks;
using System.Xml;
using Avalonia.Platform.Storage;
using Free.Shared.Shell.Avalonia;
using FreeX.Core.IO;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private async Task BrowseWorkbookThemeAsync()
    {
        using var file = await AvaloniaFilePickerService.PickSingleOpenFileAsync(
            StorageProvider, AvaloniaFilePickerOpenRequest.FromFileTypes(
                "Browse for Themes", [new FilePickerFileType("Office Theme") { Patterns = ["*.thmx"] }]));
        if (file is null)
            return;

        try
        {
            using var stream = await file.OpenReadAsync();
            ApplyWorkbookTheme(WorkbookThemePackageReader.Load(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            ShowEditIssue(UiText.Format("File_OpenFailedFormat", ex.Message));
        }
    }
}
