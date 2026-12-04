using System.Text.Json;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed class LinuxTestGateIsolationTests
{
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
        Mounts(run).Should().Contain("freex-linux-testgate-nuget:/nuget-cache");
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
        Mounts(run).Should().Contain("freex-linux-testgate-nuget:/nuget-cache");
        run.Should().NotContain("--name").And.NotContain("--cpus").And.NotContain("--memory");
        Value(run, "--ulimit").Should().Be("core=0");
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

    private static string Value(string[] args, string name) => args[Array.IndexOf(args, name) + 1];
    private static IEnumerable<string> Mounts(string[] args) => args.Select((arg, index) => (arg, index))
        .Where(item => item.arg == "-v").Select(item => args[item.index + 1]);

    // Docker is a function in this child PowerShell only. No engine, container or real volume is used.
    private sealed class Fixture : IDisposable
    {
        private readonly TestTemporaryDirectory _temporary = new("linux-gate-cli-");
        private string Root => _temporary.Path;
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

        public PowerShellResult Run(string arguments)
        {
            var bootstrap = Path.Combine(Root, "invoke.ps1");
            var script = """
                $ErrorActionPreference = 'Stop'
                function docker {
                    $callArgs = @($args | ForEach-Object { [string]$_ })
                    Add-Content -LiteralPath __CALLS__ -Value (ConvertTo-Json -Compress -InputObject $callArgs)
                    if ($callArgs[0] -eq 'run') {
                        $suffix = ':/run-gates.sh:ro'
                        $mount = $callArgs | Where-Object { $_.EndsWith($suffix) } | Select-Object -First 1
                        $innerPath = $mount.Substring(0, $mount.Length - $suffix.Length)
                        [System.IO.File]::WriteAllText(__INNER__, [System.IO.File]::ReadAllText($innerPath))
                    }
                    $global:LASTEXITCODE = 0
                }
                & __SCRIPT__ -ResultsDirectory artifacts/results __ARGUMENTS__
                """;
            static string Literal(string value) => "'" + value.Replace("'", "''") + "'";
            script = script.Replace("__CALLS__", Literal(CallsPath))
                .Replace("__INNER__", Literal(Path.Combine(Root, "captured-inner.sh")))
                .Replace("__SCRIPT__", Literal(Path.Combine(Root, "tools", "Run-LinuxTestGate.ps1")))
                .Replace("__ARGUMENTS__", arguments);
            File.WriteAllText(bootstrap, script);
            return TestProcessRunner.Run("pwsh", $"-NoProfile -File \"{bootstrap}\"", Root);
        }

        public void Dispose() => _temporary.Dispose();
    }
}
