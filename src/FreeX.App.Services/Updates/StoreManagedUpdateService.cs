namespace FreeX.App.Services.Updates;

/// <summary>
/// Update service for app-store builds (Microsoft Store, Mac App Store). The store owns updates,
/// so this never checks a feed, downloads, or restarts; "Check for Updates" falls back to
/// <see cref="ReleasesPageUrl"/>, which is the store listing when one was stamped into the build.
/// </summary>
public sealed class StoreManagedUpdateService : IUpdateService
{
    public StoreManagedUpdateService(string releasesPageUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(releasesPageUrl);
        ReleasesPageUrl = releasesPageUrl;
    }

    public string ReleasesPageUrl { get; }

    public Task<UpdateCheckResult> CheckAndDownloadAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(UpdateCheckResult.Unavailable);

    public bool ApplyAndRestart() => false;
}
