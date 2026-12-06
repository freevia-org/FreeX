using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Avalonia.Headless;
using Avalonia.Threading;

namespace FreeW.App.Avalonia.Rendering.Tests;

[Collection("Mac speech process environment")]
public sealed class MacReadAloudLiteralTransportTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [MacSpeechTheory]
    [InlineData("Plain literal paragraph")]
    [InlineData("-v?")]
    [InlineData("--help")]
    [InlineData("Καλημέρα — café\nsecond \"quoted\" line \\ end.")]
    public Task ActualMacBackendPreservesLiteralInputUnderSayProtocol(string text) =>
        Session.Dispatch<bool>(async () =>
        {
            if (!OperatingSystem.IsMacOS())
                throw new PlatformNotSupportedException("Requires the macOS speech backend selection.");

            // This assembly references the normal shipping app. The nonparallel collection
            // isolates this process-global PATH replacement from every other test collection.
            using var temporary = new TestTemporaryDirectory("freew-mac-speech-literal-");
            var executable = Path.Combine(temporary.Path, "say");
            var argumentsFile = Path.Combine(temporary.Path, "arguments.bin");
            var argumentCountFile = Path.Combine(temporary.Path, "argument-count.txt");
            var inputFile = Path.Combine(temporary.Path, "input.bin");
            var spokenFile = Path.Combine(temporary.Path, "spoken-literal.bin");
            var operationFile = Path.Combine(temporary.Path, "operation.txt");
            var pidFile = Path.Combine(temporary.Path, "owned-pid.txt");
            File.WriteAllText(executable, string.Join('\n', new[]
            {
                "#!/bin/sh",
                "printf '%s\\n' \"$$\" > " + Quote(pidFile),
                "printf '%s\\n' \"$#\" > " + Quote(argumentCountFile),
                ": > " + Quote(argumentsFile),
                ": > " + Quote(inputFile),
                ": > " + Quote(spokenFile),
                "for argument do printf '%s\\000' \"$argument\" >> " + Quote(argumentsFile) + "; done",
                // Both forms are documented say stdin transports. The fake never synthesizes audio.
                "if [ \"$#\" -eq 0 ] || { [ \"$#\" -eq 2 ] && [ \"$1\" = '-f' ] && [ \"$2\" = '-' ]; }; then",
                "  /bin/cat > " + Quote(inputFile),
                "  /bin/cat " + Quote(inputFile) + " > " + Quote(spokenFile),
                "  printf '%s' 'stdin' > " + Quote(operationFile),
                "elif [ \"$#\" -eq 1 ]; then",
                // A plain positional message is also valid. A leading dash is interpreted as
                // a say option; '-v?' queries voices and '--help' is not a literal message.
                "  case \"$1\" in",
                "    -*) printf '%s' 'option' > " + Quote(operationFile) + " ;;",
                "    *) printf '%s' \"$1\" > " + Quote(spokenFile) + "; printf '%s' 'argument' > " + Quote(operationFile) + " ;;",
                "  esac",
                "else",
                "  printf '%s' 'unsupported' > " + Quote(operationFile),
                "fi",
                "exit 0",
                string.Empty,
            }), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var previousPath = Environment.GetEnvironmentVariable("PATH");
            using var engine = new AvaloniaSpeechEngine(); // Actual platform/backend factory and process runner.
            var completions = 0;
            var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var elapsed = Stopwatch.StartNew();
            try
            {
                Environment.SetEnvironmentVariable("PATH", temporary.Path);
                engine.IsBackendAvailable.Should().BeTrue();
                engine.SupportsPause.Should().BeTrue();
                engine.SpeakAsync(text, () => { completions++; completed.TrySetResult(); });
                try
                {
                    // Yield to the same UI loop that delivers the shipping engine's completion.
                    // RunJobs can drain unrelated render work for longer than a stopwatch loop's
                    // deadline, leaving a newly posted completion unpumped at its final assertion.
                    await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
                }
                catch (TimeoutException) { /* Keep the completion assertion and wire diagnostics below. */ }
                Dispatcher.UIThread.CheckAccess().Should().BeTrue();
                var observation = new
                {
                    ElapsedMilliseconds = elapsed.Elapsed.TotalMilliseconds,
                    Completions = completions,
                    Operation = ReadObservation(operationFile),
                    ArgumentsBytes = File.Exists(argumentsFile) ? new FileInfo(argumentsFile).Length : -1,
                    InputBytes = File.Exists(inputFile) ? new FileInfo(inputFile).Length : -1,
                    SpokenBytes = File.Exists(spokenFile) ? new FileInfo(spokenFile).Length : -1,
                    Child = ObserveChild(pidFile),
                };
                var diagnostic = JsonSerializer.Serialize(observation);
                if (Environment.GetEnvironmentVariable("FREEX_MAC_SPEECH_EVIDENCE_DIRECTORY") is { Length: > 0 } directory)
                {
                    Directory.CreateDirectory(directory);
                    var name = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));
                    File.WriteAllText(Path.Combine(directory, name + ".json"), diagnostic);
                }
                completions.Should().Be(1, "the actual owned capture process must exit and complete exactly once: {0}", diagnostic);
                File.Exists(pidFile).Should().BeTrue("the macOS backend must launch the PATH-selected say executable");
                int.Parse(File.ReadAllText(pidFile), CultureInfo.InvariantCulture).Should().BeGreaterThan(0);
                File.Exists(argumentsFile).Should().BeTrue();
                File.Exists(inputFile).Should().BeTrue();
                File.Exists(spokenFile).Should().BeTrue();
                File.Exists(operationFile).Should().BeTrue();
                engine.Stop();
                Dispatcher.UIThread.RunJobs();
                completions.Should().Be(1, "stopping a completed owned process cannot deliver another completion");

                // Independent wire observations, not the backend's own descriptor or a source guard.
                File.ReadAllBytes(spokenFile).Should().Equal(Encoding.UTF8.GetBytes(text),
                    "option-like text and Unicode are document content, not command options");
                var arguments = Encoding.UTF8.GetString(File.ReadAllBytes(argumentsFile))
                    .Split('\0', StringSplitOptions.RemoveEmptyEntries);
                var count = int.Parse(File.ReadAllText(argumentCountFile), CultureInfo.InvariantCulture);
                count.Should().Be(arguments.Length);
                var operation = File.ReadAllText(operationFile);
                operation.Should().BeOneOf("argument", "stdin");
                if (operation == "argument")
                {
                    arguments.Should().Equal(text);
                    File.ReadAllBytes(inputFile).Should().BeEmpty();
                }
                else
                {
                    File.ReadAllBytes(inputFile).Should().Equal(Encoding.UTF8.GetBytes(text));
                    count.Should().BeOneOf(0, 2);
                    if (count == 2) arguments.Should().Equal("-f", "-");
                }

                return true;
            }
            finally
            {
                engine.Stop();
                Environment.SetEnvironmentVariable("PATH", previousPath);
                Dispatcher.UIThread.RunJobs();
            }
        }, CancellationToken.None);

    private static string Quote(string value) => "'" + value.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";

    private static string ReadObservation(string path) => File.Exists(path) ? File.ReadAllText(path) : "missing";

    private static string ObserveChild(string pidFile)
    {
        if (!File.Exists(pidFile)) return "not recorded";
        var pid = int.Parse(File.ReadAllText(pidFile), CultureInfo.InvariantCulture);
        try
        {
            using var child = Process.GetProcessById(pid);
            return child.HasExited ? "exited" : "running";
        }
        catch (ArgumentException) { return "reaped"; }
    }
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class MacSpeechTheoryAttribute : TheoryAttribute
{
    public MacSpeechTheoryAttribute()
    {
        if (!OperatingSystem.IsMacOS())
            Skip = "Requires the macOS speech backend selection.";
    }
}

[CollectionDefinition("Mac speech process environment", DisableParallelization = true)]
public sealed class MacSpeechProcessEnvironmentCollection;
