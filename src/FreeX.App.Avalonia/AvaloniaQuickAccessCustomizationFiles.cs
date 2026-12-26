using System.Text;
using Avalonia.Platform.Storage;
using FreeX.App.Services.Ribbon;

namespace FreeX.App.Avalonia;

internal static class AvaloniaQuickAccessCustomizationFiles
{
    public static async Task<QuickAccessToolbarCustomizationFileResult> ImportAsync(
        IWorkbookFileAccessService accessService,
        IStorageProvider provider,
        IStorageItem selectedItem,
        string path,
        QuickAccessToolbarOptionsSession session)
    {
        var identity = await accessService.CreateIdentityAsync(path, selectedItem);
        using var access = await accessService.BeginAccessAsync(provider, identity);
        return session.TryImport(path);
    }

    public static async Task ExportAsync(
        IWorkbookFileAccessService accessService,
        IStorageProvider provider,
        IStorageItem selectedItem,
        string path,
        QuickAccessToolbarOptionsSession session)
    {
        var identity = await accessService.CreateIdentityAsync(path, selectedItem);
        using var access = await accessService.BeginAccessAsync(provider, identity);
        var bytes = Encoding.UTF8.GetBytes(QuickAccessToolbarCustomizationFile.Serialize(
            session.CommandIds, session.QuickAccessToolbarBelowRibbon,
            session.ShowQuickAccessToolbar, session.ShowCommandLabels));
        var result = await AtomicExportExecutorFactory.Create().ExecuteAsync<bool>(
            path,
            async (output, token) =>
            {
                await output.WriteAsync(bytes.AsMemory(), token);
                return true;
            });
        if (!result.Succeeded)
            throw new IOException($"Failed to export Quick Access Toolbar customization to '{path}': " +
                (result.Exception?.Message ?? result.Error?.Detail.Message ??
                 result.Validation?.Detail.ToString() ?? "File export did not complete."), result.Exception);
    }
}
