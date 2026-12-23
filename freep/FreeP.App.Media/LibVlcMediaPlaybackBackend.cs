using LibVLCSharp.Shared;

namespace FreeP.App.Media;

public sealed class LibVlcMediaPlaybackBackendFactory : IMediaPlaybackBackendFactory
{
    private readonly Func<LibVLC> _libVlcFactory;
    private readonly Func<bool> _initialize;

    public LibVlcMediaPlaybackBackendFactory(
        Func<LibVLC>? libVlcFactory = null,
        Func<bool>? initialize = null)
    {
        _libVlcFactory = libVlcFactory ?? (() => new LibVLC());
        _initialize = initialize ?? DefaultInitialize;
    }

    public MediaPlaybackBackendAvailability Probe()
    {
        if (!TryCreate(out var backend, out var failure))
        {
            return new MediaPlaybackBackendAvailability(
                false,
                LibVlcMediaPlaybackBackend.UnavailableCapabilities(failure?.Message),
                failure?.Message);
        }

        var capabilities = backend!.Capabilities;
        backend.Dispose();
        return new MediaPlaybackBackendAvailability(true, capabilities);
    }

    public bool TryCreate(out IMediaPlaybackBackend? backend, out MediaPlaybackFailure? failure)
    {
        backend = null;
        failure = null;
        try
        {
            if (!_initialize())
            {
                failure = new MediaPlaybackFailure(
                    MediaPlaybackFailureKind.NativeLibraryUnavailable,
                    "LibVLC native libraries are unavailable on this runtime.");
                return false;
            }

            backend = new LibVlcMediaPlaybackBackend(_libVlcFactory());
            return true;
        }
        // Round 172: VLCException belongs in this list, and its absence made the whole graceful
        // path dead for the most ordinary failure there is. Core.Initialize() reports missing
        // natives by throwing LibVLCSharp's own VLCException ("Failed to load required native
        // libraries"), which derives straight from Exception and so matched none of the framework
        // types below -- so on any machine or CI image without the LibVLC native package (Linux
        // without libvlc, a build that does not pull the native runtime) the exception escaped
        // TryCreate, and Probe() -- whose entire contract is to report unavailability rather than
        // throw -- took the process with it instead of returning IsAvailable=false.
        catch (Exception ex) when (ex is VLCException or DllNotFoundException or EntryPointNotFoundException or TypeInitializationException or InvalidOperationException)
        {
            failure = new MediaPlaybackFailure(
                MediaPlaybackFailureKind.NativeLibraryUnavailable,
                "LibVLC could not be initialized on this runtime.",
                ex);
            return false;
        }
    }

    private static bool DefaultInitialize()
    {
        Core.Initialize();
        return true;
    }
}

public sealed class LibVlcMediaPlaybackBackend : IMediaPlaybackBackend
{
    private readonly LibVLC _libVlc;
    private bool _disposed;

    public LibVlcMediaPlaybackBackend(LibVLC libVlc)
    {
        _libVlc = libVlc ?? throw new ArgumentNullException(nameof(libVlc));
        Capabilities = new MediaPlaybackCapabilities(
            Audio: true,
            Video: true,
            VideoSurface: true,
            Seek: true,
            Volume: true,
            BackendName: "LibVLC");
    }

    public MediaPlaybackCapabilities Capabilities { get; }

    public IMediaPlaybackSession CreateSession()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new LibVlcMediaPlaybackSession(_libVlc, Capabilities);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _libVlc.Dispose();
    }

    internal static MediaPlaybackCapabilities UnavailableCapabilities(string? reason) =>
        new(false, false, false, false, false, "LibVLC", reason);
}

public sealed class LibVlcMediaPlaybackSession : IMediaPlaybackSession
{
    private readonly LibVLC _libVlc;
    private readonly MediaPlaybackCapabilities _capabilities;
    private readonly TempMediaPlaybackSourceStore _sourceStore = new();
    private readonly SynchronizationContext _callbackContext = SynchronizationContext.Current ?? new SynchronizationContext();
    private readonly MediaPlaybackNativeEventDispatcher _nativeEvents;
    private MediaPlayer? _player;
    private PlayerEvents? _playerEvents;
    private bool _requiresInitialPlayback;
    private bool _playRequested;
    private TimeSpan? _resumePosition;
    private LibVLCSharp.Shared.Media? _media;
    private Uri? _sourceUri;
    private bool _loop;
    private bool _disposed;
    private MediaPlaybackState _state = MediaPlaybackState.Idle;
    private int _volume = 100;
    private TimeSpan? _pendingPosition;
    private TimeSpan _lastDuration;

