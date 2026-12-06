using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Avalonia.Headless;
using Avalonia.Threading;
using FreeW.App.Presentation.Speech;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class MacSpeechProgressProtocolTests
{
    [MacSpeechTheory]
    [InlineData("{\"event\":\"range\",\"sequence\":1,\"start\":1,\"length\":2}", 1, 1, 2)]
    [InlineData("{\"event\":\"range\",\"sequence\":7,\"start\":3,\"length\":1}", 7, 3, 1)]
    public void ValidProtocolRangesPreserveUtf16Offsets(string json, long expectedSequence, int start, int length)
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        using var document = JsonDocument.Parse(json);
        MacSpeechEngine.TryParseProgressRange(document.RootElement, "a🙂b", out var sequence, out var range).Should().BeTrue();
        sequence.Should().Be(expectedSequence); range.Should().Be(new SpeechProgressRange(start, length));
    }

    [MacSpeechTheory]
    [InlineData("[]")]
    [InlineData("{\"event\":\"completed\",\"sequence\":1,\"start\":0,\"length\":1}")]
    [InlineData("{\"event\":\"range\",\"start\":0,\"length\":1}")]
    [InlineData("{\"event\":\"range\",\"sequence\":0,\"start\":0,\"length\":1}")]
    [InlineData("{\"event\":\"range\",\"sequence\":-1,\"start\":0,\"length\":1}")]
    [InlineData("{\"event\":\"range\",\"sequence\":18446744073709551615,\"start\":0,\"length\":1}")]
    [InlineData("{\"event\":\"range\",\"sequence\":1,\"start\":-1,\"length\":1}")]
    [InlineData("{\"event\":\"range\",\"sequence\":1,\"start\":0,\"length\":0}")]
    [InlineData("{\"event\":\"range\",\"sequence\":1,\"start\":0,\"length\":2147483647}")]
    [InlineData("{\"event\":\"range\",\"sequence\":1,\"start\":2147483647,\"length\":1}")]
    [InlineData("{\"event\":\"range\",\"sequence\":1,\"start\":2,\"length\":1}")]
    [InlineData("{\"event\":\"range\",\"sequence\":1,\"start\":1,\"length\":1}")]
    [InlineData("{\"event\":\"range\",\"sequence\":1,\"start\":\"0\",\"length\":1}")]
    [InlineData("{\"event\":\"range\",\"sequence\":true,\"start\":0,\"length\":1}")]
    public void MalformedUnboundedOrSplitSurrogateProgressIsNotAdmitted(string json)
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        using var document = JsonDocument.Parse(json);
        MacSpeechEngine.TryParseProgressRange(document.RootElement, "a🙂b", out _, out _).Should().BeFalse();
    }
}

