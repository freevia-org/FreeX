using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using FluentAssertions;
using Xunit.Abstractions;

namespace FreeX.App.Host.Tests;

public sealed class LinuxTestGateIsolationTests(ITestOutputHelper output)
{
    [RequiresGitValidatorShellFact]
    public void StrictGeneratedValidatorAcceptsFreshStatcacheWithoutMaskingModifiedOrUntrackedInputs()
    {
        using var fixture = new Fixture();
        fixture.InitializeGit(linked: false);
        var result = fixture.Run("-ExpectedCommit " + fixture.Head);
        result.ExitCode.Should().Be(0, result.CombinedOutput);
        // Do not call status or build here: either can refresh the fresh read-tree index.
        fixture.Git("ls-files --debug Probe.cs", fixture.CapturedSource)
            .Should().Contain("ctime: 0:0").And.Contain("mtime: 0:0");
        var before = TestProcessRunner.Run("git", "diff-index --quiet HEAD --", fixture.CapturedSource);
        before.ExitCode.Should().Be(1, "an unrefreshed read-tree index reports changes even for identical source bytes");
        fixture.RunGeneratedValidator(ValidatorShell.Value!).ExitCode.Should().Be(0,
            "the actual emitted strict validator must refresh only file stat data before comparing bytes");

        var probe = Path.Combine(fixture.CapturedSource, "Probe.cs");
        var committed = File.ReadAllText(probe);
        File.AppendAllText(probe, "// modified after initial validation\n");
        fixture.RunGeneratedValidator(ValidatorShell.Value!).ExitCode.Should().NotBe(0);
        File.ReadAllText(probe).Should().Contain("modified after initial validation");
        File.WriteAllText(probe, committed);
        fixture.RunGeneratedValidator(ValidatorShell.Value!).ExitCode.Should().Be(0);
        var untracked = Path.Combine(fixture.CapturedSource, "NewInput.cs");
        File.WriteAllText(untracked, "public static class UntrackedInput { }");
        fixture.RunGeneratedValidator(ValidatorShell.Value!).ExitCode.Should().NotBe(0);
        File.ReadAllText(untracked).Should().Be("public static class UntrackedInput { }");
    }

    private static readonly Lazy<string?> ValidatorShell = new(FindValidatorShell);

    private static string? FindValidatorShell()
    {
        if (!OperatingSystem.IsWindows())
            return new[] { "/bin/bash", "/usr/bin/bash" }.FirstOrDefault(File.Exists);
        // Use the Git installation's shell, never the Windows/WSL bash launcher.
        try
        {
            var result = TestProcessRunner.Run("git", "--exec-path", Path.GetTempPath(), TimeSpan.FromSeconds(15));
            if (result.ExitCode != 0) return null;
            for (var parent = new DirectoryInfo(result.Output.Trim()); parent != null; parent = parent.Parent)
            {
                foreach (var relative in new[] { "bin/bash.exe", "usr/bin/bash.exe" })
                {
                    var shell = Path.Combine(parent.FullName, relative);
                    if (File.Exists(shell)) return shell;
                }
            }
        }
        catch (Exception) { return null; }
        return null;
    }

