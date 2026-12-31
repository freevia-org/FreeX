using System.IO;
using System.Windows;
using System.Xml;
using FreeX.Core.IO;

namespace FreeX.App.Host;

public partial class MainWindow
{
    private void ThemeBrowseMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var result = WpfFileDialogService.ShowOpenDialog(
            this, "Office Theme (*.thmx)|*.thmx", checkFileExists: true,
            multiselect: false, title: "Browse for Themes");
        if (!result.Chosen)
            return;

        try
        {
            using var stream = File.OpenRead(result.FileName!);
            ApplyWorkbookTheme(WorkbookThemePackageReader.Load(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            ShowOwnedMessage(UiText.Format("File_OpenFailedFormat", ex.Message),
                UiText.Get("MainWindow_AutomationName_Themes"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
