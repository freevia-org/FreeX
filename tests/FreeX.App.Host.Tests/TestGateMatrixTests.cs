using System.IO;
using System.Text.Json;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed class TestGateMatrixTests
{
    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7)]
    public void Matrix_CoversEveryManifestGatePlatformPairAndLimitsFullHistoryCheckout()
    {
        var repositoryRoot = WorkspaceFileLocator.FindWorkspaceRoot();
        var result = PowerShellScriptRunner.RunToolScriptWithPwsh(
            "Get-TestGateMatrix.ps1",
            repositoryRoot,
            "-Gate all");

        result.ExitCode.Should().Be(0, result.CombinedOutput);
        using var document = JsonDocument.Parse(result.Output.Trim());
        var entries = document.RootElement.GetProperty("include").EnumerateArray().ToArray();

        using var manifest = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(repositoryRoot, "eng", "test-gates.json")));
        var expectedEntries = manifest.RootElement.GetProperty("gates")
            .EnumerateArray()
            .SelectMany(gate => gate.GetProperty("platforms").EnumerateArray()
                .SelectMany(platform => Enumerable.Range(0, PartitionCount(gate, platform.GetString()!))
                    .Select(partitionIndex => new
                    {
                        GateId = gate.GetProperty("id").GetString(),
                        App = gate.GetProperty("app").GetString(),
                        Platform = platform.GetString(),
                        FetchDepth = gate.TryGetProperty("requiresFullHistory", out var property) && property.GetBoolean()
                            ? 0
                            : 1,
                        PartitionIndex = partitionIndex,
                        PartitionCount = PartitionCount(gate, platform.GetString()!),
                    })))
            .ToArray();

        entries.Should().HaveCount(expectedEntries.Length);
        entries.Select(entry => new
            {
                GateId = entry.GetProperty("gateId").GetString(),
                App = entry.GetProperty("app").GetString(),
                Platform = entry.GetProperty("platform").GetString(),
                FetchDepth = entry.GetProperty("fetchDepth").GetInt32(),
                PartitionIndex = entry.GetProperty("partitionIndex").GetInt32(),
                PartitionCount = entry.GetProperty("partitionCount").GetInt32(),
            })
            .Should().BeEquivalentTo(expectedEntries);
        entries.Select(entry => entry.GetProperty("app").GetString())
            .Should().Contain(new[] { "FreeX", "FreeW", "FreeP" });
        entries.Select(entry => entry.GetProperty("platform").GetString())
            .Should().Contain(new[] { "windows", "linux", "macos" });
    }

    // "platformPartitions" overrides "partitions" for one platform (freex-avalonia: 4 on Windows).
    private static int PartitionCount(JsonElement gate, string platform) =>
        gate.TryGetProperty("platformPartitions", out var overrides) &&
        overrides.TryGetProperty(platform, out var platformCount)
            ? platformCount.GetInt32()
            : gate.TryGetProperty("partitions", out var count) ? count.GetInt32() : 1;

    [Fact]
    public void CanonicalCi_FailsVisibleProjectsAndCapturesBoundedHangDiagnostics()
    {
        var workflow = WorkspaceFileLocator.ReadAllText(".github", "workflows", "ci.yml");
        var runner = WorkspaceFileLocator.ReadAllText("tools", "Invoke-TestGate.ps1");

        workflow.Should().NotContain("-RetryFailedProjectCount");
        workflow.Should().Contain("-HangTimeout 15m");
        workflow.Should().Contain("\"**/TestResults/**\"");
        runner.Should().Contain("[int]$RetryFailedProjectCount = 0");
        runner.Should().Contain("[string]$HangTimeout = \"15m\"");
        runner.Should().Contain("\"--blame-hang-timeout\", $HangTimeout");
    }

    [Fact]
    public void Manifest_ReservesUiHostsForReleaseAndShardsEveryWpfBatch()
    {
        using var manifest = JsonDocument.Parse(WorkspaceFileLocator.ReadAllText("eng", "test-gates.json"));
        var gates = manifest.RootElement.GetProperty("gates").EnumerateArray().ToArray();

        gates.Single(gate => gate.GetProperty("id").GetString() == "freex-wpf-shell")
            .GetProperty("gate").GetString().Should().Be("release");
        var batches = gates.Where(gate => gate.GetProperty("id").GetString()!.StartsWith("freex-wpf-host-batch", StringComparison.Ordinal)).ToArray();
        batches.Should().HaveCount(7);
        batches.Should().OnlyContain(gate =>
            gate.GetProperty("gate").GetString() == "release" &&
            gate.GetProperty("projects").GetArrayLength() == 1);

        var renderEvidence = gates.Where(gate =>
            gate.GetProperty("id").GetString()!.StartsWith("freex-render-evidence-", StringComparison.Ordinal)).ToArray();
        renderEvidence.Should().HaveCount(2);
        renderEvidence.Sum(gate => gate.GetProperty("projects").GetArrayLength()).Should().Be(8);
        renderEvidence.SelectMany(gate => gate.GetProperty("projects").EnumerateArray())
            .Select(project => project.GetString()).Should().OnlyHaveUniqueItems();
        renderEvidence.Should().OnlyContain(gate =>
            gate.GetProperty("gate").GetString() == "release" &&
            gate.GetProperty("platforms").GetArrayLength() == 3 &&
            gate.GetProperty("projects").GetArrayLength() == 4);
    }

    [Fact]
    public void Manifest_FoldsPlatformNeutralSuitesIntoLinux_CoalescesUnixSuites_AndPartitionsTheLongAvaloniaLane()
    {
        using var manifest = JsonDocument.Parse(WorkspaceFileLocator.ReadAllText("eng", "test-gates.json"));
        var gates = manifest.RootElement.GetProperty("gates").EnumerateArray().ToArray();

        gates.Should().NotContain(gate =>
            gate.GetProperty("id").GetString()!.EndsWith("-neutral", StringComparison.Ordinal));
        var platformSpecificProjects = gates
            .Where(gate => gate.TryGetProperty("platformProjects", out _))
            .Select(gate => gate.GetProperty("platformProjects"))
            .ToArray();
        platformSpecificProjects.Should().HaveCount(3);
        platformSpecificProjects.Should().OnlyContain(projects =>
            projects.EnumerateObject().Select(property => property.Name).SequenceEqual(new[] { "linux" }));

        var portable = gates.Where(gate =>
            gate.GetProperty("id").GetString()!.EndsWith("-portable", StringComparison.Ordinal)).ToArray();
        portable.Should().HaveCount(3);
        portable.Where(gate => gate.GetProperty("id").GetString() != "freex-core-portable")
            .Should().OnlyContain(gate =>
            gate.GetProperty("platforms").EnumerateArray().Select(value => value.GetString())
                .SequenceEqual(new[] { "windows", "linux", "macos" }));
        portable.Single(gate => gate.GetProperty("id").GetString() == "freex-core-portable")
            .GetProperty("platforms").EnumerateArray().Select(value => value.GetString())
            .Should().Equal("windows");

        var unix = gates.Single(gate => gate.GetProperty("id").GetString() == "freex-portable-unix");
        unix.GetProperty("platforms").EnumerateArray().Select(value => value.GetString())
            .Should().Equal("linux");
        unix.GetProperty("projects").GetArrayLength().Should().Be(9);

        var avalonia = gates.Single(gate => gate.GetProperty("id").GetString() == "freex-avalonia");
        avalonia.GetProperty("partitions").GetInt32().Should().Be(2);
        avalonia.GetProperty("partitionProjects").EnumerateArray().Select(value => value.GetString())
            .Should().Equal("tests/FreeX.App.Avalonia.Tests/FreeX.App.Avalonia.Tests.csproj");

        var partitioner = WorkspaceFileLocator.ReadAllText("tools", "Get-TestProjectPartitionFilter.ps1");
        partitioner.Should().Contain("$inlineDataAttributePattern");
        partitioner.Should().Contain("[Math]::Max($theoryCount, $inlineDataCount)");
    }

    [Fact]
    public void Manifest_MovesExpensiveMacOsLegsFromPushCiToTheReleaseTierWithoutLosingMacOsCoverage()
    {
        using var manifest = JsonDocument.Parse(WorkspaceFileLocator.ReadAllText("eng", "test-gates.json"));
        var gates = manifest.RootElement.GetProperty("gates").EnumerateArray().ToArray();
        string[] PlatformsOf(JsonElement gate) =>
            gate.GetProperty("platforms").EnumerateArray().Select(value => value.GetString()!).ToArray();
        string[] ProjectsOf(JsonElement gate) =>
            gate.GetProperty("projects").EnumerateArray().Select(value => value.GetString()!).ToArray();

        // Push CI: the two expensive FreeX macOS legs are gone (the cheap FreeW/FreeP macOS legs stay).
        var commitMacOs = gates.Where(gate =>
                gate.GetProperty("gate").GetString() == "commit" && PlatformsOf(gate).Contains("macos"))
            .Select(gate => gate.GetProperty("id").GetString())
            .ToArray();
        commitMacOs.Should().BeEquivalentTo(new[] { "freew-core-portable", "freep-core-portable" });
        PlatformsOf(gates.Single(gate => gate.GetProperty("id").GetString() == "freex-avalonia"))
            .Should().Equal("windows", "linux");

        // Release tier: the same projects, same partitioning, still on macOS.
        var commitUnix = gates.Single(gate => gate.GetProperty("id").GetString() == "freex-portable-unix");
        var commitAvalonia = gates.Single(gate => gate.GetProperty("id").GetString() == "freex-avalonia");
        var releaseUnix = gates.Single(gate => gate.GetProperty("id").GetString() == "freex-portable-unix-macos");
        var releaseAvalonia = gates.Single(gate => gate.GetProperty("id").GetString() == "freex-avalonia-macos");
        foreach (var leg in new[] { releaseUnix, releaseAvalonia })
        {
            leg.GetProperty("gate").GetString().Should().Be("release");
            PlatformsOf(leg).Should().Equal("macos");
        }

        ProjectsOf(releaseUnix).Should().BeEquivalentTo(ProjectsOf(commitUnix));
        ProjectsOf(releaseAvalonia).Should().BeEquivalentTo(ProjectsOf(commitAvalonia));
        releaseAvalonia.GetProperty("partitions").GetInt32()
            .Should().Be(commitAvalonia.GetProperty("partitions").GetInt32());
        releaseAvalonia.GetProperty("requiresFullHistory").GetBoolean().Should().BeTrue();
        // Split so the nine-project macOS leg is no longer the single longest macOS job (run 44885755819).
        releaseUnix.GetProperty("partitions").GetInt32().Should().Be(2);
    }

    [Fact]
    public void CodeQl_UsesProductionOnlyNoBuildScope()
    {
        var workflow = WorkspaceFileLocator.ReadAllText(".github", "workflows", "codeql.yml");
        var config = WorkspaceFileLocator.ReadAllText(".github", "codeql", "codeql-config.yml");

        workflow.Should().Contain("build-mode: none");
        workflow.Should().Contain("config-file: ./.github/codeql/codeql-config.yml");
        config.Should().Contain("paths-ignore:");
        config.Should().Contain("- tests/**");
        config.Should().Contain("- freew/**/*Tests/**");
        config.Should().Contain("- freep/**/*Tests/**");
        config.Should().Contain("- tools/**");
    }
}
