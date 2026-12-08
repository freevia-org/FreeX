using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia.Headless;
using Avalonia.Threading;
using FreeW.App.Presentation.Speech;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Synthetic owned protocol helpers only: no installed voice, synthesizer, sound or user document.
[Collection("Mac speech process environment")]
public sealed class MacSpeechTaskLifetimeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [MacSpeechTheory]
    [InlineData("malformed-json")]
    [InlineData("observer-fault")]
    [InlineData("closed-input")]
    [InlineData("duplicate-completion")]
    [InlineData("exit-without-completion")]
    public Task FaultIsReportedOnlyAfterOwnedCleanupAndNeverAsCompletion(string scenario) => Session.Dispatch<bool>(async () =>
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        using var fixture = new HelperFixture(scenario);
        var failed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var failures = 0; var completions = 0; var reapedWhenReported = false;
        var protocol = new ConcurrentQueue<string?>();
        var unexpectedObserverFailures = new ConcurrentQueue<string>();
        var intentionalObserverFaultReached = false;
        using var engine = new MacSpeechEngine(new ReadAloudSettings(Volume: 0), fixture.Executable,
            (pid, message) =>
            {
                var name = message.GetProperty("event").GetString(); protocol.Enqueue(name);
                try { fixture.Observe(pid); }
                catch (Exception error) { unexpectedObserverFailures.Enqueue(error.GetType().FullName!); throw; }
                if (scenario == "observer-fault" && name == "started")
                {
                    intentionalObserverFaultReached = true;
                    throw new InvalidOperationException("Synthetic observer fault");
                }
            });
        engine.BackendFailed += reason =>
        {
            failures++; reapedWhenReported = fixture.IsReaped;
            failed.TrySetResult(reason);
        };
        try
        {
            // Larger than a pipe buffer: early output/observer failures must also settle a pending write.
            engine.SpeakAsync(new string('x', 2 * 1024 * 1024), () => completions++);
            var actualPump = engine.CurrentPump;
            (await failed.Task.WaitAsync(TimeSpan.FromSeconds(12))).Should().NotBeNullOrEmpty();
            await actualPump.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.UIThread.InvokeAsync(() => { });
            fixture.Pid.Should().BeGreaterThan(0, "the real owned helper must have executed");
            reapedWhenReported.Should().BeTrue("failure notification cannot precede process/pipe cleanup");
            actualPump.IsCompletedSuccessfully.Should().BeTrue("the background operation fault was observed");
            failures.Should().Be(1); completions.Should().Be(0); fixture.IsReaped.Should().BeTrue();
            unexpectedObserverFailures.Should().BeEmpty("an unrelated fixture observer fault cannot satisfy a protocol failure case");
            protocol.Count(name => name == "ready").Should().Be(1);
            if (scenario == "observer-fault")
            {
                intentionalObserverFaultReached.Should().BeTrue();
                protocol.Should().Equal("ready", "started");
            }
            else intentionalObserverFaultReached.Should().BeFalse();
            if (scenario == "duplicate-completion") protocol.Should().Equal("ready", "completed", "completed");
            if (scenario == "closed-input") protocol.Should().Equal("ready", "completed");
            if (scenario is "malformed-json" or "exit-without-completion") protocol.Should().Equal("ready");
            return true;
        }
        finally
        {
            engine.Stop();
            await engine.CurrentPump.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }, CancellationToken.None);

    [MacSpeechTheory]
    [InlineData(true)]
    public Task StopDuringBlockedInputSettlesTheActualPumpWithoutFailureOrCompletion(bool _) => Session.Dispatch<bool>(async () =>
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        using var fixture = new HelperFixture("blocked-input");
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failures = new ConcurrentQueue<string>(); var completions = 0;
        using var engine = new MacSpeechEngine(new ReadAloudSettings(Volume: 0), fixture.Executable,
            (pid, message) =>
            {
                fixture.Observe(pid);
                if (message.GetProperty("event").GetString() == "ready") ready.TrySetResult();
            });
        engine.BackendFailed += failures.Enqueue;
        try
        {
            engine.SpeakAsync(new string('x', 2 * 1024 * 1024), () => completions++);
            var actualPump = engine.CurrentPump;
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            actualPump.IsCompleted.Should().BeFalse("the helper deliberately neither reads nor closes stdin");
            engine.Stop();
            await actualPump.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.UIThread.InvokeAsync(() => { });
            fixture.IsReaped.Should().BeTrue(); actualPump.IsCompletedSuccessfully.Should().BeTrue();
            failures.Should().BeEmpty("an explicitly retired generation is not a backend failure");
            completions.Should().Be(0);
            return true;
        }
        finally
        {
            engine.Stop();
            await engine.CurrentPump.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }, CancellationToken.None);

    [MacSpeechTheory]
    [InlineData(true)]
    public Task NativeCompletionIsDeliveredOnceAfterCleanupAndTheEngineCanRecoverAfterFault(bool _) => Session.Dispatch<bool>(async () =>
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        using var fixture = new HelperFixture("malformed-json");
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failures = 0; var completions = 0; var reapedWhenCompleted = false;
        var secondFailure = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callbacks = new ConcurrentQueue<(int Pid, string? Event)>();
        var observerFailures = new ConcurrentQueue<string>();
        using var engine = new MacSpeechEngine(new ReadAloudSettings(Volume: 0), fixture.Executable,
            (pid, message) =>
            {
                callbacks.Enqueue((pid, message.GetProperty("event").GetString()));
                try { fixture.Observe(pid); }
                catch (Exception error)
                {
                    var nativeCode = error is System.ComponentModel.Win32Exception native ? native.NativeErrorCode.ToString(CultureInfo.InvariantCulture) : "none";
                    observerFailures.Enqueue($"pid={pid}; type={error.GetType().FullName}; nativeCode={nativeCode}; message={error.Message}");
                    throw; // Diagnostic only: the original observer failure remains an operation failure.
                }
            });
        engine.BackendFailed += reason =>
        {
            if (++failures == 1) failed.TrySetResult();
            else secondFailure.TrySetResult(reason);
        };
        try
        {
            engine.SpeakAsync("First synthetic operation", () => completions++);
            var firstPump = engine.CurrentPump;
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(12));
            await firstPump.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.IsReaped.Should().BeTrue();
            fixture.Write("success"); // Previous process and I/O must already be fully retired.
            engine.SpeakAsync("A separate successful operation", () =>
            {
                completions++; reapedWhenCompleted = fixture.IsReaped; completed.TrySetResult();
            });
            var nextPump = engine.CurrentPump;
            string RecoveryDiagnostic() => $"pump={nextPump.Status}; secondFailure="
                + (secondFailure.Task.IsCompletedSuccessfully ? secondFailure.Task.Result : "not received")
                + $"; callbacks={string.Join(",", callbacks.Select(item => $"{item.Pid}:{item.Event}"))}"
                + $"; observerFailures={string.Join(" | ", observerFailures)}";
            try
            {
                await Task.WhenAny(completed.Task, secondFailure.Task).WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (TimeoutException error)
            {
                throw new TimeoutException("The second owned helper produced no terminal UI outcome: " + RecoveryDiagnostic(), error);
            }
            secondFailure.Task.IsCompleted.Should().BeFalse("the second helper must complete naturally: {0}", RecoveryDiagnostic());
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await nextPump.WaitAsync(TimeSpan.FromSeconds(5));
            await Dispatcher.UIThread.InvokeAsync(() => { });
            nextPump.Should().NotBeSameAs(firstPump);
            reapedWhenCompleted.Should().BeTrue(); nextPump.IsCompletedSuccessfully.Should().BeTrue();
            failures.Should().Be(1); completions.Should().Be(1); fixture.IsReaped.Should().BeTrue();
            engine.Stop();
            await Dispatcher.UIThread.InvokeAsync(() => { });
            completions.Should().Be(1);
            return true;
        }
        finally
        {
            engine.Stop();
            await engine.CurrentPump.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }, CancellationToken.None);

    [MacSpeechTheory]
    [InlineData(true)]
    public Task TerminalProtocolWaitsForExitAndPendingPauseDoesNotSignalAFinishedUtterance(bool _) => Session.Dispatch<bool>(async () =>
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        using var fixture = new HelperFixture("deferred-exit");
        var terminal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failures = new ConcurrentQueue<string>(); var completions = 0;
        using var engine = new MacSpeechEngine(new ReadAloudSettings(Volume: 0), fixture.Executable,
            (pid, message) =>
            {
                fixture.Observe(pid);
                if (message.GetProperty("event").GetString() == "completed") terminal.TrySetResult();
            });
        engine.BackendFailed += failures.Enqueue;
        try
        {
            engine.SpeakAsync("Synthetic terminal receipt", () => { completions++; done.TrySetResult(); });
            var actualPump = engine.CurrentPump;
            await terminal.Task.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.IsReaped.Should().BeFalse("the helper deliberately holds its exit after reporting completion");
            actualPump.IsCompleted.Should().BeFalse();
            engine.TryPause().Should().BeTrue(); engine.TryResume().Should().BeTrue();
            await Dispatcher.UIThread.InvokeAsync(() => { });
            completions.Should().Be(0, "terminal protocol alone is not settled process/I/O completion");
            fixture.ReleaseExit();
            await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await actualPump.WaitAsync(TimeSpan.FromSeconds(5));
            fixture.IsReaped.Should().BeTrue(); failures.Should().BeEmpty(); completions.Should().Be(1);
            return true;
        }
        finally
        {
            fixture.ReleaseExit(); engine.Stop();
            await engine.CurrentPump.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }, CancellationToken.None);

    private sealed class HelperFixture : IDisposable
    {
        private readonly TestTemporaryDirectory _directory = new("freew-mac-speech-lifetime-");
        private readonly ConcurrentDictionary<int, (Process Process, DateTime Started)> _owned = new();
        internal void Observe(int pid)
        {
            if (_owned.ContainsKey(pid)) return;
            Process? process = null;
            try
            {
                process = Process.GetProcessById(pid);
                var started = process.StartTime;
                if (_owned.TryAdd(pid, (process, started))) process = null;
            }
            catch (ArgumentException) { } // Fast synthetic exit already reaped.
            catch (InvalidOperationException) when (process?.HasExited == true) { }
            catch (System.ComponentModel.Win32Exception error) when (OperatingSystem.IsMacOS() && error.NativeErrorCode == 3)
            { } // ESRCH: already gone. Leave it unregistered; this never authorizes PID cleanup.
            catch (System.ComponentModel.Win32Exception) when (process?.HasExited == true) { }
            finally { process?.Dispose(); }
        }
        private string PidFile => Path.Combine(_directory.Path, "owned-pid.txt");
        private string ExitFile => Path.Combine(_directory.Path, "release-exit");
        internal void ReleaseExit() => File.WriteAllText(ExitFile, "release");
        internal string Executable => Path.Combine(_directory.Path, "protocol-helper");
        internal int Pid => File.Exists(PidFile) ? int.Parse(File.ReadAllText(PidFile), CultureInfo.InvariantCulture) : 0;
        internal bool IsReaped
        {
            get
            {
                if (Pid <= 0) return false;
                try { using var child = Process.GetProcessById(Pid); return child.HasExited; }
                catch (ArgumentException) { return true; }
            }
        }
        [System.Runtime.Versioning.SupportedOSPlatform("macos")]
        internal HelperFixture(string scenario) => Write(scenario);
        [System.Runtime.Versioning.SupportedOSPlatform("macos")]
        internal void Write(string scenario)
        {
            var script = new StringBuilder("#!/bin/sh\n");
            script.Append("printf '%s\\n' \"$$\" > ").Append(Quote(PidFile)).Append('\n');
            if (scenario is "malformed-json" or "observer-fault" or "blocked-input")
                script.Append("trap '' TERM\n");
            if (scenario == "closed-input") script.Append("exec 0<&-\n");
            script.Append("printf '%s\\n' '{\"event\":\"ready\"}'\n");
            if (scenario == "malformed-json")
            {
                // Force real stderr drainage before a malformed stdout record. Shell builtins only.
                script.Append("printf '%s' '").Append(new string('d', 128 * 1024)).Append("' >&2\n");
                script.Append("printf '%s\\n' 'not-json'\n");
            }
            else if (scenario == "observer-fault") script.Append("printf '%s\\n' '{\"event\":\"started\"}'\n");
            if (scenario is "malformed-json" or "observer-fault" or "blocked-input")
                script.Append("while :; do :; done\n"); // One owned child; ignore TERM to exercise bounded escalation/reaping.
            else
            {
                if (scenario != "closed-input") script.Append("while IFS= read -r line; do :; done\n");
                if (scenario == "deferred-exit") script.Append("printf '%s\\n' '{\"event\":\"started\"}'\n");
                if (scenario != "exit-without-completion") script.Append("printf '%s\\n' '{\"event\":\"completed\"}'\n");
                if (scenario == "duplicate-completion") script.Append("printf '%s\\n' '{\"event\":\"completed\"}'\n");
                if (scenario == "deferred-exit") script.Append("while [ ! -f ").Append(Quote(ExitFile)).Append(" ]; do :; done\n");
                script.Append("exit 0\n");
            }
            File.WriteAllText(Executable, script.ToString(), new UTF8Encoding(false));
            File.SetUnixFileMode(Executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        private static string Quote(string value) => "'" + value.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";
        public void Dispose()
        {
            try
            {
                // Failure cleanup is limited to children actually observed from this engine's callback.
                foreach (var (pid, owned) in _owned)
                {
                    try
                    {
                        if (owned.Process.HasExited) continue;
                        using var current = Process.GetProcessById(pid);
                        if (current.StartTime != owned.Started)
                            throw new InvalidOperationException("Owned helper PID was replaced; refusing cleanup.");
                        current.Kill(entireProcessTree: false);
                        if (!current.WaitForExit(5000)) throw new TimeoutException("Owned synthetic helper did not exit.");
                    }
                    catch (ArgumentException) { }
                    finally { owned.Process.Dispose(); }
                }
            }
            finally { _directory.Dispose(); }
        }
    }
}
