using System.IO;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

/// <summary>
/// Keeps shared test infrastructure single-sourced: headless Avalonia test applications derive from
/// <c>HeadlessFluentApplication</c> and migrated tests clean up through <c>TestTemporaryDirectory</c>
/// instead of re-declaring either.
/// </summary>
public sealed class TestInfrastructureCentralizationTests
{
    private static readonly Regex InlineFluentInitialize = new(
        @"override\s+void\s+Initialize\(\)\s*=>\s*Styles\.Add\(new\s+(global::)?(Avalonia\.Themes\.Fluent\.)?FluentTheme\(\)\)",
        RegexOptions.CultureInvariant);

    [Fact]
    public void HeadlessAvaloniaTestApplications_DeriveFromTheSharedFluentApplication()
    {
        var root = WorkspaceFileLocator.FindWorkspaceRoot();
        var redeclared = new List<string>();
        foreach (var file in EnumerateTestSources(root))
        {
            if (InlineFluentInitialize.IsMatch(File.ReadAllText(file)))
            {
                redeclared.Add(Path.GetRelativePath(root, file));
            }
        }

        redeclared.Should().BeEmpty(
            "headless test applications derive from HeadlessFluentApplication (tests/SharedTestInfrastructure/Avalonia) instead of re-declaring the Fluent theme setup");

        var shared = WorkspaceFileLocator.ReadAllText("tests", "SharedTestInfrastructure", "Avalonia", "HeadlessFluentApplication.cs");
        shared.Should().Contain("class HeadlessFluentApplication : Application")
            .And.Contain("Styles.Add(new FluentTheme())");
    }

    [Theory]
    [InlineData("tests/Free.Shared.AppServices.Tests/AtomicExportExecutorTests.cs")]
    [InlineData("tests/Free.Shared.AppServices.Tests/AutosaveApplicationProfileTests.cs")]
    [InlineData("tests/Free.Shared.AppServices.Tests/AutosaveDocumentSessionTests.cs")]
    [InlineData("tests/Free.Shared.AppServices.Tests/AutosaveRecoveryWorkflowCoreTests.cs")]
    [InlineData("tests/Free.Shared.AppServices.Tests/R191_JsonSettingsStoreQuarantineTests.cs")]
    [InlineData("tests/Free.Shared.AppServices.Tests/R304_SisterAppOptionsPersistenceRoundTripTests.cs")]
    [InlineData("tests/Free.Shared.Shell.Avalonia.Tests/AvaloniaAutosaveHostTests.cs")]
    [InlineData("tests/Free.Shared.Shell.Wpf.Tests/WpfAutosaveHostTests.cs")]
    [InlineData("tests/FreeX.App.Avalonia.Tests/R119_FileOperationCancelTests.cs")]
    [InlineData("tests/FreeX.App.Avalonia.Tests/SharedProgressReportingF2StatusBarProgressBarTests.cs")]
    [InlineData("tests/FreeX.App.Services.Tests/R303_AppOptionsPersistenceRoundTripTests.cs")]
    [InlineData("tests/FreeX.App.Services.Tests/Updates/R617_UpdateFeedIsScopedToTheInstalledAppTests.cs")]
    public void MigratedTests_UseTheSharedTemporaryDirectoryHelper(string relativePath)
    {
        var source = WorkspaceFileLocator.ReadAllText(relativePath.Split('/'));

        source.Should().Contain("TestTemporaryDirectory")
            .And.NotContain("Directory.Delete(_")
            .And.NotContain("Path.GetTempPath()");
    }

