using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Avalonia.Threading;
using FreeW.App.Presentation.Speech;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia;

public sealed record MacSpeechVoice(string Identifier, string Name, string Language, int Quality = 1);

/// <summary>Owns one native AVSpeechSynthesizer helper per segment. Native finish events, rather
/// than process exit or initial native idle, identify natural completion.</summary>
[SupportedOSPlatform("macos")]
public sealed class MacSpeechEngine : ISpeechProgressEngine, IDisposable
{
    private readonly object _gate = new();
    private readonly ReadAloudSettings _settings;
    private readonly string _helper;
    private readonly Action<int, JsonElement>? _observe;
    private readonly Action<Action> _postProgress;
    private Process? _process;
    private Action? _completion;
    private Action<SpeechProgressRange>? _progress;
    private SpeechProgressRange? _pendingProgress;
    private long _receivedProgressSequence;
    private bool _progressPosted, _terminalReceived;
    private long _generation;
    private bool _ready, _started, _nativePaused, _controlPending, _desiredPaused, _naturalCompleted, _disposed;

    public MacSpeechEngine(ReadAloudSettings settings)
        : this(settings, Path.Combine(AppContext.BaseDirectory, "FreeWMacSpeech")) { }

    internal MacSpeechEngine(ReadAloudSettings settings, string helper, Action<int, JsonElement>? observe = null,
        Action<Action>? postProgress = null)
    {
        _settings = ReadAloudSettingsNormalizer.Normalize(settings);
        _helper = helper;
        _observe = observe;
        _postProgress = postProgress ?? (action => Dispatcher.UIThread.Post(action));
    }

    public bool IsBackendAvailable => File.Exists(_helper);
    public bool SupportsPause => IsBackendAvailable;
    public event Action<string>? BackendFailed;

    public static Task<IReadOnlyList<MacSpeechVoice>> GetInstalledVoicesAsync(CancellationToken cancellationToken = default) =>
        DiscoverVoicesAsync(Path.Combine(AppContext.BaseDirectory, "FreeWMacSpeech"), cancellationToken);

    internal static async Task<IReadOnlyList<MacSpeechVoice>> DiscoverVoicesAsync(
        string helper, CancellationToken cancellationToken, Action<int>? started = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(helper)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        start.ArgumentList.Add("--list-voices");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Unable to load installed voices.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var cancellation = timeout.Token.Register(() => StopOwned(process));
        try
        {
            started?.Invoke(process.Id);
            timeout.Token.ThrowIfCancellationRequested();
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            timeout.Token.ThrowIfCancellationRequested();
            await errors.ConfigureAwait(false);
            if (process.ExitCode != 0) throw new InvalidOperationException("Unable to load installed voices.");
            using var document = JsonDocument.Parse(await output.ConfigureAwait(false));
            return document.RootElement.GetProperty("voices").EnumerateArray().Select(voice => new MacSpeechVoice(
                voice.GetProperty("identifier").GetString()!, voice.GetProperty("name").GetString()!,
                voice.GetProperty("language").GetString()!,
                voice.TryGetProperty("quality", out var quality) ? quality.GetInt32() : 1)).ToArray();
        }
        finally
        {
            StopOwned(process);
            try { await Task.WhenAll(output, errors).ConfigureAwait(false); } catch (Exception) { }
        }
    }

    public void SpeakAsync(string text, Action onCompleted) => SpeakCore(text, null, onCompleted);

