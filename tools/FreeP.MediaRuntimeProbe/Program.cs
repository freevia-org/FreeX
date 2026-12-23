using System.Runtime.InteropServices;
using System.Collections.Concurrent;
using System.Text.Json;
using FreeP.App.Media;
using LibVLCSharp.Shared;

if (args is ["--direct-play-order", var directNativeDirectory])
{
    Core.Initialize(directNativeDirectory);
    var directFactory = new LibVlcMediaPlaybackBackendFactory();
    if (!directFactory.TryCreate(out var directBackend, out var directFailure) || directBackend is null)
        throw new InvalidOperationException(directFailure?.Message);
    using (directBackend)
    {
        var previous = SynchronizationContext.Current;
        var context = new QueuedPlaybackContext();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            using var session = (LibVlcMediaPlaybackSession)directBackend.CreateSession();
            using var nativeEnded = new ManualResetEventSlim();
            var completions = 0;
            session.Ended += (_, _) => completions++;
            session.Open(MediaPlaybackSource.FromBytes(CreateWav(32000), "audio/wav", isVideo: false));
            var original = session.NativePlayer;
            original.EndReached += (_, _) => nativeEnded.Set();
            session.Play();
            if (!context.PumpUntil(() => session.State == MediaPlaybackState.Playing, TimeSpan.FromSeconds(5)))
                throw new TimeoutException("Initial playback did not start.");
            if (!context.PumpUntil(() => session.Position >= TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(5)))
                throw new TimeoutException("Initial playback did not advance.");
            var positionBeforePlay = session.Position;
            session.Play();
            var redundantPlayPreservedPlayer = ReferenceEquals(original, session.NativePlayer);
            var redundantPlayPreservedPosition = session.Position >= positionBeforePlay;
            // Hold the managed queue while the native player ends.
            if (!nativeEnded.Wait(TimeSpan.FromSeconds(8)))
                throw new TimeoutException("Native completion did not arrive.");
            var stateBeforeRestart = session.State;
            var nativeStateBeforeRestart = original.State;
            session.Play();
            var replaced = !ReferenceEquals(original, session.NativePlayer);
            context.Drain();
            var staleRejected = completions == 0 && session.State != MediaPlaybackState.Ended;
            var newCompleted = context.PumpUntil(() => completions > 0, TimeSpan.FromSeconds(8));
            Console.WriteLine(JsonSerializer.Serialize(new { redundantPlayPreservedPlayer, redundantPlayPreservedPosition, stateBeforeRestart = stateBeforeRestart.ToString(), nativeStateBeforeRestart = nativeStateBeforeRestart.ToString(), replaced, staleRejected, newCompleted, completions }));
            return redundantPlayPreservedPlayer && redundantPlayPreservedPosition && stateBeforeRestart == MediaPlaybackState.Playing && nativeStateBeforeRestart == VLCState.Ended && replaced && staleRejected && newCompleted && completions == 1 ? 0 : 2;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
}

if (args is ["--completion-position", var nativeDirectory])
{
    Core.Initialize(nativeDirectory);
    var probeFactory = new LibVlcMediaPlaybackBackendFactory();
    if (!probeFactory.TryCreate(out var probeBackend, out var probeFailure) || probeBackend is null)
        throw new InvalidOperationException(probeFailure?.Message);
    using (probeBackend)
    using (var probe = probeBackend.CreateSession())
    using (var finished = new ManualResetEventSlim())
    {
        probe.Ended += (_, _) => finished.Set();
        probe.Open(MediaPlaybackSource.FromBytes(CreateWav(80000), "audio/wav", isVideo: false));
        probe.Play();
        if (!SpinWait.SpinUntil(() => probe.State == MediaPlaybackState.Playing, TimeSpan.FromSeconds(5)))
            throw new TimeoutException("Native playback did not start.");
        var native = (LibVlcMediaPlaybackSession)probe;
        var beforeSeek = native.NativePlayer;
        var seekAccepted = probe.Seek(TimeSpan.FromSeconds(6));
        var seekReplacedPlayer = !ReferenceEquals(beforeSeek, native.NativePlayer);
        if (!SpinWait.SpinUntil(() => probe.State == MediaPlaybackState.Playing && !probe.IsSeekQueued, TimeSpan.FromSeconds(5)))
            throw new TimeoutException("Native seek did not start.");
        var seekObserved = SpinWait.SpinUntil(() => probe.Position >= TimeSpan.FromSeconds(5.75), TimeSpan.FromSeconds(5));
        var durationAfterSeek = probe.Duration.TotalMilliseconds;
        var positionAfterSeek = probe.Position.TotalMilliseconds;
        probe.Pause();
        var beforeResume = native.NativePlayer;
        probe.Play();
        var resumeReplacedPlayer = !ReferenceEquals(beforeResume, native.NativePlayer);
        var observed = new List<object>();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!finished.Wait(20) && DateTime.UtcNow < deadline)
            observed.Add(new { positionMs = probe.Position.TotalMilliseconds, durationMs = probe.Duration.TotalMilliseconds, state = probe.State.ToString() });
        Console.WriteLine(JsonSerializer.Serialize(new { ended = finished.IsSet, seekAccepted, seekObserved, seekReplacedPlayer, resumeReplacedPlayer, durationAfterSeek, positionAfterSeek, observed, finalPositionMs = probe.Position.TotalMilliseconds, finalDurationMs = probe.Duration.TotalMilliseconds }, new JsonSerializerOptions { WriteIndented = true }));
        return finished.IsSet && seekAccepted && seekObserved && seekReplacedPlayer && resumeReplacedPlayer ? 0 : 2;
    }
}

