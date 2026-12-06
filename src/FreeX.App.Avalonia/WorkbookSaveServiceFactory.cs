using FreeX.App.Services;

namespace FreeX.App.Avalonia;

internal static class WorkbookSaveServiceFactory
{
    public static WorkbookSaveService Create() => OperatingSystem.IsMacOS()
        ? new WorkbookSaveService(new MacOsWorkbookSaveTransactionFactory())
        : new WorkbookSaveService();
}
