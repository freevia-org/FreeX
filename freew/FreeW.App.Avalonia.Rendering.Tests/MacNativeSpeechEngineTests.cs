using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Headless;
using FreeW.App.Presentation.Speech;

namespace FreeW.App.Avalonia.Rendering.Tests;

[Collection("Mac speech process environment")]
public sealed class MacNativeSpeechEngineTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [MacSpeechTheory]
    [InlineData("Plain literal paragraph")]
    [InlineData("-v?")]
    [InlineData("--help")]
    [InlineData("Καλημέρα — café\nsecond \"quoted\" line \\ end.")]
    public Task ActualNativeUtterancePreservesTextVoiceRateAndSilentVolume(string text) => Session.Dispatch<bool>(async () =>
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        var voices = await MacSpeechEngine.GetInstalledVoicesAsync();
        voices.Should().NotBeEmpty();
        var voice = voices.FirstOrDefault(item => item.Identifier == "com.apple.voice.compact.en-US.Samantha")
            ?? voices.FirstOrDefault(item => item.Language == "en-US") ?? voices[0];
        var events = new ConcurrentQueue<(int Pid, JsonElement Message)>();
        using var engine = new MacSpeechEngine(new ReadAloudSettings(voice.Identifier, Rate: 6, Volume: 0), Helper,
            (pid, message) => events.Enqueue((pid, message)));
        engine.IsBackendAvailable.Should().BeTrue();
        engine.SupportsPause.Should().BeTrue();
        var done = Completion(); var failed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var completions = 0;
        engine.BackendFailed += reason => failed.TrySetResult(reason);
        engine.SpeakAsync(text, () => { completions++; done.TrySetResult(); });
        await Task.WhenAny(done.Task, failed.Task).WaitAsync(TimeSpan.FromSeconds(15));
        failed.Task.IsCompleted.Should().BeFalse(failed.Task.IsCompleted ? failed.Task.Result : "native helper must succeed");
        completions.Should().Be(1);
        var started = events.Single(item => Event(item.Message) == "started");
        started.Message.GetProperty("voice").GetString().Should().Be(voice.Identifier);
        started.Message.GetProperty("rate").GetDouble().Should().BeApproximately(.8, .001);
        started.Message.GetProperty("volume").GetDouble().Should().Be(0);
        started.Message.GetProperty("utf16Length").GetInt32().Should().Be(text.Length);
        started.Message.GetProperty("textSHA256").GetString().Should().Be(
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
        events.Count(item => Event(item.Message) == "completed").Should().Be(1);
        engine.Stop();
        await Task.Delay(50);
        completions.Should().Be(1);
        AssertReaped(started.Pid);
        return true;
    }, CancellationToken.None);

    [MacSpeechTheory]
    [InlineData(true)]
    public Task ActualNativePauseResumeRapidPauseAndStopDoNotComplete(bool _) => Session.Dispatch<bool>(async () =>
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        var started = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var paused = Completion(); var resumed = Completion(); var pausedAgain = Completion(); var cancelled = Completion();
        var pauses = 0; var resumes = 0; var completions = 0;
        using var engine = new MacSpeechEngine(new ReadAloudSettings(Volume: 0), Helper, (pid, message) =>
        {
            switch (Event(message))
            {
                case "started": started.TrySetResult(pid); break;
                case "paused":
                    message.GetProperty("nativePaused").GetBoolean().Should().BeTrue();
                    if (Interlocked.Increment(ref pauses) == 1) paused.TrySetResult();
                    else pausedAgain.TrySetResult();
                    break;
                case "resumed":
                    message.GetProperty("nativePaused").GetBoolean().Should().BeFalse();
                    Interlocked.Increment(ref resumes); resumed.TrySetResult(); break;
                case "cancelled": cancelled.TrySetResult(); break;
            }
        });
        var failure = string.Empty;
        engine.BackendFailed += reason => failure = reason;
        engine.SpeakAsync(string.Concat(Enumerable.Repeat("A long paragraph checks native pause and resume. ", 20)), () => completions++);
        var pid = await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        engine.TryPause().Should().BeTrue();
        await paused.Task.WaitAsync(TimeSpan.FromSeconds(5));
        engine.TryResume().Should().BeTrue();
        engine.TryPause().Should().BeTrue("the last requested state must win while resume is still in flight");
        await resumed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await pausedAgain.Task.WaitAsync(TimeSpan.FromSeconds(5));
        pauses.Should().Be(2); resumes.Should().Be(1);
        completions.Should().Be(0);
        engine.Stop();
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(50);
        completions.Should().Be(0); failure.Should().BeEmpty();
        AssertReaped(pid);
        return true;
    }, CancellationToken.None);

    [MacSpeechTheory]
    [InlineData(true)]
    public Task NativeFailureIsReportedWithoutNaturalCompletion(bool _) => Session.Dispatch<bool>(async () =>
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        var ready = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var engine = new MacSpeechEngine(new ReadAloudSettings("not-an-installed-voice", Volume: 0), Helper,
            (pid, message) => { if (Event(message) == "ready") ready.TrySetResult(pid); });
        var failed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var completions = 0;
        engine.BackendFailed += reason => failed.TrySetResult(reason);
        engine.SpeakAsync("The invalid voice must not masquerade as natural completion.", () => completions++);
        (await failed.Task.WaitAsync(TimeSpan.FromSeconds(10))).Should().Be("Selected voice is unavailable");
        completions.Should().Be(0);
        engine.Stop();
        AssertReaped(await ready.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        return true;
    }, CancellationToken.None);

    [MacSpeechTheory]
    [InlineData(true)]
    public Task CancellingVoiceDiscoveryReapsItsActualOwnedChild(bool _) => Session.Dispatch<bool>(async () =>
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        using var cancellation = new CancellationTokenSource();
        var pid = 0;
        var cancelled = false;
        try
        {
            await MacSpeechEngine.DiscoverVoicesAsync(Helper, cancellation.Token,
                ownedPid => { pid = ownedPid; cancellation.Cancel(); });
        }
        catch (OperationCanceledException) { cancelled = true; }
        cancelled.Should().BeTrue();
        pid.Should().BeGreaterThan(0);
        AssertReaped(pid);
        return true;
    }, CancellationToken.None);

    [MacSpeechTheory]
    [InlineData(true)]
    public Task AlreadyCancelledDiscoveryDoesNotSpawnAChild(bool _) => Session.Dispatch<bool>(async () =>
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        var pid = 0;
        var cancelled = false;
        try { await MacSpeechEngine.DiscoverVoicesAsync(Helper, cancellation.Token, ownedPid => pid = ownedPid); }
        catch (OperationCanceledException) { cancelled = true; }
        cancelled.Should().BeTrue();
        pid.Should().Be(0);
        return true;
    }, CancellationToken.None);

    private static string Helper => Path.Combine(AppContext.BaseDirectory, "FreeWMacSpeech");
    private static string? Event(JsonElement message) => message.GetProperty("event").GetString();
    private static TaskCompletionSource Completion() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static void AssertReaped(int pid)
    {
        try { using var process = Process.GetProcessById(pid); process.HasExited.Should().BeTrue(); }
        catch (ArgumentException) { }
    }
}
