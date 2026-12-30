using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>
/// Minimal native playback surface consumed by the shared slideshow media session.
/// Platform adapters continue to own media object creation, source materialization,
/// visual overlays, native events, and disposal.
/// </summary>
public interface IMediaPlaybackPort
{
    bool IsPlaying { get; }
    // A queued position is not evidence that the native seek has been applied.
    bool IsSeekQueued => false;
    TimeSpan Position { get; }
    TimeSpan Duration { get; }
    int VolumePercent { set; }

    void Play();
    void Pause();
    void Stop();
    bool Seek(TimeSpan position);
}

public sealed record SlideShowMediaPlaybackSnapshot(
    uint ShapeId,
    bool IsPlaying,
    bool ShowVisual,
    bool UseFullScreen,
    int BaseVolumePercent,
    int EffectiveVolumePercent,
    SlideShowMediaEndAction? EndAction = null)
{
    public SlideShowMediaPlaybackHandle? Handle { get; init; }
}

public sealed class SlideShowMediaPlaybackHandle
{
    private long _generation;

    internal SlideShowMediaPlaybackHandle(
        uint shapeId,
        MediaInfo media,
        IMediaPlaybackPort port,
        int baseVolumePercent,
        SlideShowMediaEntry? entry)
    {
        ShapeId = shapeId;
        Media = media;
        Port = port;
        Entry = entry;
        BaseVolumePercent = baseVolumePercent;
        RemainingSlides = Math.Max(1, media.StopAfterSlides);
    }

    public uint ShapeId { get; }
    public MediaInfo Media { get; }
    public IMediaPlaybackPort Port { get; }
    public SlideShowMediaEntry? Entry { get; }
    public int BaseVolumePercent { get; internal set; }
    public int RemainingSlides { get; internal set; }
    public long Generation => Interlocked.Read(ref _generation);
    internal void SupersedeCompletion() => Interlocked.Increment(ref _generation);
    internal TimeSpan? PendingTrimSeek { get; set; }
    internal long TrimSeekTimestamp { get; set; }
    internal bool SeekAwaitingSubmission { get; set; }
    internal TimeSpan TrimSeekOrigin { get; set; }
    internal bool TrimSeekFailed { get; set; }
    internal bool IsPaused { get; set; }
}

public sealed record SlideShowMediaEnterResult(
    bool IsContiguous,
    IReadOnlyList<SlideShowMediaPlaybackHandle> Retained,
    IReadOnlyList<SlideShowMediaPlaybackHandle> Released,
    bool IsRedisplay = false);

/// <summary>
/// One display entry, distinct from the source index used to resolve captions.
/// Reusing the same instance denotes a redraw, not another navigation.
/// </summary>
public sealed class SlideShowMediaEntry(int routeIndex, bool isForwardAdvance = false)
{
    public int RouteIndex { get; } = routeIndex;
    public bool IsForwardAdvance { get; } = isForwardAdvance;
}

/// <summary>
/// Renderer-neutral slideshow media state. WPF and Avalonia adapt their native
/// players to <see cref="IMediaPlaybackPort"/> and apply returned visual snapshots.
/// </summary>
public sealed class SlideShowMediaPlaybackSession
{
    private readonly TimeProvider _clock;
    private readonly List<SlideShowMediaPlaybackHandle> _active = [];
    private SlideShowMediaEntry? _entry;

    public SlideShowMediaPlaybackSession(TimeProvider? clock = null) =>
        _clock = clock ?? TimeProvider.System;

    public IReadOnlyList<SlideShowMediaPlaybackHandle> Active => _active;

