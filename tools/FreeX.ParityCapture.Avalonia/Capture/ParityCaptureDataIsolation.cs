using Free.Shared.AppServices;
using FreeX.App.Services;

namespace FreeX.App.Avalonia;

/// <summary>
/// Gives a capture/validation run its own throwaway FreeX data folder so it neither reads nor writes
/// the user's real one. Without this a capture inherited whatever the user last chose (a hidden
/// formula bar dropped the whole formula-bar row from every main-window surface), the validation
/// passes that toggle View ▸ Formula Bar persisted their result into the user's options, and every
/// run left recovery snapshots in the user's Recovery folder. An explicit <c>FREEX_OPTIONS_PATH</c>
/// set by the caller is still honoured for the options file.
/// </summary>
internal static class ParityCaptureDataIsolation
{
    internal static string Isolate()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "freex-parity-data-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        // AppStoragePathPlanner combines the OS data root with ProductDirectoryName; an absolute
        // name wins that combine, so every FreeX store resolves inside this directory.
        App.ExternalProductIdentity = FreeXApplicationStartupDescriptor.ProductIdentity with
        {
            ProductDirectoryName = directory,
        };

        if (string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable)))
        {
            Environment.SetEnvironmentVariable(
                AppOptionsStore.OptionsPathEnvironmentVariable,
                Path.Combine(directory, AppStoragePathPlanner.OptionsFileName));
        }

        return directory;
    }

    internal static void Cleanup(string? directory)
    {
        if (directory is null)
            return;

        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