    public LibVlcMediaPlaybackSession(LibVLC libVlc, MediaPlaybackCapabilities capabilities)
    {
        _libVlc = libVlc ?? throw new ArgumentNullException(nameof(libVlc));
        _capabilities = capabilities;
        _nativeEvents = new MediaPlaybackNativeEventDispatcher(_callbackContext, () => _disposed ? null : _player);
    }

    public event EventHandler? Ended;
    public event EventHandler? NativePlayerChanged;
    public event EventHandler<MediaPlaybackFailure>? Failed;
    public event EventHandler<MediaPlaybackState>? StateChanged;

    public MediaPlaybackCapabilities Capabilities => _capabilities;
    public MediaPlaybackState State => _state;
    public bool IsSeekQueued => _pendingPosition is not null;
    public TimeSpan Position => _pendingPosition ?? TimeSpan.FromMilliseconds(Math.Max(0, _player?.Time ?? 0));
    public TimeSpan Duration
    {
        get
        {
            var length = _player?.Length ?? 0;
            if (length > 0) _lastDuration = TimeSpan.FromMilliseconds(length);
            return _lastDuration;
        }
    }
    public int Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 100);
            if (_player is not null)
                _player.Volume = _volume;
        }
    }

    public MediaPlayer NativePlayer =>
        _player ?? throw new InvalidOperationException("Open a media source before requesting the native player.");

    public void Open(MediaPlaybackSource source)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(source);
        Stop();
        try
        {
            _sourceUri = _sourceStore.Materialize(source);
            _loop = source.Loop;
            _media = new LibVLCSharp.Shared.Media(_libVlc, _sourceUri);
            CreatePlayer();
            SetState(MediaPlaybackState.Opening);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UriFormatException or InvalidOperationException)
        {
            Fail(MediaPlaybackFailureKind.InvalidSource, "LibVLC rejected the media source.", ex);
        }
    }

    public void Play()
    {
        if (_player is null)
        {
            Fail(MediaPlaybackFailureKind.InvalidSource, "No media source is open.");
            return;
        }

        try
        {
            // Managed state may still be Playing while native EndReached is queued.
            // Query the native player before deciding whether this is a redundant request.
            if (!_requiresInitialPlayback)
            {
                if (_playRequested && _resumePosition is null &&
                    _player.State is VLCState.NothingSpecial or VLCState.Opening or VLCState.Buffering or VLCState.Playing)
                    return;

                var position = _resumePosition ?? TimeSpan.Zero;
                ReplacePlayer(position);
            }
            _resumePosition = null;
            _requiresInitialPlayback = false;
            _playRequested = true;
            if (!_player.Play())
                Fail(MediaPlaybackFailureKind.EngineError, "LibVLC could not start media playback.");
        }
        catch (Exception ex)
        {
            Fail(MediaPlaybackFailureKind.EngineError, "LibVLC raised an error while starting playback.", ex);
        }
    }

    public void Pause()
    {
        _resumePosition = Position;
        _playRequested = false;
        try
        {
            _player?.Pause();
            SetState(MediaPlaybackState.Paused);
        }
        catch (Exception ex) { Fail(MediaPlaybackFailureKind.EngineError, "LibVLC raised an error while pausing playback.", ex); }
    }

    public void Stop()
    {
        _playRequested = false;
        try { _player?.Stop(); }
        catch (Exception ex) { Fail(MediaPlaybackFailureKind.EngineError, "LibVLC raised an error while stopping playback.", ex); }
        ReleaseNativeMedia();
        if (!_disposed)
            SetState(MediaPlaybackState.Stopped);
    }

    public bool Seek(TimeSpan position)
    {
        if (_player is null || !_capabilities.Seek)
            return false;

        try
        {
            if (!_requiresInitialPlayback)
            {
                var wasPlaying = _playRequested;
                ReplacePlayer(position);
                if (wasPlaying)
                    Play();
                else
                    SetState(MediaPlaybackState.Paused);
                return true;
            }
            if (_requiresInitialPlayback || _state is not (MediaPlaybackState.Playing or MediaPlaybackState.Paused))
            {
                _pendingPosition = position;
                return true;
            }
            var milliseconds = Math.Max(0, (long)position.TotalMilliseconds);
            _player.Time = milliseconds;
            return true;
        }
        catch (Exception ex)
        {
            Fail(MediaPlaybackFailureKind.EngineError, "LibVLC raised an error while seeking.", ex);
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseNativeMedia();
        _sourceStore.ReleaseAll();
        SetState(MediaPlaybackState.Stopped);
    }

    private void OnEndReached(MediaPlayer player)
    {
        _nativeEvents.Post(player, CompletePlayback);
    }

    private void CompletePlayback()
    {
        if (!_playRequested) return;
        _playRequested = false;
        if (MediaPlaybackLoopPolicy.ShouldReplay(_loop, _disposed))
        {
            try
            {
                ReplacePlayer(TimeSpan.Zero);
                Play();
            }
            catch (Exception ex)
            {
                Fail(MediaPlaybackFailureKind.EngineError, "LibVLC raised an error while restarting looping media playback.", ex);
            }

            return;
        }

        SetState(MediaPlaybackState.Ended);
        Ended?.Invoke(this, EventArgs.Empty);
    }

    private void OnEncounteredError(MediaPlayer player) => _callbackContext.Post(_ =>
    {
        if (!_disposed && ReferenceEquals(player, _player))
            Fail(MediaPlaybackFailureKind.EngineError, "LibVLC reported a media playback error.");
    }, null);

    private void OnPlaying(MediaPlayer player)
    {
        // LibVLC may ignore seeks before Playing and must not be called from its callback thread.
        _callbackContext.Post(_ =>
        {
            if (_disposed || _player is null || !ReferenceEquals(player, _player)) return;
            try
            {
                if (_pendingPosition is { } position)
                {
                    _player.Time = Math.Max(0, (long)position.TotalMilliseconds);
                    _pendingPosition = null;
                }
                if (!_playRequested)
                {
                    _player.Pause();
                    SetState(MediaPlaybackState.Paused);
                    return;
                }
                SetState(MediaPlaybackState.Playing);
            }
            catch (Exception ex)
            {
                _pendingPosition = null;
                Fail(MediaPlaybackFailureKind.EngineError, "LibVLC could not apply the queued seek.", ex);
            }
        }, null);
    }
    private void OnStateChanged(MediaPlayer player, MediaPlaybackState state) => _callbackContext.Post(_ =>
    {
        if (!_disposed && ReferenceEquals(player, _player)) SetState(state);
    }, null);

    private void CreatePlayer()
    {
        var player = new MediaPlayer(_media ?? throw new InvalidOperationException("No media is open.")) { Volume = _volume };
        _player = player;
        _playerEvents = new PlayerEvents(this, player);
        _requiresInitialPlayback = true;
    }

    private void ReplacePlayer(TimeSpan position)
    {
        _ = Duration;
        var oldPlayer = _player;
        var oldEvents = _playerEvents;
        CreatePlayer();
        _pendingPosition = position;
        _resumePosition = null;
        SetState(MediaPlaybackState.Opening);
        NativePlayerChanged?.Invoke(this, EventArgs.Empty);
        oldEvents?.Dispose();
        oldPlayer?.Dispose();
    }

    // Each callback closes over the native player that produced it. A late callback
    // remains attributable to that player even after a seek replaces it.
    private sealed class PlayerEvents : IDisposable
    {
        private readonly MediaPlayer _player;
        private readonly EventHandler<EventArgs> _ended;
        private readonly EventHandler<EventArgs> _error;
        private readonly EventHandler<EventArgs> _playing;
        private readonly EventHandler<EventArgs> _paused;
        private readonly EventHandler<EventArgs> _stopped;

        public PlayerEvents(LibVlcMediaPlaybackSession owner, MediaPlayer player)
        {
            _player = player;
            _ended = (_, _) => owner.OnEndReached(player);
            _error = (_, _) => owner.OnEncounteredError(player);
            _playing = (_, _) => owner.OnPlaying(player);
            _paused = (_, _) => owner.OnStateChanged(player, MediaPlaybackState.Paused);
            _stopped = (_, _) => owner.OnStateChanged(player, MediaPlaybackState.Stopped);
            player.EndReached += _ended;
            player.EncounteredError += _error;
            player.Playing += _playing;
            player.Paused += _paused;
            player.Stopped += _stopped;
        }

        public void Dispose()
        {
            _player.EndReached -= _ended;
            _player.EncounteredError -= _error;
            _player.Playing -= _playing;
            _player.Paused -= _paused;
            _player.Stopped -= _stopped;
        }
    }

    private void Fail(MediaPlaybackFailureKind kind, string message, Exception? exception = null)
    {
        SetState(MediaPlaybackState.Failed);
        Failed?.Invoke(this, new MediaPlaybackFailure(kind, message, exception));
    }

    private void SetState(MediaPlaybackState state)
    {
        if (_state == state) return;
        _state = state;
        StateChanged?.Invoke(this, state);
    }

    private void ReleaseNativeMedia()
    {
        _loop = false;
        _pendingPosition = null;
        _resumePosition = null;
        _lastDuration = TimeSpan.Zero;
        if (_player is not null)
        {
            _playerEvents?.Dispose();
            _playerEvents = null;
            _player.Dispose();
            _player = null;
        }

        _media?.Dispose();
        _media = null;
        if (_sourceUri is not null)
            _sourceStore.Release(_sourceUri);
        _sourceUri = null;
    }
}