var factory = new LibVlcMediaPlaybackBackendFactory();
var availability = factory.Probe();
var nativeCreated = factory.TryCreate(out var backend, out var failure);
var states = new List<string>();
var playbackSignal = new ManualResetEventSlim();
var ended = false;
var sessionCreated = false;
var openSucceeded = false;
var playObserved = false;
var seekSucceeded = false;
var stopSucceeded = false;
MediaPlaybackFailure? sessionFailure = null;

try
{
    if (nativeCreated && backend is not null)
    {
        using var session = backend.CreateSession();
        sessionCreated = true;
        session.StateChanged += (_, state) =>
        {
            states.Add(state.ToString());
            if (state is MediaPlaybackState.Playing or MediaPlaybackState.Ended or MediaPlaybackState.Failed)
                playbackSignal.Set();
        };
        session.Ended += (_, _) =>
        {
            ended = true;
            playbackSignal.Set();
        };
        session.Failed += (_, playbackFailure) =>
        {
            sessionFailure = playbackFailure;
            playbackSignal.Set();
        };

        session.Open(MediaPlaybackSource.FromBytes(CreateWav(), "audio/wav", isVideo: false));
        openSucceeded = session.State is not MediaPlaybackState.Failed;
        session.Volume = 35;
        seekSucceeded = session.Capabilities.Seek && session.Seek(TimeSpan.FromMilliseconds(20));
        session.Play();
        playbackSignal.Wait(TimeSpan.FromSeconds(5));
        playObserved = states.Contains(MediaPlaybackState.Playing.ToString())
            || states.Contains(MediaPlaybackState.Ended.ToString());
        session.Stop();
        stopSucceeded = session.State == MediaPlaybackState.Stopped;
    }
}
finally
{
    backend?.Dispose();
}

var report = new
{
    os = RuntimeInformation.OSDescription,
    architecture = RuntimeInformation.OSArchitecture.ToString(),
    backend = availability.Capabilities.BackendName,
    isAvailable = availability.IsAvailable && nativeCreated,
    availability.Capabilities.Audio,
    availability.Capabilities.Video,
    availability.Capabilities.VideoSurface,
    availability.Capabilities.Seek,
    availability.Capabilities.Volume,
    failureReason = availability.FailureReason,
    failureKind = failure?.Kind.ToString(),
    failureException = failure?.Exception?.ToString(),
    sessionCreated,
    openSucceeded,
    playObserved,
    seekSucceeded,
    stopSucceeded,
    ended,
    states,
    sessionFailure = sessionFailure?.Message,
};

Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
return report.isAvailable
    && report.sessionCreated
    && report.openSucceeded
    && report.playObserved
    && report.seekSucceeded
    && report.stopSucceeded
    && report.sessionFailure is null
    ? 0
    : 2;

static byte[] CreateWav(int sampleCount = 1600)
{
    const int sampleRate = 8000;
    const short channels = 1;
    const short bitsPerSample = 16;
    var dataLength = sampleCount * channels * (bitsPerSample / 8);
    using var stream = new MemoryStream(44 + dataLength);
    using var writer = new BinaryWriter(stream);
    writer.Write("RIFF"u8.ToArray());
    writer.Write(36 + dataLength);
    writer.Write("WAVE"u8.ToArray());
    writer.Write("fmt "u8.ToArray());
    writer.Write(16);
    writer.Write((short)1);
    writer.Write(channels);
    writer.Write(sampleRate);
    writer.Write(sampleRate * channels * (bitsPerSample / 8));
    writer.Write((short)(channels * (bitsPerSample / 8)));
    writer.Write(bitsPerSample);
    writer.Write("data"u8.ToArray());
    writer.Write(dataLength);
    writer.Write(new byte[dataLength]);
    return stream.ToArray();
}

sealed class QueuedPlaybackContext : SynchronizationContext
{
    private readonly ConcurrentQueue<Action> _callbacks = new();
    public override void Post(SendOrPostCallback d, object? state) => _callbacks.Enqueue(() => d(state));
    public void Drain()
    {
        while (_callbacks.TryDequeue(out var callback)) callback();
    }
    public bool PumpUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline)
        {
            Drain();
            Thread.Sleep(5);
        }
        return condition();
    }
}
