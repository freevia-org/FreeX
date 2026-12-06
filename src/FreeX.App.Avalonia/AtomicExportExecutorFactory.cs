using Free.Shared.AppServices;

namespace FreeX.App.Avalonia;

internal static class AtomicExportExecutorFactory
{
    public static AtomicExportExecutor Create() => OperatingSystem.IsMacOS()
        ? new AtomicExportExecutor(new MacOsAtomicExportTransactionFactory(new MacOsWorkbookSaveTransactionFactory()))
        : new AtomicExportExecutor();
}
