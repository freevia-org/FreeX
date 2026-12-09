namespace FreeX.App.Services.Updates;

/// <summary>
/// Resolves the GitHub Releases feed and channel policy for self-update.
/// Pure/static so it is unit-testable without touching the network or Velopack.
/// </summary>
public static class UpdateFeed
{
    public const string GitHubRepoUrl = "https://github.com/freevia-org/FreeX";

    /// <summary>
    /// The tester channel pulls GitHub pre-releases; stable (or unknown) channels do not.
    /// Channel comes from release/progress.json's "channel" field, threaded in by the host.
    /// </summary>
    public static bool AllowPrereleases(string? channel) =>
        string.Equals(channel, "test", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Builds the update service for the running distribution channel: Velopack against GitHub
    /// Releases for direct downloads, and a no-op service for store builds, where the store owns
    /// updates and policy forbids self-updating.
    /// </summary>
    public static IUpdateService CreateForCurrentChannel(
        string? releaseChannel,
        string latestReleaseUrl,
        string helpUrl,
        Microsoft.Extensions.Logging.ILogger? logger = null)
    {
        if (Free.Shared.AppServices.DistributionChannel.IsStoreManaged)
        {
            return new StoreManagedUpdateService(
                Free.Shared.AppServices.DistributionChannel.GetStoreProductUrl() ?? helpUrl);
        }

        return VelopackUpdateService.CreateForGitHub(
            repoUrl: GitHubRepoUrl,
            prerelease: AllowPrereleases(releaseChannel),
            releasesPageUrl: latestReleaseUrl,
            logger: logger);
    }
}
