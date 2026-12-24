using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LibVLCSharp.Avalonia;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.App.Media;
using FreeP.Core.Model;

namespace FreeP.App.Avalonia;

/// <summary>
/// Avalonia slideshow adapter for the shared LibVLC playback engine.
/// Poster/click behavior remains deterministic when native LibVLC is unavailable.
/// </summary>
internal sealed partial class AvaloniaSlideShowMediaController
{
    private sealed class MediaSlot
    {
        public required uint ShapeId { get; init; }
        public required IMediaPlaybackSession Session { get; init; }
        public required SlideShowMediaPlaybackHandle Playback { get; init; }
        public required EventHandler<MediaPlaybackState> StateChanged { get; init; }
        public required LayoutRect AuthoredBounds { get; init; }
        public VideoView? VideoView { get; init; }
        public SlideShowMediaCaptionSource? CaptionSource { get; init; }
        public PresentationMediaTranscriptTrackDescriptor? CaptionTrack => CaptionSource?.Track;
        public Dictionary<int, (Border Host, TextBlock Text)> CaptionViews { get; } = new();
        public SlideShowCaptionDisplayState CaptionDisplay { get; } = new();
    }

    private readonly Panel _overlay;
    private readonly IMediaPlaybackBackendFactory _backendFactory;
    private readonly List<MediaSlot> _slots = new();
    private readonly SlideShowMediaPlaybackCommandCoordinator _playback;
    private SlideShowMediaPlaybackSession PlaybackSession => _playback.Session;
    private readonly DispatcherTimer _captionTimer;
    private IMediaPlaybackBackend? _backend;
    private IMediaPlaybackSession? _transitionSoundSession;
    private IReadOnlyList<SlideShowMediaShapePlan> _active = Array.Empty<SlideShowMediaShapePlan>();
    private readonly SlideShowMediaNativeInteractionSession _interaction = new();