    public SlideShowMediaEnterResult EnterSlide(SlideShowMediaEntry? entry)
    {
        if (entry is not null && ReferenceEquals(entry, _entry))
            return new SlideShowMediaEnterResult(true, _active.ToArray(), [], true);

        var retained = new List<SlideShowMediaPlaybackHandle>();
        var released = new List<SlideShowMediaPlaybackHandle>();
        var continues = _entry is { RouteIndex: >= 0 }
            && entry is { IsForwardAdvance: true }
            && entry.RouteIndex == _entry.RouteIndex + 1;

        if (continues)
        {
            for (var index = _active.Count - 1; index >= 0; index--)
            {
                var handle = _active[index];
                if (handle.Media.IsVideo || handle.RemainingSlides <= 1)
                {
                    SafeStop(handle.Port);
                    _active.RemoveAt(index);
                    released.Add(handle);
                    continue;
                }

                handle.RemainingSlides--;
                retained.Add(handle);
            }

            retained.Reverse();
            released.Reverse();
        }
        else
        {
            released.AddRange(ReleaseAll());
        }

        _entry = entry;
        return new SlideShowMediaEnterResult(continues, retained, released);
    }

    public SlideShowMediaPlaybackHandle Register(
        uint shapeId,
        MediaInfo media,
        IMediaPlaybackPort port)
    {
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(port);

        var handle = new SlideShowMediaPlaybackHandle(
            shapeId,
            media,
            port,
            SlideShowMediaInteractionPlanner.NormalizeVolumePercent(media.VolumePercent),
            _entry);
        _active.Add(handle);
        try
        {
            if (!SeekToTrimStart(handle))
                throw new InvalidOperationException("Media could not seek to its trim start.");
            ApplyFade(handle, handle.PendingTrimSeek);
            if (media.PlaybackStartMode == MediaPlaybackStartMode.Automatically)
                StartPlayback(handle);

            return handle;
        }
        catch
        {
            _active.Remove(handle);
            SafeStop(port);
            throw;
        }
    }

    public IReadOnlyList<SlideShowMediaPlaybackHandle> Teardown()
    {
        var released = ReleaseAll();
        _entry = null;
        return released;
    }

    public void Unregister(SlideShowMediaPlaybackHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (_active.Remove(handle))
            SafeStop(handle.Port);
    }

    public bool RequiresPeriodicUpdate(SlideShowMediaPlaybackHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        var media = handle.Media;
        return handle.PendingTrimSeek is not null || media.Loop || media.RewindAfterPlaying ||
            HasPositiveTiming(media.TrimStartMilliseconds) ||
            HasPositiveTiming(media.TrimEndMilliseconds) ||
            HasPositiveTiming(media.FadeInMilliseconds) ||
            HasPositiveTiming(media.FadeOutMilliseconds);
    }

    public bool TryHandleClick(uint shapeId, out SlideShowMediaPlaybackSnapshot? snapshot)
    {
        var handle = Find(shapeId);
        if (handle is null)
        {
            snapshot = null;
            return false;
        }

        try
        {
            handle.SupersedeCompletion();
            if (handle.Port.IsPlaying)
            {
                handle.Port.Pause();
                handle.IsPaused = true;
            }
            else
                StartPlayback(handle);

            snapshot = Snapshot(handle);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            snapshot = Snapshot(handle);
            return false;
        }
    }

    public bool TrySeek(
        uint shapeId,
        TimeSpan position,
        out SlideShowMediaPlaybackSnapshot? snapshot)
    {
        var handle = Find(shapeId);
        if (handle is null || position < TimeSpan.Zero)
        {
            snapshot = null;
            return false;
        }

        handle.SupersedeCompletion();
        return TrySeek(handle, position, out snapshot);
    }

    public bool TrySeekToBookmark(
        uint shapeId,
        string bookmarkName,
        out SlideShowMediaPlaybackSnapshot? snapshot)
    {
        var handle = Find(shapeId);
        if (handle is null || !SlideShowMediaInteractionPlanner.TryResolveMediaBookmarkPosition(
                handle.Media,
                bookmarkName,
                handle.Port.Duration,
                out var position))
        {
            snapshot = null;
            return false;
        }

        handle.SupersedeCompletion();
        return TrySeek(handle, position, out snapshot);
    }