[Collection("Mac speech process environment")]
public sealed class MacNativeSpeechProgressTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [MacSpeechTheory]
    [InlineData("First 🙂 café e\u0301 — τέλος. Second quoted \"word\".")]
    public Task ActualNativeProgressIsLiteralFreeAndDispatchedOnUiWithoutChangingCompletion(string text) => Session.Dispatch<bool>(async () =>
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        var observed = new ConcurrentQueue<(int Pid, JsonElement Message)>();
        using var engine = new MacSpeechEngine(new ReadAloudSettings(Rate: 7, Volume: 0), Helper,
            (pid, message) => observed.Enqueue((pid, message)));
        var ranges = new List<SpeechProgressRange>(); var completed = Completion(); var completions = 0;
        var failure = string.Empty; engine.BackendFailed += reason => failure = reason;
        try
        {
            engine.SpeakAsync(text, range =>
            {
                Dispatcher.UIThread.CheckAccess().Should().BeTrue(); range.IsValidFor(text).Should().BeTrue(); ranges.Add(range);
            }, () => { completions++; completed.TrySetResult(); });
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(15));
            ranges.Should().NotBeEmpty("the actual native delegate must report speech units, not only start/finish");
            var rawRanges = observed.Where(item => Event(item.Message) == "range").ToArray();
            rawRanges.Should().NotBeEmpty();
            foreach (var item in rawRanges)
            {
                item.Message.EnumerateObject().Select(property => property.Name)
                    .Should().BeEquivalentTo("event", "sequence", "start", "length");
                item.Message.GetProperty("sequence").GetInt64().Should().BeGreaterThan(0);
                item.Message.GetProperty("start").ValueKind.Should().Be(JsonValueKind.Number);
                item.Message.GetProperty("length").ValueKind.Should().Be(JsonValueKind.Number);
            }
            failure.Should().BeEmpty(); completions.Should().Be(1);
            observed.Count(item => Event(item.Message) == "completed").Should().Be(1);
            return true;
        }
        finally
        {
            engine.Stop();
            foreach (var pid in observed.Select(item => item.Pid).Distinct()) AssertReaped(pid);
        }
    }, CancellationToken.None);

    [MacSpeechTheory]
    [InlineData(false)]
    [InlineData(true)]
    public Task QueuedNativeProgressCannotEscapeAfterNaturalCompletionOrCancellation(bool cancel) => Session.Dispatch<bool>(async () =>
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        var observed = new ConcurrentQueue<(int Pid, JsonElement Message)>(); var posted = new ConcurrentQueue<Action>();
        var queued = Completion(); var done = Completion(); var completions = 0; var progress = 0;
        using var engine = new MacSpeechEngine(new ReadAloudSettings(Rate: 7, Volume: 0), Helper,
            (pid, message) => observed.Enqueue((pid, message)), postProgress: action => { posted.Enqueue(action); queued.TrySetResult(); });
        try
        {
            var text = cancel ? string.Concat(Enumerable.Repeat("A pending range must stay owned by its cancelled utterance. ", 12)) : "A short range finishes naturally.";
            engine.SpeakAsync(text, _ => progress++, () => { completions++; done.TrySetResult(); });
            if (cancel)
            {
                await queued.Task.WaitAsync(TimeSpan.FromSeconds(10)); engine.Stop();
                await Task.Delay(50); completions.Should().Be(0);
            }
            else await done.Task.WaitAsync(TimeSpan.FromSeconds(15));
            posted.Should().NotBeEmpty("this control must actually defer a native progress callback");
            while (posted.TryDequeue(out var callback)) callback();
            progress.Should().Be(0); completions.Should().Be(cancel ? 0 : 1);
            return true;
        }
        finally
        {
            engine.Stop();
            foreach (var pid in observed.Select(item => item.Pid).Distinct()) AssertReaped(pid);
        }
    }, CancellationToken.None);

    [MacSpeechTheory]
    [InlineData(true)]
    public Task PausedAndOldGenerationProgressCannotOverwriteTheReplacementUtterance(bool _) => Session.Dispatch<bool>(async () =>
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        var observed = new ConcurrentQueue<(int Pid, JsonElement Message)>(); var posted = new ConcurrentQueue<Action>();
        using var engine = new MacSpeechEngine(new ReadAloudSettings(Rate: 7, Volume: 0), Helper,
            (pid, message) => observed.Enqueue((pid, message)), postProgress: posted.Enqueue);
        var oldProgress = 0; var newProgress = 0; var completions = 0;
        var text = string.Concat(Enumerable.Repeat("A synthetic long sentence keeps queued progress within its own source. ", 12));
        try
        {
            engine.SpeakAsync(text, _ => oldProgress++, () => completions++);
            await WaitFor(() => !posted.IsEmpty, TimeSpan.FromSeconds(10));
            posted.TryDequeue(out var oldCallback).Should().BeTrue();
            engine.TryPause().Should().BeTrue();
            await WaitFor(() => observed.Any(item => Event(item.Message) == "paused"), TimeSpan.FromSeconds(5));
            oldCallback!(); oldProgress.Should().Be(0);
            engine.Stop();
            engine.SpeakAsync(text, _ => newProgress++, () => completions++);
            await WaitFor(() => !posted.IsEmpty, TimeSpan.FromSeconds(10));
            oldCallback(); // Must not clear the new generation's pending range or posted flag.
            while (posted.TryDequeue(out var callback)) callback();
            oldProgress.Should().Be(0); newProgress.Should().BeGreaterThan(0); completions.Should().Be(0);
            return true;
        }
        finally
        {
            engine.Stop();
            foreach (var pid in observed.Select(item => item.Pid).Distinct()) AssertReaped(pid);
        }
    }, CancellationToken.None);

    private static string Helper => Path.Combine(AppContext.BaseDirectory, "FreeWMacSpeech");
    private static string? Event(JsonElement message) => message.GetProperty("event").GetString();
    private static TaskCompletionSource Completion() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static async Task WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow >= end) throw new TimeoutException("The bounded native progress condition was not observed.");
            await Task.Delay(10);
        }
    }
    private static void AssertReaped(int pid)
    {
        try { using var process = Process.GetProcessById(pid); process.HasExited.Should().BeTrue("the exact speech helper must be reaped"); }
        catch (ArgumentException) { }
    }
}