    public AvaloniaSlideShowMediaController(
        Panel overlay,
        IMediaPlaybackBackendFactory? backendFactory = null)
    {
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _backendFactory = backendFactory ?? new LibVlcMediaPlaybackBackendFactory();
        _playback = new SlideShowMediaPlaybackCommandCoordinator(ApplyPlaybackSnapshot, onSeek: ResetCaptionDisplayForPlayback);
        _captionTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100),
        };
        _captionTimer.Tick += (_, _) =>
        {
            EnforcePlaybackState();
            UpdateCaptions();
        };
    }

    public IReadOnlyList<SlideShowMediaShapePlan> Active => _active;
    public MediaPlaybackBackendAvailability? Availability { get; private set; }
    public MediaPlaybackFailure? LastFailure { get; private set; }
    public SlideShowMediaClickPlan LastClick { get; private set; } = SlideShowMediaClickPlan.NotMedia;

    public void SetCanvasBounds(double canvasW, double canvasH)
    {
        _interaction.SetCanvasBounds(canvasW, canvasH);
        _overlay.Width = Math.Max(1, canvasW);
        _overlay.Height = Math.Max(1, canvasH);
    }

    /// <summary>
    /// Repositions active media and caption overlays after the slideshow canvas changes size.
    /// The shared planner owns the letterbox calculation used here and by click hit-testing.
    /// </summary>
    public void UpdateLayout(
        Slide slide,
        double slideDipW,
        double slideDipH,
        double canvasW,
        double canvasH)
    {
        ArgumentNullException.ThrowIfNull(slide);
        if (_interaction.ActiveSlide is not null && !ReferenceEquals(_interaction.ActiveSlide, slide))
        {
            Teardown();
            SetCanvasBounds(canvasW, canvasH);
            return;
        }

        SetCanvasBounds(canvasW, canvasH);
        _interaction.UpdateLayout(slide, slideDipW, slideDipH, canvasW, canvasH);

        foreach (var slot in _slots)
        {
            var projection = SlideShowMediaInteractionPlanner.PlanCaptionProjection(
                slide,
                slot.ShapeId,
                slot.CaptionTrack,
                slot.Session.Position,
                PlaybackSession.Snapshot(slot.Playback).UseFullScreen,
                slideDipW,
                slideDipH,
                canvasW,
                canvasH);
            if (projection.Placement is not { } placement)
                continue;

            if (slot.VideoView is not null)
                ApplyVideoViewBounds(slot.VideoView, placement.MediaBounds);

        }
        UpdateCaptions();
    }

    public void EnterSlide(
        SlideShowMediaNativeEntryRequest request,
        SlideShowMediaEntry? mediaEntry = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        SetCanvasBounds(request.CanvasWidth, request.CanvasHeight);
        var enterResult = PlaybackSession.EnterSlide(mediaEntry);
        if (enterResult.IsRedisplay)
            return;
        ApplyEnterResult(enterResult);
        if (!enterResult.IsContiguous)
            ReleaseBackend();
        var entryPlan = _interaction.Enter(request);
        _active = entryPlan.Active;

        if (!entryPlan.HasPlayableSource || !EnsureBackend())
        {
            RefreshPlaybackTimer();
            return;
        }

        foreach (var entry in entryPlan.Items)
        {
            var shape = entry.Shape;
            var plan = entry.Surface;
            if (!plan.HasSource || !MediaPlaybackSourceFactory.TryCreate(
                    entry.Media.Bytes,
                    entry.Media.LinkUrl,
                    entry.Media.ContentType,
                    entry.Media.IsVideo,
                    out var source,
                    loop: false))
                continue;

            IMediaPlaybackSession? session = null;
            VideoView? view = null;
            SlideShowMediaPlaybackHandle? playback = null;
            EventHandler<MediaPlaybackState>? stateChanged = null;
            try
            {
                session = _backend!.CreateSession();
                session.Failed += OnSessionFailed;
                session.Open(source!);
                var port = new AvaloniaMediaPlaybackPort(session);
                if (entry.Media.IsVideo && session is LibVlcMediaPlaybackSession)
                {
                    var nativeSession = (LibVlcMediaPlaybackSession)session;
                    view = CreateVideoView(nativeSession, plan.Bounds);
                    var nativeView = view;
                    nativeSession.NativePlayerChanged += (_, _) => nativeView.MediaPlayer = nativeSession.NativePlayer;
                }
                // LibVLC raises EndReached on its own native worker thread, so this handler does not
                // arrive on the UI thread the way the WPF player's events do. Touching the VideoView
                // from here would be a cross-thread visual mutation, and calling back into the
                // player (Pause/Seek) directly from a LibVLC callback is its own hazard. Marshal the
                // whole body onto the UI thread instead.
                // The backend verifies the originating native player before raising Ended.
                session.Ended += (_, _) =>
                {
                    var completed = playback;
                    if (completed is null) return;
                    var generation = completed.Generation;
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (PlaybackSession.TryHandleEnded(completed, generation, requireEndPosition: false,
                                out var snapshot) && snapshot is not null)
                            ApplyPlaybackSnapshot(snapshot);
                    });
                };
                stateChanged = (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    if (playback is not null && _slots.Any(slot => ReferenceEquals(slot.Playback, playback)))
                        ApplyPlaybackSnapshot(PlaybackSession.Snapshot(playback));
                });
                session.StateChanged += stateChanged;

                playback = PlaybackSession.Register(shape.Id, entry.Media, port);
                var slot = new MediaSlot
                {
                    ShapeId = shape.Id,
                    Session = session,
                    Playback = playback,
                    StateChanged = stateChanged,
                    AuthoredBounds = plan.Bounds,
                    VideoView = view,
                    CaptionSource = entry.CaptionSource,
                };
                _slots.Add(slot);
                ApplyPlaybackSnapshot(slot, PlaybackSession.Snapshot(playback));
            }
            catch (Exception ex)
            {
                if (session is not null && stateChanged is not null)
                    session.StateChanged -= stateChanged;
                if (playback is not null)
                {
                    _slots.RemoveAll(slot => ReferenceEquals(slot.Playback, playback));
                    PlaybackSession.Unregister(playback);
                }
                if (view is not null)
                    _overlay.Children.Remove(view);
                session?.Dispose();
                LastFailure = new MediaPlaybackFailure(
                    MediaPlaybackFailureKind.EngineError,
                    "The Avalonia media adapter could not start the media source.",
                    ex);
            }
        }

        RefreshPlaybackTimer();
    }

    public bool TryHandleClick(
        Slide slide,
        double slideDipW,
        double slideDipH,
        double canvasW,
        double canvasH,
        double canvasX,
        double canvasY,
        Func<uint, SlideShowPointerState>? visibility = null)
    {
        LastClick = _interaction.PlanClick(
            slide,
            slideDipW,
            slideDipH,
            canvasW,
            canvasH,
            canvasX,
            canvasY,
            visibility);
        if (!LastClick.IsHandled)
            return false;

        if (PlaybackSession.TryHandleClick(LastClick.Media!.ShapeId, out var snapshot) &&
            snapshot is not null)
            ApplyPlaybackSnapshot(snapshot);
        return true;
    }

    public bool TrySeek(uint shapeId, TimeSpan position) => _playback.TrySeek(shapeId, position);

    /// <summary>Seeks an active media session to a named authored bookmark.</summary>
    public bool TrySeekToBookmark(uint shapeId, string bookmarkName) => _playback.TrySeekToBookmark(shapeId, bookmarkName);

    private void ResetCaptionDisplayForPlayback(SlideShowMediaPlaybackHandle handle)
    {
        _slots.FirstOrDefault(slot => ReferenceEquals(slot.Playback, handle))?.CaptionDisplay.Reset();
    }

    public bool TrySetVolume(uint shapeId, int volume) =>
        _playback.TrySetVolume(shapeId, volume);

    public bool PlayTransitionSound(TransitionSound sound)
    {
        ArgumentNullException.ThrowIfNull(sound);
        if (!MediaPlaybackSourceFactory.TryCreate(
                sound.AudioBytes,
                null,
                sound.ContentType,
                isVideo: false,
                out var source,
                loop: sound.Loop) || !EnsureBackend())
            return false;

        _transitionSoundSession?.Dispose();
        _transitionSoundSession = _backend!.CreateSession();
        _transitionSoundSession.Failed += OnSessionFailed;
        _transitionSoundSession.Open(source!);
        _transitionSoundSession.Play();
        return true;
    }

    public void Teardown()
    {
        TeardownPlayback();
        _active = Array.Empty<SlideShowMediaShapePlan>();
        LastClick = SlideShowMediaClickPlan.NotMedia;
        Availability = null;
        LastFailure = null;
    }

    private bool EnsureBackend()
    {
        if (_backend is not null)
            return true;

        if (!_backendFactory.TryCreate(out _backend, out var failure))
        {
            LastFailure = failure;
            Availability = new MediaPlaybackBackendAvailability(
                false,
                new MediaPlaybackCapabilities(
                    false, false, false, false, false, "LibVLC", failure?.Message),
                failure?.Message);
            return false;
        }

        Availability = new MediaPlaybackBackendAvailability(true, _backend!.Capabilities);
        return true;
    }

    private VideoView CreateVideoView(
        LibVlcMediaPlaybackSession session,
        Free.Shared.Drawing.LayoutRect bounds)
    {
        var view = new VideoView
        {
            MediaPlayer = session.NativePlayer,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Width = Math.Max(1, bounds.Width),
            Height = Math.Max(1, bounds.Height),
        };
        Canvas.SetLeft(view, bounds.X);
        Canvas.SetTop(view, bounds.Y);
        _overlay.Children.Add(view);
        return view;
    }

    private (Border Host, TextBlock Text) CreateCaptionView(LayoutRect bounds)
    {
        var text = new TextBlock
        {
            Foreground = Brushes.White,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 4),
        };
        var host = new Border
        {
            Background = Brushes.Black,
            Opacity = 0.82,
            Child = text,
            IsVisible = true,
            IsHitTestVisible = false,
            ZIndex = 10,
        };
        ApplyCaptionPlacement(
            host,
            text,
            PresentationMediaTranscriptPlanner.PlanOverlayPlacement(
                new PresentationMediaOverlayPlacementRequest(
                    bounds,
                    _interaction.CanvasWidth,
                    _interaction.CanvasHeight,
                    UseFullScreen: false)));
        _overlay.Children.Add(host);
        return (host, text);
    }

    private static void ApplyCaptionPlacement(
        Border host,
        TextBlock text,
        PresentationMediaOverlayPlacement placement)
    {
        host.Width = placement.CaptionBounds.Width;
        host.Height = placement.CaptionBounds.Height;
        text.Width = placement.CaptionTextWidth ?? double.NaN;
        text.Height = placement.CaptionTextHeight ?? double.NaN;
        text.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        text.RenderTransform = placement.IsCaptionVertical
            ? new RotateTransform(placement.CaptionRotationDegrees)
            : null;
        Canvas.SetLeft(host, placement.CaptionBounds.X);
        Canvas.SetTop(host, placement.CaptionBounds.Y);
    }

    private void UpdateCaptions()
    {
        var occupied = new List<LayoutRect>();
        foreach (var slot in _slots)
        {
            if (slot.CaptionTrack is null)
                continue;

            var projection = SlideShowMediaInteractionPlanner.PlanCaptionProjection(
                slot.CaptionSource?.Slide,
                slot.ShapeId,
                slot.CaptionTrack,
                slot.Playback.Port.Position,
                PlaybackSession.Snapshot(slot.Playback).UseFullScreen,
                _interaction.SlideWidthDip,
                _interaction.SlideHeightDip,
                _interaction.CanvasWidth,
                _interaction.CanvasHeight,
                slot.CaptionDisplay,
                occupied);
            occupied.AddRange(projection.Views.Select(view => view.Placement.CaptionBounds));
            var active = projection.Views.Select(view => view.CueIndex).ToHashSet();
            foreach (var index in slot.CaptionViews.Keys.Where(index => !active.Contains(index)).ToArray())
            {
                _overlay.Children.Remove(slot.CaptionViews[index].Host);
                slot.CaptionViews.Remove(index);
            }
            for (var order = 0; order < projection.Views.Count; order++)
            {
                var view = projection.Views[order];
                if (!slot.CaptionViews.TryGetValue(view.CueIndex, out var controls))
                {
                    controls = CreateCaptionView(view.Placement.MediaBounds);
                    slot.CaptionViews.Add(view.CueIndex, controls);
                    ApplyCaptionText(controls.Text, view.Cue);
                }
                controls.Host.ZIndex = 10 + order;
                ApplyCaptionPlacement(controls.Host, controls.Text, view.Placement);
            }
        }
    }

    private static void ApplyCaptionText(
        TextBlock text,
        PresentationMediaTranscriptCueDescriptor? cue)
    {
        text.Inlines?.Clear();
        text.TextAlignment = cue is null ? TextAlignment.Center :
            PresentationMediaTranscriptPlanner.ResolveTextAlignment(cue) switch
            {
                PresentationMediaTranscriptCueAlignment.Left => TextAlignment.Left,
                PresentationMediaTranscriptCueAlignment.Right => TextAlignment.Right,
                _ => TextAlignment.Center
            };
        if (cue is null)
        {
            text.Text = string.Empty;
            return;
        }

        if (cue.Spans.Count == 0)
        {
            text.Text = cue.Text;
            return;
        }

        text.Text = null;
        foreach (var span in cue.Spans)
        {
            var run = new global::Avalonia.Controls.Documents.Run
            {
                Text = span.Text,
                FontWeight = span.Bold ? FontWeight.Bold : FontWeight.Normal,
                FontStyle = span.Italic ? FontStyle.Italic : FontStyle.Normal,
                TextDecorations = span.Underline ? new TextDecorationCollection { new TextDecoration { Location = TextDecorationLocation.Underline } } : null,
                Foreground = CaptionBrush(span.ForegroundColorHex, span.Opacity, fallbackToWhite: true),
                Background = CaptionBrush(span.BackgroundColorHex, span.Opacity, fallbackToWhite: false)
            };
            if (!string.IsNullOrWhiteSpace(span.FontFamily))
            {
                run.FontFamily = span.FontFamily;
            }
            if (span.FontSizePx is { } fontSizePx)
            {
                run.FontSize = fontSizePx;
            }
            text.Inlines?.Add(run);
        }
    }

    private static IBrush? CaptionBrush(string? colorHex, double? opacity, bool fallbackToWhite)
    {
        var paint = PresentationCaptionPaintPlanner.Resolve(colorHex, opacity, fallbackToWhite);
        if (paint is not { } value)
            return null;

        return new SolidColorBrush(Color.FromArgb(
            value.Alpha,
            value.Red,
            value.Green,
            value.Blue));
    }

    private void TeardownPlayback()
    {
        PlaybackSession.Teardown();
        foreach (var slot in _slots)
            DisposeSlot(slot);
        _slots.Clear();
        _interaction.Clear();
        _captionTimer.Stop();

        ReleaseBackend();
    }

    private void ReleaseBackend()
    {
        _transitionSoundSession?.Dispose();
        _transitionSoundSession = null;
        _backend?.Dispose();
        _backend = null;
    }

    private void ApplyEnterResult(SlideShowMediaEnterResult result)
    {
        for (var i = _slots.Count - 1; i >= 0; i--)
        {
            var slot = _slots[i];
            if (result.Released.Contains(slot.Playback))
            {
                DisposeSlot(slot);
                _slots.RemoveAt(i);
                continue;
            }
        }
    }

    private void DisposeSlot(MediaSlot slot)
    {
        slot.Session.StateChanged -= slot.StateChanged;
        slot.Session.Failed -= OnSessionFailed;
        slot.Session.Dispose();
        if (slot.VideoView is not null)
            _overlay.Children.Remove(slot.VideoView);
        ClearCaptionViews(slot);
    }

    private void ClearCaptionViews(MediaSlot slot)
    {
        foreach (var view in slot.CaptionViews.Values)
            _overlay.Children.Remove(view.Host);
        slot.CaptionViews.Clear();
        slot.CaptionDisplay.Reset();
    }

    private void OnSessionFailed(object? sender, MediaPlaybackFailure failure) => LastFailure = failure;

    private void RefreshPlaybackTimer()
    {
        _captionTimer.IsEnabled = SlideShowMediaInteractionPlanner.ShouldRunPeriodicUpdates(
            _slots.Select(slot => new SlideShowMediaActiveSlotMonitorPlan(
                slot.CaptionTrack,
                slot.Playback)),
            PlaybackSession);
        UpdateCaptions();
    }

    private void EnforcePlaybackState() => _playback.EnforcePlaybackState();

    private void ApplyPlaybackSnapshot(SlideShowMediaPlaybackSnapshot snapshot)
    {
        var slot = _slots.FirstOrDefault(candidate => ReferenceEquals(candidate.Playback, snapshot.Handle));
        if (slot is not null)
            ApplyPlaybackSnapshot(slot, snapshot);
    }

    private void ApplyPlaybackSnapshot(MediaSlot slot, SlideShowMediaPlaybackSnapshot snapshot)
    {
        if (slot.VideoView is null)
            return;

        var projection = SlideShowMediaInteractionPlanner.PlanPlaybackProjection(
            slot.AuthoredBounds,
            slot.CaptionTrack,
            slot.Playback.Port.Position,
            _interaction.CanvasWidth,
            _interaction.CanvasHeight,
            snapshot);
        ApplyVideoViewBounds(
            slot.VideoView,
            projection.Placement.MediaBounds);
        slot.VideoView.IsVisible = projection.ShowVisual;
    }

    private static void ApplyVideoViewBounds(VideoView view, LayoutRect bounds)
    {
        view.Width = Math.Max(1, bounds.Width);
        view.Height = Math.Max(1, bounds.Height);
        Canvas.SetLeft(view, bounds.X);
        Canvas.SetTop(view, bounds.Y);
    }

    private sealed class AvaloniaMediaPlaybackPort : IMediaPlaybackPort
    {
        private readonly IMediaPlaybackSession _session;

        public AvaloniaMediaPlaybackPort(IMediaPlaybackSession session) => _session = session;

        public bool IsPlaying => _session.State == MediaPlaybackState.Playing;
        public bool IsSeekQueued => _session.IsSeekQueued;
        public TimeSpan Position => _session.Position;
        public TimeSpan Duration => _session.Duration;
        public int VolumePercent { set => _session.Volume = value; }
        public void Play() => _session.Play();
        public void Pause() => _session.Pause();
        public void Stop() => _session.Stop();
        public bool Seek(TimeSpan position) => _session.Seek(position);
    }
}
