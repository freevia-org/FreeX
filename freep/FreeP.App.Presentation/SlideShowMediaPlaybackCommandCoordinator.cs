namespace FreeP.App.Compositor;

/// <summary>
/// Applies shared media playback commands and forwards resulting visual snapshots
/// to the native media surface.
/// </summary>
public sealed class SlideShowMediaPlaybackCommandCoordinator
{
    private readonly Action<SlideShowMediaPlaybackSnapshot> _applySnapshot;
    private readonly Action<SlideShowMediaPlaybackHandle>? _onSeek;

    public SlideShowMediaPlaybackCommandCoordinator(
        Action<SlideShowMediaPlaybackSnapshot> applySnapshot,
        SlideShowMediaPlaybackSession? session = null,
        Action<SlideShowMediaPlaybackHandle>? onSeek = null)
    {
        _applySnapshot = applySnapshot ?? throw new ArgumentNullException(nameof(applySnapshot));
        Session = session ?? new SlideShowMediaPlaybackSession();
        _onSeek = onSeek;
    }

    public SlideShowMediaPlaybackSession Session { get; }

    public bool TrySeek(uint shapeId, TimeSpan position) =>
        ApplySeek(Session.TrySeek(shapeId, position, out var snapshot), snapshot);

    public bool TrySeekToBookmark(uint shapeId, string bookmarkName) =>
        ApplySeek(Session.TrySeekToBookmark(shapeId, bookmarkName, out var snapshot), snapshot);

    public bool TrySetVolume(uint shapeId, int volumePercent) =>
        Apply(Session.TrySetVolume(shapeId, volumePercent, out var snapshot), snapshot);

    public void EnforcePlaybackState()
    {
        foreach (var snapshot in Session.EnforcePlaybackState())
            _applySnapshot(snapshot);
    }

    private bool Apply(bool result, SlideShowMediaPlaybackSnapshot? snapshot)
    {
        if (snapshot is not null)
            _applySnapshot(snapshot);
        return result;
    }

    private bool ApplySeek(bool result, SlideShowMediaPlaybackSnapshot? snapshot)
    {
        if (result && snapshot?.Handle is { } handle)
            _onSeek?.Invoke(handle);
        return Apply(result, snapshot);
    }
}