    public bool TrySetVolume(
        uint shapeId,
        int volumePercent,
        out SlideShowMediaPlaybackSnapshot? snapshot)
    {
        var handle = Find(shapeId);
        if (handle is null)
        {
            snapshot = null;
            return false;
        }

        handle.BaseVolumePercent = SlideShowMediaInteractionPlanner.NormalizeVolumePercent(volumePercent);
        try
        {
            ApplyFade(handle);
            snapshot = Snapshot(handle);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            snapshot = Snapshot(handle);
            return false;
        }
    }

    /// <summary>
    /// Reapplies trim and fade state after a native player reports that metadata is available.
    /// </summary>
    public bool Synchronize(
        SlideShowMediaPlaybackHandle handle,
        out SlideShowMediaPlaybackSnapshot? snapshot)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (!_active.Contains(handle))
        {
            snapshot = null;
            return false;
        }

        if (handle.TrimSeekFailed)
        {
            snapshot = Snapshot(handle, SlideShowMediaEndAction.Stop);
            return false;
        }
        if (handle.PendingTrimSeek is { } target)
        {
            if (TrimSeekObserved(handle, target))
            {
                ApplyFade(handle);
                snapshot = Snapshot(handle);
                return true;
            }
            if (TrimSeekExpired(handle))
            {
                FailTrimSeek(handle);
                snapshot = Snapshot(handle, SlideShowMediaEndAction.Stop);
                return false;
            }
            ApplyFade(handle, target);
            snapshot = Snapshot(handle);
            return true;
        }

