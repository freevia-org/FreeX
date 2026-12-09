using FluentAssertions;
using FreeX.App.Services.Updates;

namespace FreeX.App.Services.Tests.Updates;

public sealed class StoreManagedUpdateServiceTests
{
    [Fact]
    public async Task StoreBuild_NeverChecksOrApplies()
    {
        var service = new StoreManagedUpdateService("https://apps.apple.com/app/id1");

        (await service.CheckAndDownloadAsync()).Should().Be(UpdateCheckResult.Unavailable);
        service.ApplyAndRestart().Should().BeFalse();
        service.ReleasesPageUrl.Should().Be("https://apps.apple.com/app/id1");
    }

    [Fact]
    public void DirectBuild_UsesVelopack()
    {
        UpdateFeed.CreateForCurrentChannel("test", AppHelpInfo.LatestReleaseUrl, AppHelpInfo.HelpUrl)
            .Should().BeOfType<VelopackUpdateService>();
    }
}