    private sealed class RequiresGitValidatorShellFactAttribute : FactAttribute
    {
        public RequiresGitValidatorShellFactAttribute(bool requireRsync = false)
        {
            foreach (var tool in new[] { ExternalToolPreconditions.PowerShell7, "git" }.Concat(requireRsync ? new[] { "rsync" } : Array.Empty<string>()))
            {
                if (!ExternalToolPreconditions.IsAvailable(tool))
                {
                    Skip = ExternalToolPreconditions.SkipReason(tool);
                    return;
                }
            }
            if (ValidatorShell.Value == null)
                Skip = "The emitted validator control requires host Bash or Git Bash (not WSL).";
        }
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7, "git", "dotnet")]
    public void OrdinaryGitSourceSuppliesIndependentMetadataAndActualSourceLink() => AssertGitSource(linked: false);

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7, "git", "dotnet")]
    public void DetachedLinkedWorktreeSuppliesIndependentMetadataAndActualSourceLink() => AssertGitSource(linked: true);

    private void AssertGitSource(bool linked)
    {
        using var fixture = new Fixture();
        fixture.InitializeGit(linked);
        var result = fixture.Run("");
        result.ExitCode.Should().Be(0, result.CombinedOutput);
        fixture.MetadataMountPath.Should().NotBeNull("Git-backed runs must supply actual self-contained repository metadata");
        Directory.Exists(fixture.MetadataMountPath!).Should().BeFalse("the wrapper must remove its own metadata staging directory");
        fixture.Git("rev-parse HEAD", fixture.CapturedSource).Should().Be(fixture.Head);
        fixture.Git("rev-list --count HEAD", fixture.CapturedSource).Should().Be("1");
        fixture.Git("remote get-url origin", fixture.CapturedSource).Should().Be(Fixture.Upstream);
        File.Exists(Path.Combine(fixture.CapturedSource, ".git", "commondir")).Should().BeFalse();
        File.Exists(Path.Combine(fixture.CapturedSource, ".git", "objects", "info", "alternates")).Should().BeFalse();
        fixture.Git("status --porcelain --untracked-files=no", fixture.CapturedSource).Should().BeEmpty();
        fixture.InnerScript.Should().Contain("--exclude='.git'");
        fixture.InnerScript.Should().Contain("/repo-git-src/").And.Contain("/repo/.git/");
        fixture.InnerScript.Should().NotContain("SourceRevisionId=");

        var build = TestProcessRunner.Run("dotnet",
            "build Probe.csproj --configuration Release --disable-build-servers -p:UseSharedCompilation=false -p:NodeReuse=false",
            fixture.CapturedSource, timeout: TimeSpan.FromMinutes(2));
        build.ExitCode.Should().Be(0, build.CombinedOutput);
        var binary = Path.Combine(fixture.CapturedSource, "bin", "Release", "net10.0", fixture.AssemblyName + ".dll");
        var pdb = Path.ChangeExtension(binary, ".pdb");
        Assembly.LoadFile(binary).GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Should().Be("1.0.0+" + fixture.Head);
        using var stream = File.OpenRead(pdb);
        using var provider = MetadataReaderProvider.FromPortablePdbStream(stream);
        var reader = provider.GetMetadataReader();
        using var binaryStream = File.OpenRead(binary);
        using var pe = new PEReader(binaryStream);
        var codeViewEntry = pe.ReadDebugDirectory().Single(entry => entry.Type == DebugDirectoryEntryType.CodeView);
        var codeView = pe.ReadCodeViewDebugDirectoryData(codeViewEntry);
        var pdbId = new BlobContentId(reader.DebugMetadataHeader!.Id);
        codeView.Guid.Should().Be(pdbId.Guid);
        codeViewEntry.Stamp.Should().Be(pdbId.Stamp);
        var sourceDocument = reader.Documents.Select(handle => reader.GetDocument(handle))
            .Single(item => reader.GetString(item.Name).Replace('\\', '/').EndsWith("/Probe.cs", StringComparison.Ordinal));
        reader.GetGuid(sourceDocument.HashAlgorithm).Should().Be(new Guid("8829D00F-11B8-4213-878B-770E8597AC16"));
        reader.GetBlobBytes(sourceDocument.Hash).Should().Equal(
            SHA256.HashData(File.ReadAllBytes(Path.Combine(fixture.CapturedSource, "Probe.cs"))));
        var link = reader.CustomDebugInformation.Select(handle => reader.GetCustomDebugInformation(handle))
            .Single(info => reader.GetGuid(info.Kind) == new Guid("CC110556-A091-4D38-9FEC-25AB9A351A6A"));
        using var document = JsonDocument.Parse(Encoding.UTF8.GetString(reader.GetBlobBytes(link.Value)));
        var urls = document.RootElement.GetProperty("documents").EnumerateObject().Select(pair => pair.Value.GetString()).ToArray();
        urls.Should().NotBeEmpty();
        urls.Should().OnlyContain(url => url != null && url.Contains("githubusercontent.com/example/freew-probe/" + fixture.Head, StringComparison.Ordinal));
        output.WriteLine($"Actual metadata build linked={linked}, commit={fixture.Head}, DLL={Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(binary)))}, PDB={Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(pdb)))}");
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7, "git")]
    public void DefaultGitRunPreservesDirtyWorkingBytesWithoutClaimingAnExactSnapshot()
    {
        using var fixture = new Fixture();
        fixture.InitializeGit(linked: false);
        fixture.ChangeTrackedSource();
        File.WriteAllText(Path.Combine(fixture.RootPath, "NewInput.cs"), "public static class UntrackedInput { }");
        var before = File.ReadAllText(Path.Combine(fixture.RootPath, "Probe.cs"));
        var result = fixture.Run("");
        result.ExitCode.Should().Be(0, result.CombinedOutput);
        File.ReadAllText(Path.Combine(fixture.RootPath, "Probe.cs")).Should().Be(before);
        File.ReadAllText(Path.Combine(fixture.CapturedSource, "Probe.cs")).Should().Be(before);
        File.ReadAllText(Path.Combine(fixture.CapturedSource, "NewInput.cs")).Should().Be("public static class UntrackedInput { }");
        result.CombinedOutput.Should().Contain("not an exact committed snapshot");
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7, "git")]
    public void StrictExpectedCommitAcceptsCleanGitAndRejectsDirtyOrWrongSourceBeforeDocker()
    {
        using (var clean = new Fixture())
        {
            clean.InitializeGit(linked: false);
            Directory.CreateDirectory(Path.Combine(clean.RootPath, ".dependencies"));
            File.WriteAllText(Path.Combine(clean.RootPath, ".dependencies", "ignored-cache.txt"), "independently pinned dependency bytes");
            var result = clean.Run("-ExpectedCommit " + clean.Head);
            result.ExitCode.Should().Be(0, result.CombinedOutput);
            clean.MetadataMountPath.Should().NotBeNull();
        }
        using (var dirty = new Fixture())
        {
            dirty.InitializeGit(linked: false);
            dirty.ChangeTrackedSource();
            var result = dirty.Run("-ExpectedCommit " + dirty.Head);
            result.ExitCode.Should().NotBe(0);
            result.NormalizedCombinedOutput.Should().Contain("ExpectedCommit requires a clean source worktree");
            dirty.Calls.Should().BeEmpty();
        }
        using (var wrong = new Fixture())
        {
            wrong.InitializeGit(linked: false);
            var result = wrong.Run("-ExpectedCommit " + new string('0', 40));
            result.ExitCode.Should().NotBe(0);
            result.NormalizedCombinedOutput.Should().Contain("ExpectedCommit does not match source HEAD");
            wrong.Calls.Should().BeEmpty();
        }
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7, "git")]
    public void StrictExpectedCommitRejectsUntrackedCompileInputBeforeDocker()
    {
        using var fixture = new Fixture();
        fixture.InitializeGit(linked: false);
        var source = Path.Combine(fixture.RootPath, "NewInput.cs");
        File.WriteAllText(source, "public static class UntrackedInput { }");
        var result = fixture.Run("-ExpectedCommit " + fixture.Head);
        result.ExitCode.Should().NotBe(0);
        result.NormalizedCombinedOutput.Should().Contain("ExpectedCommit requires a clean source worktree");
        fixture.Calls.Should().BeEmpty();
        File.ReadAllText(source).Should().Be("public static class UntrackedInput { }", "refusal must not reset working source");
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7)]
    public void StrictExpectedCommitRejectsNonGitSourceBeforeDocker()
    {
        using var fixture = new Fixture();
        var result = fixture.Run("-ExpectedCommit " + new string('0', 40));
        result.ExitCode.Should().NotBe(0);
        result.NormalizedCombinedOutput.Should().Contain("ExpectedCommit requires a Git source worktree");
        fixture.Calls.Should().BeEmpty();
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7, "git")]
    public void StrictExpectedCommitRejectsAWorkingSourceRaceBeforeRunningTheContainer()
    {
        using var fixture = new Fixture();
        fixture.InitializeGit(linked: false);
        fixture.MutateDuringImageInspection = true;
        var result = fixture.Run("-ExpectedCommit " + fixture.Head);
        result.ExitCode.Should().NotBe(0);
        result.NormalizedCombinedOutput.Should().Contain("ExpectedCommit requires a clean source worktree");
        fixture.Calls.Should().NotContain(args => args[0] == "run");
        File.ReadAllText(Path.Combine(fixture.RootPath, "Probe.cs")).Should().Contain("raced source");
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7)]
    public void IsolatedRunKeepsTheCanonicalGatesAndOrdinaryUserWhileBoundingOnlyItsContainer()
    {
        using var fixture = new Fixture();
        var result = fixture.Run("-IsolationKey freew-verifier -ContainerCpuCount 2 -ContainerMemoryGiB 6");
        result.ExitCode.Should().Be(0, result.CombinedOutput);
        var run = fixture.Calls.Single(args => args[0] == "run");
        Value(run, "--name").Should().Be("freex-linux-testgate-freew-verifier");
        Value(run, "--cpus").Should().Be("2");
        Value(run, "--memory").Should().Be("6g");
        Value(run, "--ulimit").Should().Be("core=0");
        Mounts(run).Should().Contain("freex-linux-testgate-repo-freew-verifier:/repo");
        Mounts(run).Should().Contain("freex-linux-testgate-nuget:/repo/.dependencies/nuget-packages");
        Mounts(run).Should().NotContain("freex-linux-testgate-repo:/repo");
        fixture.InnerScript.Should().Contain("for gate in alpha-linux beta-linux; do");
        fixture.InnerScript.Should().Contain("runuser -u app -- pwsh -NoProfile -File tools/Invoke-TestGate.ps1");
        fixture.InnerScript.Should().Contain("-Platform linux");
        fixture.InnerScript.Should().NotContain("args+=(-NoBuild)").And.NotContain("args+=(-NoRestore)");
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7)]
    public void OmittedOptionsRetainWarmVolumesAndEngineResourceDefaults()
    {
        using var fixture = new Fixture();
        var result = fixture.Run("");
        result.ExitCode.Should().Be(0, result.CombinedOutput);
        var run = fixture.Calls.Single(args => args[0] == "run");
        Mounts(run).Should().Contain("freex-linux-testgate-repo:/repo");
        Mounts(run).Should().Contain("freex-linux-testgate-nuget:/repo/.dependencies/nuget-packages");
        run.Should().NotContain("--name").And.NotContain("--cpus").And.NotContain("--memory");
        Value(run, "--ulimit").Should().Be("core=0");
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7, "dotnet")]
    public void SharedCacheMountMatchesRepositoryRestorePolicyAcrossConfigurationsAndIsolation()
    {
        foreach (var configuration in new[] { "Debug", "Release" })
        foreach (var isolated in new[] { false, true })
        {
            using var fixture = new Fixture();
            // Evaluate the real repository policy without running any restore, build or bootstrap target.
            var project = Path.Combine(fixture.RootPath, "storage-policy.proj");
            new XElement("Project",
                new XElement("PropertyGroup",
                    new XElement("Configuration", configuration),
                    new XElement("AvaloniaGridRepositoryRoot", fixture.RootPath)),
                new XElement("Import", new XAttribute("Project", WorkspaceFileLocator.Find(
                    "eng", "dependencies", "AvaloniaGridBootstrap.targets"))))
                .Save(project);
            var policy = TestProcessRunner.Run("dotnet",
                "msbuild \"" + project + "\" -nologo -getProperty:RestorePackagesPath", fixture.RootPath,
                timeout: TimeSpan.FromSeconds(30));
            policy.ExitCode.Should().Be(0, policy.CombinedOutput);
            var cacheRelative = Path.GetRelativePath(fixture.RootPath, policy.Output.Trim()).Replace('\\', '/');
            cacheRelative.Should().Be(".dependencies/nuget-packages",
                "the normal repository bootstrap owns the restore-cache location");
            var containerCache = "/repo/" + cacheRelative;

            var result = fixture.Run("-Configuration " + configuration +
                (isolated ? " -IsolationKey storage-contract" : ""));
            result.ExitCode.Should().Be(0, result.CombinedOutput);
            var run = fixture.Calls.Single(args => args[0] == "run");
            Mounts(run).Should().ContainSingle(mount => mount == "freex-linux-testgate-nuget:" + containerCache);
            Mounts(run).Should().NotContain("freex-linux-testgate-nuget:/nuget-cache");
            fixture.InnerScript.Should().Contain("export NUGET_PACKAGES=" + containerCache);
            fixture.InnerScript.Should().Contain("chown -R app:app /repo " + containerCache);
            fixture.InnerScript.Should().Contain("--exclude='/" + cacheRelative + "'");
            fixture.InnerScript.Should().Contain("-Configuration \"" + configuration + "\"");
            fixture.InnerScript.Should().NotContain("RestorePackagesPath=");
            fixture.InnerScript.Should().NotContain("args+=(-NoBuild)").And.NotContain("args+=(-NoRestore)");
            output.WriteLine($"Actual bootstrap cache policy {configuration}, isolated={isolated}: {containerCache}");
        }
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7)]
    public void InvalidIsolationAndResourceOptionsFailBeforeCallingDocker()
    {
        foreach (var arguments in new[]
        {
            "-IsolationKey ../another-volume", "-IsolationKey 'bad key'",
            "-ContainerCpuCount -1", "-ContainerMemoryGiB -1"
        })
        {
            using var fixture = new Fixture();
            var result = fixture.Run(arguments);
            result.ExitCode.Should().NotBe(0, arguments);
            fixture.Calls.Should().BeEmpty("parameter validation must precede all Docker operations");
        }
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7, "git")]
    public void SelectedManifestRequirementChoosesFullOrShallowHistory()
    {
        foreach (var selectRequiredGate in new[] { false, true })
        {
            using var fixture = new Fixture();
            fixture.RequireFullHistory("beta-linux");
            fixture.InitializeGit(linked: false);
            var result = fixture.Run("-GateId " + (selectRequiredGate ? "beta-linux" : "alpha-linux") + " -ExpectedCommit " + fixture.Head);
            result.ExitCode.Should().Be(0, result.CombinedOutput);
            fixture.Git("rev-parse --is-shallow-repository", fixture.CapturedSource).Should().Be(selectRequiredGate ? "false" : "true");
            fixture.Git("rev-list --count HEAD", fixture.CapturedSource).Should().Be(selectRequiredGate ? "2" : "1");
            fixture.Git("rev-parse HEAD", fixture.CapturedSource).Should().Be(fixture.Head);
            fixture.Git("remote get-url origin", fixture.CapturedSource).Should().Be(Fixture.Upstream);
            fixture.InnerScript.Should().Contain(selectRequiredGate ? "if [ 'true' = 'true' ]" : "if [ 'false' = 'true' ]");
        }
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7, "git")]
    public void DefaultLinuxSelectionHonorsAnyRequiredHistoryButIgnoresWindowsOnlyRequirements()
    {
        using (var required = new Fixture())
        {
            required.RequireFullHistory("beta-linux"); required.InitializeGit(linked: false);
            required.Run("").ExitCode.Should().Be(0);
            required.Git("rev-list --count HEAD", required.CapturedSource).Should().Be("2");
        }
        using (var otherPlatform = new Fixture())
        {
            otherPlatform.RequireFullHistory("windows-only"); otherPlatform.InitializeGit(linked: false);
            otherPlatform.Run("").ExitCode.Should().Be(0);
            otherPlatform.Git("rev-parse --is-shallow-repository", otherPlatform.CapturedSource).Should().Be("true");
        }
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7)]
    public void RequiredHistoryRejectsNonGitSourceBeforeDocker()
    {
        using var fixture = new Fixture(); fixture.RequireFullHistory("beta-linux");
        var result = fixture.Run("-GateId beta-linux");
        result.ExitCode.Should().NotBe(0);
        result.NormalizedCombinedOutput.Should().Contain("require full history from a Git source worktree");
        fixture.Calls.Should().BeEmpty();
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7, "git")]
    public void RequiredHistoryRejectsShallowSourceWithoutDeepeningOrWritingItsFiles()
    {
        using var fixture = new Fixture(); fixture.RequireFullHistory("beta-linux");
        fixture.InitializeGit(linked: false); fixture.MakeSourceShallow();
        var source = File.ReadAllText(Path.Combine(fixture.RootPath, "Probe.cs"));
        var result = fixture.Run("-GateId beta-linux -ExpectedCommit " + fixture.Head);
        result.ExitCode.Should().NotBe(0);
        result.NormalizedCombinedOutput.Should().Contain("source repository is shallow");
        fixture.Calls.Should().BeEmpty();
        fixture.Git("rev-parse --is-shallow-repository").Should().Be("true");
        File.ReadAllText(Path.Combine(fixture.RootPath, "Probe.cs")).Should().Be(source);
    }

    [RequiresExternalToolFact(ExternalToolPreconditions.PowerShell7, "git")]
    public void RequiredHistoryRefusesAHistoryRaceBeforeRunningTheContainer()
    {
        using var fixture = new Fixture(); fixture.RequireFullHistory("beta-linux");
        fixture.InitializeGit(linked: false); fixture.ShallowDuringImageInspection = true;
        var result = fixture.Run("-GateId beta-linux -ExpectedCommit " + fixture.Head);
        result.ExitCode.Should().NotBe(0);
        result.NormalizedCombinedOutput.Should().Contain("source repository is shallow");
        fixture.Calls.Should().NotContain(args => args[0] == "run");
        fixture.Git("rev-parse --is-shallow-repository").Should().Be("true");
    }

    [RequiresGitValidatorShellFact]
    public void RequiredGeneratedValidatorRejectsShallowHistoryWithTheSameHeadAndTree()
    {
        using var fixture = new Fixture(); fixture.RequireFullHistory("beta-linux");
        fixture.InitializeGit(linked: false);
        fixture.Run("-GateId beta-linux -ExpectedCommit " + fixture.Head).ExitCode.Should().Be(0);
        fixture.RunGeneratedValidator(ValidatorShell.Value!).ExitCode.Should().Be(0);
        var tree = fixture.Git("rev-parse HEAD^{tree}", fixture.CapturedSource);
        File.WriteAllText(Path.Combine(fixture.CapturedSource, ".git", "shallow"), fixture.Head + "\n");
        fixture.Git("rev-parse --is-shallow-repository", fixture.CapturedSource).Should().Be("true");
        fixture.Git("rev-parse HEAD", fixture.CapturedSource).Should().Be(fixture.Head);
        fixture.Git("rev-parse HEAD^{tree}", fixture.CapturedSource).Should().Be(tree);
        fixture.RunGeneratedValidator(ValidatorShell.Value!).ExitCode.Should().NotBe(0);
    }

    [RequiresGitValidatorShellFact(true)]
    public void GeneratedSyncExcludesHostCachesPreservesReceiverCachesAndTransfersTheRawFeed()
    {
        using var fixture = new Fixture(); fixture.Run("").ExitCode.Should().Be(0);
        fixture.InnerScript.Should().NotContain("--delete-excluded");
        var source = Path.Combine(fixture.RootPath, "sync-source");
        var target = Path.Combine(fixture.RootPath, "sync-target");
        foreach (var cache in new[] { "nuget-packages", "nuget-http-cache", "dotnet-home" })
        {
            var relative = Path.Combine(".dependencies", cache);
            Directory.CreateDirectory(Path.Combine(source, relative)); Directory.CreateDirectory(Path.Combine(target, relative));
            File.WriteAllText(Path.Combine(source, relative, "host-only"), "do not transfer host cache");
            File.WriteAllText(Path.Combine(target, relative, "linux-only"), "keep receiver cache");
        }
        var feed = Path.Combine(".dependencies", "avalonia-grid", "pinned-feed");
        Directory.CreateDirectory(Path.Combine(source, feed)); Directory.CreateDirectory(Path.Combine(target, feed));
        byte[] raw = [0, 1, 255, 13, 10, 0, 88];
        File.WriteAllBytes(Path.Combine(source, feed, "fixture.nupkg"), raw);
        File.WriteAllText(Path.Combine(source, feed, ".ready"), "raw fingerprint\n");
        File.WriteAllText(Path.Combine(target, feed, "stale"), "delete stale feed content");
        fixture.RunGeneratedSync(ValidatorShell.Value!, source, target).ExitCode.Should().Be(0);
        foreach (var cache in new[] { "nuget-packages", "nuget-http-cache", "dotnet-home" })
        {
            var relative = Path.Combine(".dependencies", cache);
            File.Exists(Path.Combine(target, relative, "host-only")).Should().BeFalse();
            File.ReadAllText(Path.Combine(target, relative, "linux-only")).Should().Be("keep receiver cache");
            File.ReadAllText(Path.Combine(source, relative, "host-only")).Should().Be("do not transfer host cache");
        }
        File.ReadAllBytes(Path.Combine(target, feed, "fixture.nupkg")).Should().Equal(raw);
        File.ReadAllText(Path.Combine(target, feed, ".ready")).Should().Be("raw fingerprint\n");
        File.Exists(Path.Combine(target, feed, "stale")).Should().BeFalse();
    }

    private static string Value(string[] args, string name) => args[Array.IndexOf(args, name) + 1];
    private static IEnumerable<string> Mounts(string[] args) => args.Select((arg, index) => (arg, index))
        .Where(item => item.arg == "-v").Select(item => args[item.index + 1]);

    // Docker is a function in this child PowerShell only. No engine, container or real volume is used.
    private sealed class Fixture : IDisposable
    {
        private readonly TestTemporaryDirectory _temporary = new("linux-gate-cli-");
        private string? _linkedRoot;
        private string? _shallowRoot;
        private string Root => _shallowRoot ?? _linkedRoot ?? _temporary.Path;
        public string RootPath => Root;
        public string Head { get; private set; } = "";
        public const string Upstream = "https://github.com/example/freew-probe.git";
        public string AssemblyName { get; } = "ProvenanceProbe" + Guid.NewGuid().ToString("N");
        public bool MutateDuringImageInspection { get; set; }
        public bool ShallowDuringImageInspection { get; set; }
        public string CapturedSource => Path.Combine(_temporary.Path, "captured-source");
        public string? MetadataMountPath => File.Exists(Path.Combine(Root, "captured-mount.txt"))
            ? File.ReadAllText(Path.Combine(Root, "captured-mount.txt")) : null;
        private string CallsPath => Path.Combine(Root, "docker-calls.jsonl");
        public string InnerScript => File.ReadAllText(Path.Combine(Root, "captured-inner.sh"));
        public string[][] Calls => File.Exists(CallsPath)
            ? File.ReadAllLines(CallsPath).Select(line => JsonSerializer.Deserialize<string[]>(line)!).ToArray()
            : [];

        public Fixture()
        {
            Directory.CreateDirectory(Path.Combine(Root, "tools", "LinuxTestGate"));
            Directory.CreateDirectory(Path.Combine(Root, "eng"));
            foreach (var name in new[] { "Run-LinuxTestGate.ps1", "ToolScriptSupport.ps1" })
                File.Copy(WorkspaceFileLocator.FindToolScript(name), Path.Combine(Root, "tools", name));
            File.WriteAllText(Path.Combine(Root, "tools", "LinuxTestGate", "Dockerfile"), "FROM scratch\n");
            File.WriteAllText(Path.Combine(Root, "eng", "test-gates.json"), """
                {"schemaVersion":1,"gates":[
                  {"id":"alpha-linux","gate":"commit","platforms":["linux"]},
                  {"id":"windows-only","gate":"commit","platforms":["windows"]},
                  {"id":"beta-linux","gate":"commit","platforms":["linux","windows"]},
                  {"id":"release-only","gate":"release","platforms":["linux"]}
                ]}
                """);
        }

        public void RequireFullHistory(string gateId)
        {
            var manifest = Path.Combine(Root, "eng", "test-gates.json");
            var source = File.ReadAllText(manifest);
            var id = "\"id\":\"" + gateId + "\"";
            source.Should().Contain(id);
            File.WriteAllText(manifest, source.Replace(id, id + ",\"requiresFullHistory\":true", StringComparison.Ordinal));
        }

        public void MakeSourceShallow()
        {
            var sourceUri = new Uri(Path.GetFullPath(Root)).AbsoluteUri;
            var clone = Path.Combine(_temporary.Path, "shallow-source");
            Git("clone --quiet --no-local --depth 1 \"" + sourceUri + "\" \"" + clone + "\"");
            _shallowRoot = clone;
            Git("rev-parse --is-shallow-repository").Should().Be("true");
        }

        public void InitializeGit(bool linked)
        {
            File.WriteAllText(Path.Combine(Root, ".gitignore"), "invoke.ps1\ndocker-calls.jsonl\ncaptured-*\nlinked-source/\nshallow-source/\nartifacts/\nbin/\nobj/\n.dependencies/\n");
            File.WriteAllText(Path.Combine(Root, ".gitattributes"), "*.cs text eol=lf\n*.ps1 text eol=lf\n");
            File.WriteAllText(Path.Combine(Root, "Probe.cs"), "public static class Probe { public static int Value => 1; }\n");
            File.WriteAllText(Path.Combine(Root, "Probe.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><AssemblyName>" + AssemblyName + "</AssemblyName><ContinuousIntegrationBuild>true</ContinuousIntegrationBuild><DebugType>portable</DebugType></PropertyGroup></Project>");
            File.WriteAllText(Path.Combine(Root, "NuGet.Config"), "<configuration><packageSources><clear /></packageSources></configuration>");
            Git("init --initial-branch main");
            Git("remote add origin " + Upstream);
            Git("add .");
            Git("-c user.name=Fixture -c user.email=fixture@example.invalid commit -m initial");
            File.AppendAllText(Path.Combine(Root, "Probe.cs"), "// second committed source\n");
            Git("add Probe.cs");
            Git("-c user.name=Fixture -c user.email=fixture@example.invalid commit -m second");
            Head = Git("rev-parse HEAD");
            if (linked)
            {
                var path = Path.Combine(_temporary.Path, "linked-source");
                Git("worktree add --detach \"" + path + "\" HEAD");
                _linkedRoot = path;
            }
        }

        public void ChangeTrackedSource() => File.AppendAllText(Path.Combine(Root, "Probe.cs"), "// changed working source\n");

        public string Git(string arguments, string? directory = null)
        {
            var result = TestProcessRunner.Run("git", arguments, directory ?? Root);
            result.ExitCode.Should().Be(0, result.CombinedOutput);
            return result.Output.Trim();
        }

        public PowerShellResult RunGeneratedValidator(string shell)
        {
            var inner = InnerScript;
            var start = inner.IndexOf("validate_git_source() {", StringComparison.Ordinal);
            start.Should().BeGreaterThanOrEqualTo(0);
            var end = inner.IndexOf("\n}\n", start, StringComparison.Ordinal);
            end.Should().BeGreaterThan(start);
            static string Literal(string value) => "'" + value.Replace("'", "'\\''") + "'";
            var function = inner[start..(end + 2)].Replace("/repo", Literal(CapturedSource), StringComparison.Ordinal);
            var script = "set -euo pipefail\n" +
                // Host adapter only: execute actual Git commands as this test's user.
                // Container app UID/chown behavior remains a separate runtime obligation.
                "runuser() { test \"$1\" = '-u'; test \"$2\" = 'app'; test \"$3\" = '--'; shift 3; \"$@\"; }\n" +
                function + "\nvalidate_git_source\n";
            var path = Path.Combine(Root, "captured-validator.sh");
            File.WriteAllText(path, script);
            return TestProcessRunner.Run(shell, "\"" + path + "\"", CapturedSource, TimeSpan.FromSeconds(30));
        }

        public PowerShellResult RunGeneratedSync(string shell, string source, string destination)
        {
            var inner = InnerScript;
            var start = inner.IndexOf("rsync -a --delete", StringComparison.Ordinal);
            var tail = "/repo-src/ /repo/";
            start.Should().BeGreaterThanOrEqualTo(0);
            var end = inner.IndexOf(tail, start, StringComparison.Ordinal) + tail.Length;
            end.Should().BeGreaterThan(start);
            static string Literal(string value) => "'" + value.Replace("'", "'\\''") + "'";
            var sync = inner[start..end].Replace("/repo-src/", Literal(source + Path.DirectorySeparatorChar), StringComparison.Ordinal)
                .Replace("/repo/", Literal(destination + Path.DirectorySeparatorChar), StringComparison.Ordinal);
            var path = Path.Combine(Root, "captured-sync.sh");
            File.WriteAllText(path, "set -euo pipefail\n" + sync + "\n");
            return TestProcessRunner.Run(shell, "\"" + path + "\"", Root, TimeSpan.FromSeconds(30));
        }

        public PowerShellResult Run(string arguments)
        {
            var bootstrap = Path.Combine(Root, "invoke.ps1");
            var script = """
                $ErrorActionPreference = 'Stop'
                function docker {
                    $callArgs = @($args | ForEach-Object { [string]$_ })
                    Add-Content -LiteralPath __CALLS__ -Value (ConvertTo-Json -Compress -InputObject $callArgs)
                    if (__MUTATE__ -and $callArgs[0] -eq 'image' -and $callArgs[1] -eq 'inspect') {
                        Add-Content -LiteralPath __PROBE__ -Value '// raced source'
                    }
                    if (__SHALLOW__ -and $callArgs[0] -eq 'image' -and $callArgs[1] -eq 'inspect') {
                        [System.IO.File]::WriteAllText((Join-Path __ROOT__ '.git/shallow'), __HEAD__ + "`n")
                    }
                    if ($callArgs[0] -eq 'run') {
                        $suffix = ':/run-gates.sh:ro'
                        $mount = $callArgs | Where-Object { $_.EndsWith($suffix) } | Select-Object -First 1
                        $innerPath = $mount.Substring(0, $mount.Length - $suffix.Length)
                        [System.IO.File]::WriteAllText(__INNER__, [System.IO.File]::ReadAllText($innerPath))
                        $gitSuffix = ':/repo-git-src:ro'
                        $gitMount = @($callArgs | Where-Object { $_.EndsWith($gitSuffix) })
                        if ($gitMount.Count -eq 1) {
                            $metadataPath = $gitMount[0].Substring(0, $gitMount[0].Length - $gitSuffix.Length)
                            [System.IO.File]::WriteAllText(__MOUNT__, $metadataPath)
                            New-Item -ItemType Directory -Path __CAPTURE__ -Force | Out-Null
                            Copy-Item -LiteralPath $metadataPath -Destination (Join-Path __CAPTURE__ '.git') -Recurse
                            $sourceSuffix = ':/repo-src:ro'
                            $sourceMount = @($callArgs | Where-Object { $_.EndsWith($sourceSuffix) })
                            if ($sourceMount.Count -ne 1) { throw 'Expected one source mount.' }
                            $actualSource = $sourceMount[0].Substring(0, $sourceMount[0].Length - $sourceSuffix.Length)
                            $files = @(& git --git-dir $metadataPath --work-tree $actualSource ls-files --cached --others --exclude-standard)
                            foreach ($file in $files) {
                                $target = Join-Path __CAPTURE__ $file
                                New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
                                Copy-Item -LiteralPath (Join-Path $actualSource $file) -Destination $target
                            }
                        }
                    }
                    $global:LASTEXITCODE = 0
                }
                try {
                    & __SCRIPT__ -ResultsDirectory artifacts/results __ARGUMENTS__
                }
                catch {
                    [Console]::Error.WriteLine($_.Exception.ToString())
                    exit 1
                }
                """;
            static string Literal(string value) => "'" + value.Replace("'", "''") + "'";
            script = script.Replace("__CALLS__", Literal(CallsPath))
                .Replace("__INNER__", Literal(Path.Combine(Root, "captured-inner.sh")))
                .Replace("__MOUNT__", Literal(Path.Combine(Root, "captured-mount.txt")))
                .Replace("__CAPTURE__", Literal(CapturedSource))
                .Replace("__PROBE__", Literal(Path.Combine(Root, "Probe.cs")))
                .Replace("__MUTATE__", MutateDuringImageInspection ? "$true" : "$false")
                .Replace("__SHALLOW__", ShallowDuringImageInspection ? "$true" : "$false")
                .Replace("__ROOT__", Literal(Root))
                .Replace("__HEAD__", Literal(Head))
                .Replace("__SCRIPT__", Literal(Path.Combine(Root, "tools", "Run-LinuxTestGate.ps1")))
                .Replace("__ARGUMENTS__", arguments);
            File.WriteAllText(bootstrap, script);
            return TestProcessRunner.Run("pwsh", $"-NoProfile -File \"{bootstrap}\"", Root);
        }

        public void Dispose()
        {
            if (_linkedRoot != null)
                Git("worktree remove --force \"" + _linkedRoot + "\"", _temporary.Path);
            foreach (var file in Directory.EnumerateFiles(_temporary.Path, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            _temporary.Dispose();
        }
    }
}