        return TrySeek(handle, handle.Port.Position, out snapshot);
    }

    // Native completion can be queued before navigation disposes the player.
    public bool TryHandleEnded(
        SlideShowMediaPlaybackHandle handle,
        long generation,
        bool requireEndPosition,
        out SlideShowMediaPlaybackSnapshot? snapshot)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (!_active.Contains(handle) || handle.Generation != generation ||
            (requireEndPosition && !IsAtNativeEnd(handle.Port.Position, handle.Port.Duration)))
        {
            snapshot = null;
            return false;
        }

        snapshot = HandleEnded(handle);
        return true;
    }

    public static bool IsAtNativeEnd(TimeSpan position, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            return true;

        var tolerance = TimeSpan.FromTicks(Math.Min(duration.Ticks / 10, TimeSpan.FromMilliseconds(250).Ticks));
        return position >= duration - tolerance;
    }

    public SlideShowMediaPlaybackSnapshot HandleEnded(SlideShowMediaPlaybackHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (!_active.Contains(handle))
            throw new InvalidOperationException("The media playback handle has been released.");

        handle.SupersedeCompletion();

        if (handle.TrimSeekFailed)
            return Snapshot(handle, SlideShowMediaEndAction.Stop);
        if (handle.PendingTrimSeek is { } pending && !TrimSeekObserved(handle, pending))
        {
            if (!TrimSeekExpired(handle))
                return Snapshot(handle);
            FailTrimSeek(handle);
            return Snapshot(handle, SlideShowMediaEndAction.Stop);
        }

        var action = SlideShowMediaInteractionPlanner.ResolveEndAction(handle.Media);
        handle.IsPaused = false;
        try
        {
            switch (action)
            {
                case SlideShowMediaEndAction.Loop:
                    if (!SeekToTrimStart(handle, force: true, out var loopStart))
                    {
                        handle.Port.Pause();
                        action = SlideShowMediaEndAction.Stop;
                        break;
                    }
                    ApplyFade(handle, loopStart);
                    handle.Port.Play();
                    break;
                case SlideShowMediaEndAction.Rewind:
                    if (SeekToTrimStart(handle, force: true, out var rewindStart))
                        ApplyFade(handle, rewindStart);
                    else
                        action = SlideShowMediaEndAction.Stop;
                    handle.Port.Pause();
                    break;
                default:
                    handle.Port.Pause();
                    break;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            action = SlideShowMediaEndAction.Stop;
            try { handle.Port.Pause(); }
            catch (Exception pauseError) when (pauseError is not OutOfMemoryException) { }
        }

        return Snapshot(handle, action);
    }

    public IReadOnlyList<SlideShowMediaPlaybackSnapshot> EnforcePlaybackState()
    {
        var updates = new List<SlideShowMediaPlaybackSnapshot>();
        foreach (var handle in _active.ToArray())
        {
            try
            {
                if (handle.TrimSeekFailed)
                {
                    if (handle.Port.IsPlaying)
                    {
                        handle.Port.Pause();
                        updates.Add(Snapshot(handle, SlideShowMediaEndAction.Stop));
                    }
                    continue;
                }
                if (handle.PendingTrimSeek is { } target)
                {
                    // Acceptance is not completion. Do not enforce the old end position
                    // or its fade while the native player is still seeking.
                    if (!TrimSeekObserved(handle, target) &&
                        !TrimSeekExpired(handle))
                    {
                        ApplyFade(handle, target);
                        continue;
                    }
                    else if (handle.PendingTrimSeek is not null)
                    {
                        // A stalled seek must not produce an unbounded restart loop.
                        FailTrimSeek(handle);
                        updates.Add(Snapshot(handle, SlideShowMediaEndAction.Stop));
                        continue;
                    }
                }
                if (!handle.Port.IsPlaying)
                    continue;

                ApplyFade(handle);
                if (SlideShowMediaInteractionPlanner.IsAtOrPastTrimEnd(
                        handle.Media,
                        handle.Port.Position,
                        handle.Port.Duration))
                {
                    updates.Add(HandleEnded(handle));
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
        }

        return updates;
    }

    public SlideShowMediaPlaybackSnapshot Snapshot(
        SlideShowMediaPlaybackHandle handle,
        SlideShowMediaEndAction? endAction = null)
    {
        ArgumentNullException.ThrowIfNull(handle);
        var isPlaying = handle.Port.IsPlaying;
        return new SlideShowMediaPlaybackSnapshot(
            handle.ShapeId,
            isPlaying,
            handle.Media.IsVideo && (isPlaying || handle.IsPaused || handle.Media.ShowWhenStopped),
            (isPlaying || handle.IsPaused) && handle.Media.PlayFullScreen,
            handle.BaseVolumePercent,
            SlideShowMediaInteractionPlanner.ComputeEffectiveVolumePercent(
                handle.Media,
                handle.BaseVolumePercent,
                handle.Port.Position,
                handle.Port.Duration),
            endAction)
        {
            Handle = handle
        };
    }

    private bool TrySeek(
        SlideShowMediaPlaybackHandle handle,
        TimeSpan position,
        out SlideShowMediaPlaybackSnapshot? snapshot)
    {
        var window = SlideShowMediaInteractionPlanner.ResolveTrimWindow(
            handle.Media,
            handle.Port.Duration);
        var bounded = position < window.Start ? window.Start
            : position > window.End ? window.End : position;

        try
        {
            var origin = handle.Port.Position;
            var didSeek = handle.Port.Seek(bounded);
            if (didSeek)
            {
                handle.PendingTrimSeek = handle.Port.IsSeekQueued || handle.Port.Position != bounded ? bounded : null;
                handle.TrimSeekOrigin = origin;
                handle.TrimSeekTimestamp = _clock.GetTimestamp();
                handle.SeekAwaitingSubmission = handle.Port.IsSeekQueued;
                handle.TrimSeekFailed = false;
                ApplyFade(handle, bounded);
            }
            snapshot = Snapshot(handle);
            return didSeek;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            snapshot = Snapshot(handle);
            return false;
        }
    }

    private void StartPlayback(SlideShowMediaPlaybackHandle handle)
    {
        if (!SeekToTrimStart(handle))
            throw new InvalidOperationException("Media could not seek to its trim start.");
        ApplyFade(handle, handle.PendingTrimSeek);
        handle.Port.Play();
        handle.IsPaused = false;
    }

    private bool TrimSeekObserved(SlideShowMediaPlaybackHandle handle, TimeSpan target)
    {
        if (handle.Port.IsSeekQueued)
        {
            handle.SeekAwaitingSubmission = true;
            return false;
        }
        if (handle.SeekAwaitingSubmission)
        {
            // Queued seeks cannot complete until the native player submits them.
            handle.SeekAwaitingSubmission = false;
            handle.TrimSeekTimestamp = _clock.GetTimestamp();
        }
        var position = handle.Port.Position;
        if (handle.TrimSeekOrigin > target && position >= handle.TrimSeekOrigin ||
            position == handle.TrimSeekOrigin && position != target ||
            position < target || position - target > TimeSpan.FromMilliseconds(250))
            return false;

        handle.PendingTrimSeek = null;
        return true;
    }

    private bool TrimSeekExpired(SlideShowMediaPlaybackHandle handle) =>
        !handle.SeekAwaitingSubmission && _clock.GetElapsedTime(handle.TrimSeekTimestamp) >= TimeSpan.FromSeconds(2);

    private static void FailTrimSeek(SlideShowMediaPlaybackHandle handle)
    {
        handle.PendingTrimSeek = null;
        handle.TrimSeekFailed = true;
        handle.Port.Pause();
    }

    private bool SeekToTrimStart(SlideShowMediaPlaybackHandle handle, bool force = false)
        => SeekToTrimStart(handle, force, out _);

    private bool SeekToTrimStart(
        SlideShowMediaPlaybackHandle handle, bool force, out TimeSpan start)
    {
        var window = SlideShowMediaInteractionPlanner.ResolveTrimWindow(
            handle.Media,
            handle.Port.Duration);
        start = window.Start;
        if (!force && handle.PendingTrimSeek is { } pending)
        {
            // A user seek may still be queued while the native position remains before the trim start.
            if (TrimSeekObserved(handle, pending) || !TrimSeekExpired(handle))
                return true;
            FailTrimSeek(handle);
            return false;
        }
        var position = handle.Port.Position;
        if (force || handle.TrimSeekFailed || position < window.Start ||
            (window.End != TimeSpan.MaxValue && position >= window.End))
        {
            if (!handle.Port.Seek(window.Start))
                return false;
            handle.PendingTrimSeek = start;
            handle.TrimSeekFailed = false;
            handle.TrimSeekOrigin = position;
            handle.TrimSeekTimestamp = _clock.GetTimestamp();
            handle.SeekAwaitingSubmission = handle.Port.IsSeekQueued;
            if (!handle.Port.IsSeekQueued && handle.Port.Position == start)
                handle.PendingTrimSeek = null;
        }
        return true;
    }

    private static void ApplyFade(SlideShowMediaPlaybackHandle handle, TimeSpan? position = null)
    {
        // Native seek acceptance can precede the position update.
        handle.Port.VolumePercent = SlideShowMediaInteractionPlanner.ComputeEffectiveVolumePercent(
            handle.Media,
            handle.BaseVolumePercent,
            position ?? handle.Port.Position,
            handle.Port.Duration);
    }

    // Shape IDs are local to the displayed slide; retained audio may reuse one.
    private SlideShowMediaPlaybackHandle? Find(uint shapeId) =>
        _active.FirstOrDefault(candidate => candidate.ShapeId == shapeId && ReferenceEquals(candidate.Entry, _entry));

    private IReadOnlyList<SlideShowMediaPlaybackHandle> ReleaseAll()
    {
        var released = _active.ToArray();
        foreach (var handle in released)
            SafeStop(handle.Port);
        _active.Clear();
        return released;
    }

    private static void SafeStop(IMediaPlaybackPort port)
    {
        try
        {
            port.Stop();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
    }

    private static bool HasPositiveTiming(double value) => value > 0 && double.IsFinite(value);
}
