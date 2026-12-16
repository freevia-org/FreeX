using FluentAssertions;
using FreeX.App.Services;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Verifies that Linux app settings and diagnostics use the XDG config and data
/// base directories rather than the macOS ~/Library locations.
/// </summary>
public sealed class LinuxPlatformPathTests
{
    private const string XdgConfigHome = "/home/tester/.config";
    private const string XdgDataHome = "/home/tester/.local/share";
    private const string UserProfile = "/home/tester";

    [Fact]
    public void LinuxBasePath_UsesAbsoluteXdgOverride()
    {
        PlatformApplicationDataPathProvider.ResolveLinuxBasePath(
            "/mnt/config",
            UserProfile,
            ".config",
            "/fallback")
            .Should().Be("/mnt/config");
    }

    [Fact]
    public void LinuxBasePath_FallsBackToUserProfileWhenXdgOverrideIsMissingOrRelative()
    {
        PlatformApplicationDataPathProvider.ResolveLinuxBasePath(
            "relative/config",
            UserProfile,
            ".config",
            "/fallback")
            .Should().Be(Path.Combine(UserProfile, ".config"));

        PlatformApplicationDataPathProvider.ResolveLinuxBasePath(
            null,
            UserProfile,
            Path.Combine(".local", "share"),
            "/fallback")
            .Should().Be(Path.Combine(UserProfile, ".local", "share"));
    }

    [Fact]
    public void LinuxBasePath_UsesPlatformFallbackWhenUserProfileIsUnavailable()
    {
        PlatformApplicationDataPathProvider.ResolveLinuxBasePath(
            null,
            null,
            ".config",
            "/fallback")
            .Should().Be("/fallback");
    }

    [Fact]
    public void ApplicationDataDirectory_OnLinux_UsesXdgConfigBase()
    {
        var provider = new PlatformApplicationDataPathProvider(
            isMacOsProvider: () => false,
            userProfilePathProvider: () => UserProfile,
            applicationDataPathProvider: () => XdgConfigHome);

        provider.GetApplicationDataDirectory().Should().Be(XdgConfigHome);
    }

    [Fact]
    public void OptionsFilePath_OnLinux_LivesUnderXdgConfigProductDirectory()
    {
        var provider = new PlatformApplicationDataPathProvider(
            isMacOsProvider: () => false,
            userProfilePathProvider: () => UserProfile,
            applicationDataPathProvider: () => XdgConfigHome);

        var optionsPath = AppStoragePathPlanner.GetOptionsFilePath(provider);

        optionsPath.Should().Be(Path.Combine(
            XdgConfigHome,
            AppStoragePathPlanner.ProductDirectoryName,
            AppStoragePathPlanner.OptionsFileName));
        optionsPath.Should().NotContain("Library");
    }

    [Fact]
    public void DiagnosticsDirectory_OnLinux_LivesUnderXdgDataProductDirectory()
    {
        var provider = new PlatformAppDiagnosticsPathProvider(
            isMacOsProvider: () => false,
            userProfilePathProvider: () => UserProfile,
            localApplicationDataPathProvider: () => XdgDataHome);

        var diagnosticsDirectory = provider.GetDiagnosticsDirectory();

        diagnosticsDirectory.Should().Be(Path.Combine(
            XdgDataHome,
            AppStoragePathPlanner.ProductDirectoryName,
            AppStoragePathPlanner.DiagnosticsDirectoryName));
        diagnosticsDirectory.Should().NotContain("Library");
    }
}
