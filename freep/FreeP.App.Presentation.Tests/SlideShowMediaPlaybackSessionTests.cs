using FreeP.App.Compositor;

namespace FreeP.App.Compositor.Tests;

public sealed class SlideShowMediaPlaybackSessionTests
{
    [Fact]
    public void QueuedCompletionAfterNavigation_DoesNotReadReleasedPlayerOrAffectReplacement()
    {
        var session = new SlideShowMediaPlaybackSession();
        session.EnterSlide(new SlideShowMediaEntry(0));
        var oldPort = new FakePlaybackPort();
        var old = session.Register(7, new MediaInfo { Loop = true }, oldPort);
        session.EnterSlide(new SlideShowMediaEntry(1, true)).Released.Should().Equal(old);
        oldPort.Disposed = true;
        var replacementPort = new FakePlaybackPort();
        var replacement = session.Register(7, new MediaInfo { Loop = true }, replacementPort);

        session.TryHandleEnded(old, old.Generation, requireEndPosition: true, out var stale).Should().BeFalse();
        stale.Should().BeNull();
        replacementPort.PlayCount.Should().Be(0);
        session.TryHandleEnded(replacement, replacement.Generation, requireEndPosition: false,
            out var current).Should().BeTrue();
        current!.Handle.Should().BeSameAs(replacement);
        current.EndAction.Should().Be(SlideShowMediaEndAction.Loop);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QueuedCompletionAfterSeekOrRestart_DoesNotChangeNewPlayback(bool restart)
    {
        var session = new SlideShowMediaPlaybackSession();
        var port = new FakePlaybackPort();
        var handle = session.Register(1, new MediaInfo { Loop = true }, port);
        var generation = handle.Generation;
        if (restart)
        {
            session.TryHandleClick(1, out _).Should().BeTrue();
        }
        else
        {
            session.TrySeek(1, TimeSpan.FromSeconds(4), out _).Should().BeTrue();
        }
        var seeks = port.SeekCount;
        var plays = port.PlayCount;

        session.TryHandleEnded(handle, generation, requireEndPosition: false, out var stale).Should().BeFalse();
        stale.Should().BeNull();
        port.SeekCount.Should().Be(seeks);
        port.PlayCount.Should().Be(plays);
    }

    [Fact]
    public void LateNativeCompletionBeforeEnd_IsRejectedEvenWithCurrentGeneration()
    {
        var session = new SlideShowMediaPlaybackSession();
        var port = new FakePlaybackPort();
        var handle = session.Register(1, new MediaInfo { Loop = true }, port);
        session.TrySeek(1, TimeSpan.FromSeconds(4), out _).Should().BeTrue();
        session.TryHandleEnded(handle, handle.Generation, requireEndPosition: true, out _).Should().BeFalse();
        port.Position = port.Duration;
        session.TryHandleEnded(handle, handle.Generation, requireEndPosition: true, out _).Should().BeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void CustomShowAudio_UsesRouteOccurrencesForStopBoundary(int stopAfter)
    {
        var presentation = Presentation.CreateEmpty();
        for (var i = 0; i < 3; i++)
            presentation.Slides.Add(new Slide { Title = $"Slide {i + 1}" });

        var route = SlideShowCustomShowPlanner.BuildCustomShowRoute(
            presentation, new SlideShowCustomSlideSequence("Review", new[]
            {
                presentation.Slides[2].Id, presentation.Slides[0].Id,
                presentation.Slides[2].Id, presentation.Slides[1].Id
            }));
        route.SourceSlideIndices.Should().Equal(2, 0, 2, 1);
        var now = DateTimeOffset.UtcNow;
        var show = new SlideShowSessionController(presentation, route, now,
            new SlideShowDeterministicRecordingCaptureBackend("focused test"));
        var playback = new SlideShowMediaPlaybackSession();
        var callbacks = new SlideShowHostExecutionCallbacks(
            () => { }, _ => { }, _ => { }, _ => playback.EnterSlide(show.MediaEntry));
        playback.EnterSlide(show.MediaEntry);
        var port = new FakePlaybackPort();
        var audio = playback.Register(1, new MediaInfo
        {
            IsVideo = false, StopAfterSlides = stopAfter,
            PlaybackStartMode = MediaPlaybackStartMode.Automatically
        }, port);

        show.ExecuteHostCommand(show.PlanAdvance(), now, callbacks);
        show.CurrentPresentationSlideIndex.Should().Be(0);
        playback.Active.Contains(audio).Should().Be(stopAfter == 2);
        show.ExecuteHostCommand(show.PlanAdvance(), now, callbacks);
        show.CurrentPresentationSlideIndex.Should().Be(2);
        playback.Active.Should().NotContain(audio);
        port.StopCount.Should().Be(1);

        var repeatedPort = new FakePlaybackPort();
        playback.Register(1, new MediaInfo { StopAfterSlides = 3 }, repeatedPort);
        playback.EnterSlide(show.MediaEntry).IsRedisplay.Should().BeTrue();
        show.ExecuteHostCommand(show.PlanBack(), now, callbacks);
        repeatedPort.StopCount.Should().Be(1);
        playback.Teardown();
        var restarted = new SlideShowSessionController(presentation, route, now,
            new SlideShowDeterministicRecordingCaptureBackend("focused test"));
        playback.EnterSlide(restarted.MediaEntry).IsContiguous.Should().BeFalse();
        playback.Active.Should().BeEmpty();
    }

    [Fact]
    public void StartTrimBeyondDuration_BoundsRegistrationAndSeekingToKnownDuration()
    {
        var session = new SlideShowMediaPlaybackSession();
        var port = new FakePlaybackPort { Duration = TimeSpan.FromSeconds(5) };
        var media = new MediaInfo { TrimStartMilliseconds = 9000 };

        var window = SlideShowMediaInteractionPlanner.ResolveTrimWindow(media, port.Duration);
        window.Start.Should().Be(port.Duration);
        window.End.Should().Be(port.Duration);
        session.Register(1, media, port);
        port.LastSeek.Should().Be(port.Duration);
        session.TrySeek(1, TimeSpan.Zero, out _).Should().BeTrue();
        port.LastSeek.Should().Be(port.Duration);
    }

    [Fact]
    public void RepeatedShapeId_ControlsCurrentOccurrenceAndSnapshotsKeepExactHandle()
    {
        var session = new SlideShowMediaPlaybackSession();
        var media = new MediaInfo { StopAfterSlides = 3, PlaybackStartMode = MediaPlaybackStartMode.Automatically };
        var firstPort = new FakePlaybackPort();
        var secondPort = new FakePlaybackPort();
        session.EnterSlide(new SlideShowMediaEntry(0));
        var first = session.Register(42, media, firstPort);
        session.EnterSlide(new SlideShowMediaEntry(1, true)).Retained.Should().Equal(first);
        session.TryHandleClick(42, out _).Should().BeFalse("the old occurrence has no current control");
        var second = session.Register(42, media, secondPort);

        session.TryHandleClick(42, out var clicked).Should().BeTrue();
        clicked!.Handle.Should().BeSameAs(second);
        firstPort.IsPlaying.Should().BeTrue();
        secondPort.IsPlaying.Should().BeFalse();
        session.TrySeek(42, TimeSpan.FromSeconds(4), out var seek).Should().BeTrue();
        seek!.Handle.Should().BeSameAs(second);
        firstPort.Position.Should().Be(TimeSpan.Zero);
        session.TrySetVolume(42, 25, out var volume).Should().BeTrue();
        volume!.Handle.Should().BeSameAs(second);
        firstPort.VolumePercent.Should().Be(80);
        secondPort.VolumePercent.Should().Be(25);
        session.Snapshot(first).Handle.Should().BeSameAs(first);
        session.HandleEnded(first).Handle.Should().BeSameAs(first);
        session.Teardown().Should().Equal(first, second);
    }

    [Fact]
    public void Register_AppliesTrimFadeVolumeAndAutoplayState()
    {
        var session = new SlideShowMediaPlaybackSession();
        var port = new FakePlaybackPort
        {
            Duration = TimeSpan.FromSeconds(10),
        };
        var media = new MediaInfo
        {
            IsVideo = true,
            PlaybackStartMode = MediaPlaybackStartMode.Automatically,
            PlayFullScreen = true,
            VolumePercent = 80,
            TrimStartMilliseconds = 1000,
            FadeInMilliseconds = 2000,
        };

        var handle = session.Register(42, media, port);
        var snapshot = session.Snapshot(handle);

        port.LastSeek.Should().Be(TimeSpan.FromSeconds(1));
        port.PlayCount.Should().Be(1);
        port.VolumePercent.Should().Be(0);
        snapshot.IsPlaying.Should().BeTrue();
        snapshot.ShowVisual.Should().BeTrue();
        snapshot.UseFullScreen.Should().BeTrue();
        snapshot.BaseVolumePercent.Should().Be(80);
        session.RequiresPeriodicUpdate(handle).Should().BeTrue();
    }

    [Fact]
    public void ClickSeekBookmarkAndVolume_UseOneSharedStateMachine()
    {
        var session = new SlideShowMediaPlaybackSession();
        var port = new FakePlaybackPort { Duration = TimeSpan.FromSeconds(10) };
        var media = new MediaInfo
        {
            IsVideo = true,
            ShowWhenStopped = true,
            TrimStartMilliseconds = 1000,
            TrimEndMilliseconds = 2000,
            VolumePercent = 70,
            Bookmarks = { new MediaBookmarkInfo { Name = "Cue", TimeMilliseconds = 4000 } },
        };
        session.Register(7, media, port);

        session.TryHandleClick(7, out var playing).Should().BeTrue();
        playing!.IsPlaying.Should().BeTrue();
        session.TryHandleClick(7, out var paused).Should().BeTrue();
        paused!.IsPlaying.Should().BeFalse();
        paused.ShowVisual.Should().BeTrue();

        session.TrySeek(7, TimeSpan.Zero, out _).Should().BeTrue();
        port.LastSeek.Should().Be(TimeSpan.FromSeconds(1));
        session.TrySeek(7, TimeSpan.FromSeconds(20), out _).Should().BeTrue();
        port.LastSeek.Should().Be(TimeSpan.FromSeconds(8));
        session.TrySeekToBookmark(7, " cue ", out _).Should().BeTrue();
        port.LastSeek.Should().Be(TimeSpan.FromSeconds(4));
        session.TrySeekToBookmark(7, "missing", out _).Should().BeFalse();

        session.TrySetVolume(7, 150, out var volume).Should().BeTrue();
        volume!.BaseVolumePercent.Should().Be(100);
        port.VolumePercent.Should().Be(100);
        session.TrySeek(999, TimeSpan.Zero, out _).Should().BeFalse();
        session.TrySetVolume(999, 50, out _).Should().BeFalse();
    }

    [Fact]
    public void PauseAndResume_PreserveFullScreenVideoUntilPlaybackEnds()
    {
        var session = new SlideShowMediaPlaybackSession();
        var port = new FakePlaybackPort { Duration = TimeSpan.FromSeconds(10) };
        var handle = session.Register(7, new MediaInfo
        {
            IsVideo = true,
            PlayFullScreen = true,
            ShowWhenStopped = false,
            PlaybackStartMode = MediaPlaybackStartMode.Automatically,
        }, port);

        session.TryHandleClick(7, out var paused).Should().BeTrue();
        paused!.IsPlaying.Should().BeFalse();
        paused.ShowVisual.Should().BeTrue();
        paused.UseFullScreen.Should().BeTrue();
        session.Snapshot(handle).UseFullScreen.Should().BeTrue();

        session.TryHandleClick(7, out var resumed).Should().BeTrue();
        resumed!.IsPlaying.Should().BeTrue();
        resumed.UseFullScreen.Should().BeTrue();

        var ended = session.HandleEnded(handle);
        ended.ShowVisual.Should().BeFalse();
        ended.UseFullScreen.Should().BeFalse();
    }

    [Fact]
    public void EnterSlide_RetainsOnlyContiguousMultiSlideAudio()
    {
        var session = new SlideShowMediaPlaybackSession();
        session.EnterSlide(new SlideShowMediaEntry(0)).IsContiguous.Should().BeFalse();
        var audioPort = new FakePlaybackPort();
        var videoPort = new FakePlaybackPort();
        var audio = session.Register(1, new MediaInfo
        {
            IsVideo = false,
            StopAfterSlides = 3,
        }, audioPort);
        var video = session.Register(2, new MediaInfo
        {
            IsVideo = true,
            StopAfterSlides = 3,
        }, videoPort);

        var next = session.EnterSlide(new SlideShowMediaEntry(1, true));

        next.IsContiguous.Should().BeTrue();
        next.Retained.Should().Equal(audio);
        next.Released.Should().Equal(video);
        audio.RemainingSlides.Should().Be(2);
        videoPort.StopCount.Should().Be(1);

        session.EnterSlide(new SlideShowMediaEntry(2, true)).Retained.Should().Equal(audio);
        var expired = session.EnterSlide(new SlideShowMediaEntry(3, true));
        expired.Released.Should().Equal(audio);
        audioPort.StopCount.Should().Be(1);

        var replacementPort = new FakePlaybackPort();
        session.Register(3, new MediaInfo { IsVideo = false, StopAfterSlides = 5 }, replacementPort);
        var discontinuous = session.EnterSlide(new SlideShowMediaEntry(9, true));
        discontinuous.IsContiguous.Should().BeFalse();
        discontinuous.Released.Should().ContainSingle();
        replacementPort.StopCount.Should().Be(1);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public void NonForwardOrNonAdjacentEntry_ReleasesAudioAndVideo(int index, bool forward)
    {
        var session = new SlideShowMediaPlaybackSession();
        session.EnterSlide(new SlideShowMediaEntry(1));
        var audio = new FakePlaybackPort();
        var video = new FakePlaybackPort();
        session.Register(1, new MediaInfo { StopAfterSlides = 5 }, audio);
        session.Register(2, new MediaInfo { IsVideo = true, StopAfterSlides = 5 }, video);

        var result = session.EnterSlide(new SlideShowMediaEntry(index, forward));

        result.IsContiguous.Should().BeFalse();
        result.Released.Should().HaveCount(2);
        audio.StopCount.Should().Be(1);
        video.StopCount.Should().Be(1);
        session.Teardown().Should().BeEmpty();
    }

    [Fact]
    public void Redisplay_DoesNotSpendBudgetOrReleaseVideo()
    {
        var session = new SlideShowMediaPlaybackSession();
        var entry = new SlideShowMediaEntry(0);
        session.EnterSlide(entry);
        var audio = session.Register(1, new MediaInfo { StopAfterSlides = 2 }, new FakePlaybackPort());
        var video = session.Register(2, new MediaInfo { IsVideo = true }, new FakePlaybackPort());

        session.EnterSlide(entry).IsRedisplay.Should().BeTrue();
        audio.RemainingSlides.Should().Be(2);
        var next = session.EnterSlide(new SlideShowMediaEntry(1, true));
        next.Retained.Should().Equal(audio);
        next.Released.Should().Equal(video);
        audio.RemainingSlides.Should().Be(1);
        session.Teardown().Should().Equal(audio);
    }

    [Theory]
    [InlineData(true, false, SlideShowMediaEndAction.Loop)]
    [InlineData(false, true, SlideShowMediaEndAction.Rewind)]
    [InlineData(false, false, SlideShowMediaEndAction.Stop)]
    public void HandleEnded_AppliesAuthoredEndAction(
        bool loop,
        bool rewind,
        SlideShowMediaEndAction expected)
    {
        var session = new SlideShowMediaPlaybackSession();
        var port = new FakePlaybackPort
        {
            Duration = TimeSpan.FromSeconds(10),
        };
        var handle = session.Register(8, new MediaInfo
        {
            IsVideo = true,
            Loop = loop,
            RewindAfterPlaying = rewind,
            TrimStartMilliseconds = 1000,
        }, port);
        port.Position = port.Duration;
        port.IsPlaying = true;

        var snapshot = session.HandleEnded(handle);

        snapshot.EndAction.Should().Be(expected);
        if (expected == SlideShowMediaEndAction.Loop)
        {
            port.PlayCount.Should().Be(1);
            snapshot.IsPlaying.Should().BeTrue();
        }
        else
        {
            port.PauseCount.Should().Be(1);
            snapshot.IsPlaying.Should().BeFalse();
        }
        if (expected == SlideShowMediaEndAction.Rewind)
            port.LastSeek.Should().Be(TimeSpan.FromSeconds(1));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 3000)]
    [InlineData(1000, 3000)]
    public void LoopEnd_ExplicitlySeeksToTrimStartEvenWhenNativePositionIsInsideWindow(
        int trimStart, int reportedPosition)
    {
        var session = new SlideShowMediaPlaybackSession();
        var port = new FakePlaybackPort { Duration = TimeSpan.FromSeconds(10) };
        var handle = session.Register(1, new MediaInfo
        {
            Loop = true,
            TrimStartMilliseconds = trimStart,
            FadeInMilliseconds = 2000,
        }, port);
        var previousSeekCount = port.SeekCount;
        port.Position = TimeSpan.FromMilliseconds(reportedPosition);

        var snapshot = session.HandleEnded(handle);

        port.SeekCount.Should().Be(previousSeekCount + 1);
        port.LastSeek.Should().Be(TimeSpan.FromMilliseconds(trimStart));
        port.VolumePercent.Should().Be(0);
        port.PlayCount.Should().Be(1);
        snapshot.EndAction.Should().Be(SlideShowMediaEndAction.Loop);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EndSeekRejected_PausesInsteadOfReplaying(bool loop)
    {
        var session = new SlideShowMediaPlaybackSession();
        var port = new FakePlaybackPort { Duration = TimeSpan.FromSeconds(10) };
        var handle = session.Register(1, new MediaInfo
        {
            Loop = loop,
            RewindAfterPlaying = !loop,
            TrimStartMilliseconds = 1000,
        }, port);
        port.Position = port.Duration;
        port.IsPlaying = true;
        port.RejectSeek = true;

        var snapshot = session.HandleEnded(handle);

        snapshot.EndAction.Should().Be(SlideShowMediaEndAction.Stop);
        port.PlayCount.Should().Be(0);
        port.PauseCount.Should().Be(1);
        snapshot.IsPlaying.Should().BeFalse();
    }

    [Fact]
    public void LoopSeekAcceptedBeforeNativePositionChanges_AppliesFadeAtTarget()
    {
        var session = new SlideShowMediaPlaybackSession();
        var port = new FakePlaybackPort { Duration = TimeSpan.FromSeconds(10) };
        var handle = session.Register(1, new MediaInfo
        {
            Loop = true,
            TrimStartMilliseconds = 1000,
            FadeInMilliseconds = 2000,
        }, port);
        port.Position = port.Duration;
        port.DelaySeek = true;

        session.HandleEnded(handle).EndAction.Should().Be(SlideShowMediaEndAction.Loop);

        port.Position.Should().Be(port.Duration);
        port.VolumePercent.Should().Be(0);
        port.PlayCount.Should().Be(1);
    }

    [Fact]
    public void RepeatedEnforcement_WaitsForLoopSeekBeforeCheckingEndOrFade()
    {
        var clock = new ManualClock();
        var session = new SlideShowMediaPlaybackSession(clock);
        var port = new FakePlaybackPort { Duration = TimeSpan.FromSeconds(10) };
        session.Register(1, new MediaInfo
        {
            Loop = true,
            TrimStartMilliseconds = 1000,
            TrimEndMilliseconds = 2000,
            FadeInMilliseconds = 2000,
            PlaybackStartMode = MediaPlaybackStartMode.Automatically,
        }, port);
        port.Position = TimeSpan.FromSeconds(8);
        port.DelaySeek = true;

        session.EnforcePlaybackState().Should().ContainSingle();
        var seeks = port.SeekCount;
        var plays = port.PlayCount;
        for (var i = 0; i < 3; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            session.EnforcePlaybackState().Should().BeEmpty();
            port.VolumePercent.Should().Be(0);
        }
        port.SeekCount.Should().Be(seeks);
        port.PlayCount.Should().Be(plays);

        port.Position = TimeSpan.FromMilliseconds(1100);
        session.EnforcePlaybackState().Should().BeEmpty();
        port.VolumePercent.Should().BeGreaterThan(0);
        port.Position = TimeSpan.FromSeconds(8);
        session.EnforcePlaybackState().Should().ContainSingle();
        port.SeekCount.Should().Be(seeks + 1);
    }

    [Fact]
    public void UnobservedTrimSeek_TimesOutAndPausesWithoutRepeatedRestart()
    {
        var clock = new ManualClock();
        var session = new SlideShowMediaPlaybackSession(clock);
        var port = new FakePlaybackPort { Duration = TimeSpan.FromSeconds(10) };
        session.Register(1, new MediaInfo
        {
            Loop = true,
            TrimEndMilliseconds = 2000,
            PlaybackStartMode = MediaPlaybackStartMode.Automatically,
        }, port);
        port.Position = TimeSpan.FromSeconds(8);
        port.DelaySeek = true;
        session.EnforcePlaybackState();
        var seeks = port.SeekCount;
        clock.Advance(TimeSpan.FromSeconds(3));
        session.EnforcePlaybackState().Should().ContainSingle().Which.EndAction.Should().Be(SlideShowMediaEndAction.Stop);
        port.IsPlaying.Should().BeFalse();
        port.SeekCount.Should().Be(seeks);
    }

    [Fact]
    public void StalePositionNearTarget_DoesNotBecomeCompletionAsTimePasses()
    {
        var clock = new ManualClock();
        var session = new SlideShowMediaPlaybackSession(clock);
        var port = new FakePlaybackPort { Duration = TimeSpan.FromSeconds(3) };
        var handle = session.Register(1, new MediaInfo
        {
            Loop = true,
            TrimStartMilliseconds = 1000,
            TrimEndMilliseconds = 1000,
            PlaybackStartMode = MediaPlaybackStartMode.Automatically,
        }, port);
        port.Position = TimeSpan.FromSeconds(2);
        port.DelaySeek = true;
        session.EnforcePlaybackState().Should().ContainSingle();
        var seeks = port.SeekCount;

        clock.Advance(TimeSpan.FromSeconds(1));
        session.EnforcePlaybackState().Should().BeEmpty();
        session.HandleEnded(handle).EndAction.Should().BeNull();
        clock.Advance(TimeSpan.FromSeconds(2));
        session.HandleEnded(handle).EndAction.Should().Be(SlideShowMediaEndAction.Stop);
        port.IsPlaying.Should().BeFalse();
        port.SeekCount.Should().Be(seeks);
        session.Synchronize(handle, out _).Should().BeFalse();
        port.SeekCount.Should().Be(seeks);
    }

    [Fact]
    public void SynchronizeAfterPendingSeekTimeout_PausesAndNeverSeeksStalePosition()
    {
        var clock = new ManualClock();
        var session = new SlideShowMediaPlaybackSession(clock);
        var port = new FakePlaybackPort { Duration = TimeSpan.FromSeconds(10) };
        var handle = session.Register(1, new MediaInfo
        {
            Loop = true,
            TrimEndMilliseconds = 2000,
            PlaybackStartMode = MediaPlaybackStartMode.Automatically,
        }, port);
        port.Position = TimeSpan.FromSeconds(8);
        port.DelaySeek = true;
        session.EnforcePlaybackState();
        var seeks = port.SeekCount;
        clock.Advance(TimeSpan.FromSeconds(3));

        session.Synchronize(handle, out var snapshot).Should().BeFalse();
        snapshot!.EndAction.Should().Be(SlideShowMediaEndAction.Stop);
        port.IsPlaying.Should().BeFalse();
        session.Synchronize(handle, out _).Should().BeFalse();
        port.SeekCount.Should().Be(seeks);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PendingSeekWhileNotPlaying_TimesOutWithoutRestart(bool rewind)
    {
        var clock = new ManualClock();
        var session = new SlideShowMediaPlaybackSession(clock);
        var port = new FakePlaybackPort { Duration = TimeSpan.FromSeconds(10) };
        var media = new MediaInfo
        {
            TrimStartMilliseconds = 1000,
            RewindAfterPlaying = rewind,
        };
        if (!rewind)
        {
            port.DelaySeek = true;
            port.DeferPlay = true;
        }
        var handle = session.Register(1, media, port);
        if (rewind)
        {
            port.Position = port.Duration;
            port.DelaySeek = true;
            session.HandleEnded(handle).EndAction.Should().Be(SlideShowMediaEndAction.Rewind);
        }
        else
        {
            session.TryHandleClick(1, out _).Should().BeTrue();
        }

        port.IsPlaying.Should().BeFalse();
        session.RequiresPeriodicUpdate(handle).Should().BeTrue();
        var seeks = port.SeekCount;
        var pauses = port.PauseCount;
        session.EnforcePlaybackState().Should().BeEmpty();
        clock.Advance(TimeSpan.FromSeconds(3));
        session.EnforcePlaybackState().Should().ContainSingle()
            .Which.EndAction.Should().Be(SlideShowMediaEndAction.Stop);
        port.PauseCount.Should().Be(pauses + 1);
        port.SeekCount.Should().Be(seeks);
        session.Synchronize(handle, out _).Should().BeFalse();
        session.EnforcePlaybackState().Should().BeEmpty();
    }

    [Fact]
    public void SeekBeforePlay_WithTrim_PreservesTargetUntilNativePositionUpdates()
    {
        var session = new SlideShowMediaPlaybackSession(new ManualClock());
        var port = new FakePlaybackPort { QueueSeek = true, DelaySeek = true };
        var handle = session.Register(1, new MediaInfo { TrimStartMilliseconds = 1000 }, port);

        session.TrySeek(1, TimeSpan.FromSeconds(4), out _).Should().BeTrue();
        port.IsSeekQueued = false; // Native submission precedes the position update.
        var seeks = port.SeekCount;
        session.TryHandleClick(1, out _).Should().BeTrue();
        port.SeekCount.Should().Be(seeks);
        port.LastSeek.Should().Be(TimeSpan.FromSeconds(4));
        session.EnforcePlaybackState().Should().BeEmpty();
        port.SeekCount.Should().Be(seeks);

        port.Position = TimeSpan.FromSeconds(4);
        session.Synchronize(handle, out _).Should().BeTrue();
        port.SeekCount.Should().Be(seeks);
    }

    [Fact]
    public void QueuedPositionIsNotCompletion_ObserveAfterSubmission()
    {
        var clock = new ManualClock();
        var session = new SlideShowMediaPlaybackSession(clock);
        var port = new FakePlaybackPort { QueueSeek = true };
        var handle = session.Register(1, new MediaInfo
        {
            TrimStartMilliseconds = 1000,
            FadeInMilliseconds = 2000,
        }, port);
        port.Position.Should().Be(TimeSpan.FromSeconds(1)); // UI-facing queued position
        session.RequiresPeriodicUpdate(handle).Should().BeTrue();
        var seeks = port.SeekCount;

        clock.Advance(TimeSpan.FromSeconds(3));
        session.EnforcePlaybackState().Should().BeEmpty();
        port.IsSeekQueued = false;
        session.EnforcePlaybackState().Should().BeEmpty();
        session.Synchronize(handle, out _).Should().BeTrue();
        port.SeekCount.Should().Be(seeks + 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DelayedPlay_UserSeekDeadlineStartsAfterSubmission(bool completes)
    {
        var clock = new ManualClock();
        var session = new SlideShowMediaPlaybackSession(clock);
        var port = new FakePlaybackPort { QueueSeek = true, DelaySeek = true, DeferPlay = true };
        var handle = session.Register(1, new MediaInfo { TrimStartMilliseconds = 1000 }, port);
        session.TrySeek(1, TimeSpan.FromSeconds(4), out _).Should().BeTrue();
        clock.Advance(TimeSpan.FromSeconds(10));
        session.EnforcePlaybackState().Should().BeEmpty();
        session.TryHandleClick(1, out _).Should().BeTrue();
        var seeks = port.SeekCount;
        port.IsSeekQueued = false;
        session.Synchronize(handle, out _).Should().BeTrue();
        clock.Advance(TimeSpan.FromSeconds(3));
        if (completes)
        {
            port.Position = TimeSpan.FromSeconds(4);
            session.Synchronize(handle, out _).Should().BeTrue();
        }
        else
        {
            session.Synchronize(handle, out var snapshot).Should().BeFalse();
            snapshot!.EndAction.Should().Be(SlideShowMediaEndAction.Stop);
        }
        port.SeekCount.Should().Be(seeks);
    }

    [Fact]
    public void Unregister_ReleasesOnlyTheSpecifiedHandleOnce()
    {
        var session = new SlideShowMediaPlaybackSession();
        var firstPort = new FakePlaybackPort();
        var secondPort = new FakePlaybackPort();
        var first = session.Register(1, new MediaInfo(), firstPort);
        var second = session.Register(2, new MediaInfo(), secondPort);

        session.Unregister(first);
        session.Unregister(first);
        session.Active.Should().Equal(second);
        firstPort.StopCount.Should().Be(1);
        secondPort.StopCount.Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RegisterRejectedTrimSeek_DoesNotStartAndReleasesHandle(bool autoplay)
    {
        var session = new SlideShowMediaPlaybackSession();
        var port = new FakePlaybackPort { RejectSeek = true };
        var media = new MediaInfo
        {
            TrimStartMilliseconds = 1000,
            PlaybackStartMode = autoplay ? MediaPlaybackStartMode.Automatically : MediaPlaybackStartMode.InClickSequence,
        };
        var register = () => session.Register(1, media, port);
        register.Should().Throw<InvalidOperationException>();
        session.Active.Should().BeEmpty();
        port.PlayCount.Should().Be(0);
        port.StopCount.Should().Be(1);
    }

    [Fact]
    public void EnforcePlaybackState_StopsAtTrimEndAndTeardownIsIdempotent()
    {
        var session = new SlideShowMediaPlaybackSession();
        session.EnterSlide(new SlideShowMediaEntry(0));
        var port = new FakePlaybackPort
        {
            Duration = TimeSpan.FromSeconds(10),
        };
        session.Register(9, new MediaInfo
        {
            IsVideo = true,
            TrimEndMilliseconds = 5000,
        }, port);
        port.Position = TimeSpan.FromSeconds(6);
        port.IsPlaying = true;

        var updates = session.EnforcePlaybackState();

        updates.Should().ContainSingle().Which.EndAction.Should().Be(SlideShowMediaEndAction.Stop);
        port.PauseCount.Should().Be(1);
        session.Teardown().Should().ContainSingle();
        port.StopCount.Should().Be(1);
        session.Teardown().Should().BeEmpty();
        port.StopCount.Should().Be(1);
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan duration) => _ticks += duration.Ticks;
    }

    private sealed class FakePlaybackPort : IMediaPlaybackPort
    {
        private bool _isPlaying;
        public bool Disposed { get; set; }
        public bool IsPlaying
        {
            get => Disposed ? throw new ObjectDisposedException(nameof(FakePlaybackPort)) : _isPlaying;
            set => _isPlaying = value;
        }
        public TimeSpan Position { get; set; }
        public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(1);
        public int VolumePercent { get; set; } = 100;
        public int PlayCount { get; private set; }
        public int PauseCount { get; private set; }
        public int StopCount { get; private set; }
        public int SeekCount { get; private set; }
        public bool RejectSeek { get; set; }
        public bool DelaySeek { get; set; }
        public bool DeferPlay { get; set; }
        public bool QueueSeek { get; set; }
        public bool IsSeekQueued { get; set; }
        public TimeSpan? LastSeek { get; private set; }

        public void Play()
        {
            PlayCount++;
            IsPlaying = !DeferPlay;
        }

        public void Pause()
        {
            PauseCount++;
            IsPlaying = false;
        }

        public void Stop()
        {
            StopCount++;
            IsPlaying = false;
        }

        public bool Seek(TimeSpan position)
        {
            SeekCount++;
            LastSeek = position;
            if (RejectSeek)
                return false;
            IsSeekQueued = QueueSeek;
            if (!DelaySeek)
                Position = position;
            return true;
        }
    }
}