    /// <summary>
    /// Test files that legitimately call <c>Directory.Delete(</c> without hand-rolling temporary-directory
    /// cleanup. Every other test file creates and removes its temporary directories through
    /// <c>TestTemporaryDirectory</c>, which owns the temp root, the random name and the lock-retry cleanup.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> DirectoryDeleteAllowList =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["freep/TestSupport/HostAccess.Avalonia/AutosaveAdapter.TestAccess.cs"] =
                "test hook compiled into the FreeP Avalonia app assembly (FreePHostAccess builds), where the test-only TestTemporaryDirectory is not available; removes only its private headless autosave stores under a CreateTempSubdirectory root",
            ["freep/FreeP.App.Host.Tests/R139_ExportPdfFeedbackPortCrossThreadTests.cs"] =
                "file-system port adapter that forwards DeleteDirectory to the real file system",
            ["freep/FreeP.App.Presentation.Tests/PresentationFileCommandSessionTests.cs"] =
                "file-system port adapter that forwards DeleteDirectory to the real file system",
            ["tests/Free.Shared.AppServices.Tests/AtomicExportExecutorTests.cs"] =
                "file-system port adapter that forwards DeleteDirectory to the real file system",
            ["tests/FreeX.App.Services.Tests/TemporaryResourceLeaseTests.cs"] =
                "file-system port adapter that forwards DeleteDirectory to the real file system",
            ["tests/FreeX.App.Avalonia.Tests/BackstageHomePaneRefreshesOnDeferredExistenceProbeTests.cs"] =
                "removes the per-test product folder under the real ApplicationData root, not a temp directory",
            ["tests/FreeX.App.Avalonia.Tests/MacOsAtomicExportTransactionTests.cs"] =
                "cleans only the OS-owned native replacement directories created by the macOS integration test",
            ["tests/FreeX.App.Avalonia.Tests/MacOsWorkbookSaveTransactionTests.cs"] =
                "cleans only the OS-owned native staging directories created by the macOS integration tests",
            ["tests/FreeX.App.Avalonia.Tests/BackstageWpfParityPaneTests.cs"] =
                "removes the per-test product folder under the real ApplicationData root, not a temp directory",
            ["tests/FreeX.App.Avalonia.Tests/PrintWorkflowPrinterAvailabilityTests.cs"] =
                "removes the per-test product folder under the real ApplicationData root, not a temp directory",
            ["tests/FreeX.App.Avalonia.Tests/BackstageNewPaneTests.cs"] =
                "removes the per-test product folder under the real ApplicationData root, not a temp directory",
            ["tests/FreeX.App.Avalonia.Tests/RecentFilesFreshAcrossWindowsTests.cs"] =
                "removes the per-test product folder under the real ApplicationData root, not a temp directory",
            ["tests/FreeX.App.Host.Tests/R115_SaveGateSiblingWindowRaceTests.cs"] =
                "needs a 30 second lock-retry window to outlast a parked background save; the shared helper retries for 3 seconds",
            ["tests/FreeX.Tools.Tests/MacOsPublicPreviewReadinessPreflightTests.cs"] =
                "deletes an emptied fixture directory as the scenario under test, not as cleanup",
            ["tests/FreeX.Tools.Tests/TestInfrastructureCentralizationTests.cs"] =
                "names the call as text in this guard",
        };

    /// <summary>Matches a call to <c>Directory.Delete</c> however the call is spaced.</summary>
    private static readonly Regex DirectoryDeleteCall = new(@"Directory\.Delete\s*\(", RegexOptions.Compiled);

    [Fact]
    public void TestSources_DoNotHandRollTemporaryDirectoryCleanup()
    {
        var root = WorkspaceFileLocator.FindWorkspaceRoot();
        var offenders = new List<string>();
        var stale = new List<string>();
        var allowedSeen = new HashSet<string>(StringComparer.Ordinal);

        var scanned = 0;
        foreach (var file in EnumerateTestSources(root))
        {
            scanned++;
            if (!DirectoryDeleteCall.IsMatch(File.ReadAllText(file)))
            {
                continue;
            }

            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (DirectoryDeleteAllowList.ContainsKey(relative))
            {
                allowedSeen.Add(relative);
            }
            else
            {
                offenders.Add(relative);
            }
        }

        foreach (var allowed in DirectoryDeleteAllowList.Keys)
        {
            if (!allowedSeen.Contains(allowed))
            {
                stale.Add(allowed);
            }
        }

        scanned.Should().BeGreaterThan(500, "the scan must actually reach the test sources, otherwise it passes vacuously");
        offenders.Should().BeEmpty(
            "temporary test directories are created and removed through TestTemporaryDirectory "
            + "(tests/SharedTestInfrastructure); add a genuine non-temp deletion to DirectoryDeleteAllowList with a reason instead");
        stale.Should().BeEmpty(
            "every DirectoryDeleteAllowList entry must still call Directory.Delete( - remove entries for files that no longer do");
    }

    private static IEnumerable<string> EnumerateTestSources(string root)
    {
        foreach (var directory in new[] { "tests", "freew", "freep" })
        {
            var path = Path.Combine(root, directory);
            if (!Directory.Exists(path))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(root, file);
                if (relative.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || relative.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || relative.Contains("SharedTestInfrastructure", StringComparison.Ordinal)
                    || !(relative.Contains("Tests", StringComparison.Ordinal)
                        || relative.Contains("TestSupport", StringComparison.Ordinal)
                        || relative.Contains("Fixtures", StringComparison.Ordinal)))
                {
                    continue;
                }

                yield return file;
            }
        }
    }
}