    private void SpeakCore(string text, Action<SpeechProgressRange>? onProgress, Action onCompleted)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(onCompleted);
        Stop();
        long generation;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            generation = ++_generation;
            _completion = onCompleted;
            _progress = onProgress;
        }
        if (!IsBackendAvailable) { Fail(generation, "Read Aloud is unavailable."); return; }
        Process? process = null;
        try
        {
            var start = new ProcessStartInfo(_helper)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            };
            if (_settings.VoiceName is { } voice) { start.ArgumentList.Add("--voice"); start.ArgumentList.Add(voice); }
            start.ArgumentList.Add("--rate");
            start.ArgumentList.Add(((_settings.Rate + 10) / 20f).ToString("R", CultureInfo.InvariantCulture));
            start.ArgumentList.Add("--volume");
            start.ArgumentList.Add((_settings.Volume / 100f).ToString("R", CultureInfo.InvariantCulture));
            process = Process.Start(start) ?? throw new InvalidOperationException("Unable to start Read Aloud.");
            lock (_gate)
            {
                if (_disposed || generation != _generation) { StopOwned(process); process.Dispose(); return; }
                _process = process;
            }
            var owned = process;
            _ = Task.Run(() => RunAsync(owned, text, generation));
        }
        catch (Exception)
        {
            if (process is not null) { StopOwned(process); process.Dispose(); }
            Fail(generation, "Unable to start Read Aloud.");
        }
    }

    public void SpeakAsync(string text, Action<SpeechProgressRange> onProgress, Action onCompleted)
    {
        ArgumentNullException.ThrowIfNull(onProgress);
        SpeakCore(text, onProgress, onCompleted);
    }

    internal static bool TryParseProgressRange(JsonElement message, string text,
        out long sequence, out SpeechProgressRange range)
    {
        sequence = 0;
        range = default;
        if (message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("event", out var name) || name.ValueKind != JsonValueKind.String || name.GetString() != "range"
            || !message.TryGetProperty("sequence", out var order) || order.ValueKind != JsonValueKind.Number || !order.TryGetInt64(out var parsedSequence) || parsedSequence <= 0
            || !message.TryGetProperty("start", out var start) || start.ValueKind != JsonValueKind.Number || !start.TryGetInt32(out var parsedStart)
            || !message.TryGetProperty("length", out var length) || length.ValueKind != JsonValueKind.Number || !length.TryGetInt32(out var parsedLength)) return false;
        var parsedRange = new SpeechProgressRange(parsedStart, parsedLength);
        if (!parsedRange.IsValidFor(text)) return false;
        sequence = parsedSequence;
        range = parsedRange;
        return true;
    }

    private async Task RunAsync(Process process, string text, long generation)
    {
        try
        {
            // Drain both outputs while writing; neither diagnostics nor a long segment may fill a pipe.
            var errors = process.StandardError.ReadToEndAsync();
            var input = WriteInputAsync();
            var completed = 0;
            var cancelled = false;
            string? failure = null;
            while (await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                using var document = JsonDocument.Parse(line);
                var message = document.RootElement;
                var name = message.GetProperty("event").GetString();
                lock (_gate)
                {
                    if (generation == _generation && ReferenceEquals(_process, process))
                    {
                        if (name == "ready") _ready = true;
                        if (name == "started") _started = true;
                        if (name is "completed" or "cancelled" or "error")
                        {
                            _terminalReceived = true;
                            _pendingProgress = null;
                        }
                        if (name is "paused" or "resumed")
                        {
                            _nativePaused = message.GetProperty("nativePaused").GetBoolean();
                            _controlPending = false;
                        }
                        ReconcileControl();
                    }
                }
                if (name == "range" && TryParseProgressRange(message, text, out var sequence, out var range))
                    QueueProgress(process, generation, sequence, range);
                _observe?.Invoke(process.Id, message.Clone());
                if (name == "completed") completed++;
                else if (name == "cancelled") cancelled = true;
                else if (name == "error") failure = message.GetProperty("reason").GetString();
            }
            await input.ConfigureAwait(false);
            await process.WaitForExitAsync().ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            if (process.ExitCode == 0 && completed == 1 && !cancelled && failure is null)
            {
                lock (_gate)
                {
                    if (generation != _generation) return;
                    _process = null;
                    _naturalCompleted = true;
                }
                PostCompletion(generation);
            }
            else Fail(generation, failure ?? "Read Aloud stopped unexpectedly.");

            async Task WriteInputAsync()
            {
                await process.StandardInput.WriteAsync(text).ConfigureAwait(false);
                process.StandardInput.Close();
            }
        }
        catch (Exception) { Fail(generation, "Read Aloud stopped unexpectedly."); }
        finally
        {
            StopOwned(process);
            lock (_gate) { if (ReferenceEquals(_process, process)) _process = null; }
            process.Dispose();
        }
    }

    private void QueueProgress(Process process, long generation, long sequence, SpeechProgressRange range)
    {
        lock (_gate)
        {
            if (_disposed || generation != _generation || !ReferenceEquals(_process, process)
                || !_started || _terminalReceived || _completion is null || _progress is null
                || sequence <= _receivedProgressSequence) return;
            _receivedProgressSequence = sequence;
            if (_desiredPaused) return;
            _pendingProgress = range;
            if (_progressPosted) return;
            _progressPosted = true;
        }
        // Coalesce a delayed UI frame to its latest native unit instead of growing an unbounded queue.
        try { _postProgress(() => DeliverProgress(generation)); }
        catch (Exception)
        {
            // Optional visual progress must not turn a closed UI queue into false speech completion.
            lock (_gate)
            {
                if (generation == _generation) { _progressPosted = false; _pendingProgress = null; }
            }
        }
    }

    private void DeliverProgress(long generation)
    {
        Action<SpeechProgressRange>? progress;
        SpeechProgressRange? range;
        lock (_gate)
        {
            if (_disposed || generation != _generation) return;
            _progressPosted = false;
            range = _pendingProgress;
            _pendingProgress = null;
            if (_terminalReceived || _completion is null || _desiredPaused) return;
            progress = _progress;
        }
        if (range is { } current) progress?.Invoke(current);
    }

    public bool TryPause()
    {
        lock (_gate)
        {
            if (_disposed || _completion is null || _desiredPaused) return false;
            _desiredPaused = true;
            if (ReconcileControl()) return true;
            _desiredPaused = false; return false;
        }
    }

    public bool TryResume()
    {
        long generation;
        lock (_gate)
        {
            if (_disposed || _completion is null || !_desiredPaused) return false;
            _desiredPaused = false;
            if (!ReconcileControl()) { _desiredPaused = true; return false; }
            generation = _generation;
        }
        PostCompletion(generation); // A segment may have finished while its pause request was in flight.
        return true;
    }

    private bool ReconcileControl()
    {
        if (!_ready || !_started || _controlPending || _naturalCompleted || _nativePaused == _desiredPaused) return true;
        if (_process is null || _process.HasExited || SendSignal(_process.Id, _desiredPaused ? 30 : 31) != 0) return false;
        // macOS SIGUSR1/SIGUSR2. Serialize requests against actual native delegate acknowledgements:
        // a rapid Resume/Pause must not leave both signals pending in the child at once.
        _controlPending = true;
        return true;
    }

    public void Pause() => _ = TryPause();
    public void Resume() => _ = TryResume();
    public void Stop()
    {
        Process? process;
        lock (_gate)
        {
            ++_generation; process = _process; _process = null; _completion = null;
            _progress = null; _pendingProgress = null; _receivedProgressSequence = 0;
            _progressPosted = _terminalReceived = false;
            _ready = _started = _nativePaused = _controlPending = _desiredPaused = _naturalCompleted = false;
        }
        if (process is not null) StopOwned(process);
    }

    private void PostCompletion(long generation) => Dispatcher.UIThread.Post(() =>
    {
        Action? completion;
        lock (_gate)
        {
            if (_disposed || generation != _generation || !_naturalCompleted || _desiredPaused) return;
            completion = _completion; _completion = null; _naturalCompleted = false;
            _progress = null; _pendingProgress = null;
        }
        completion?.Invoke();
    });

    private void Fail(long generation, string reason) => Dispatcher.UIThread.Post(() =>
    {
        lock (_gate)
        {
            if (_disposed || generation != _generation || _completion is null) return;
            _completion = null;
            _progress = null; _pendingProgress = null;
        }
        BackendFailed?.Invoke(reason);
    });

    private static void StopOwned(Process process)
    {
        lock (process)
        {
            try
            {
                if (process.HasExited) return;
                SendSignal(process.Id, 15); // Graceful native cancellation; never kill a system voice service.
                try { process.StandardInput.Close(); } catch (Exception) { }
                if (!process.WaitForExit(2000)) { process.Kill(entireProcessTree: false); process.WaitForExit(2000); }
            }
            catch (InvalidOperationException) { } // Another owner operation already reaped/disposed this child.
            catch (System.ComponentModel.Win32Exception) when (Exited(process)) { }
        }
    }

    private static bool Exited(Process process)
    {
        try { return process.HasExited; } catch (InvalidOperationException) { return true; }
    }

    public void Dispose()
    {
        lock (_gate) { if (_disposed) return; _disposed = true; }
        Stop();
    }

    [DllImport("libSystem.B.dylib", EntryPoint = "kill", SetLastError = true)]
    private static extern int SendSignal(int pid, int signal);
}
