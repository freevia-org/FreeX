using FreeX.Core.Model;

namespace FreeX.App.Services;

public sealed record WorkbookCreationOptions(
    string Name = WorkbookFactory.DefaultWorkbookName,
    int DefaultSheetCount = WorkbookFactory.DefaultSheetCountFallback,
    string? DefaultFontName = null,
    int DefaultFontSize = WorkbookFactory.DefaultFontSizeFallback,
    string? UserName = null,
    WorksheetViewMode DefaultWorksheetView = WorksheetViewMode.Normal)
{
    public static WorkbookCreationOptions FromAppOptions(AppOptions options, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        return new WorkbookCreationOptions(
            Name: string.IsNullOrWhiteSpace(name) ? WorkbookFactory.DefaultWorkbookName : name,
            DefaultSheetCount: options.DefaultSheetCount,
            DefaultFontName: options.DefaultFontName,
            DefaultFontSize: options.DefaultFontSize,
            UserName: options.UserName,
            DefaultWorksheetView: options.DefaultWorksheetView);
    }
}
