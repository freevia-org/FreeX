using Avalonia.Controls;
using Free.Shared.Drawing;
using FreeP.App.Avalonia;
using FreeP.App.Media;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Avalonia.Tests;

public sealed class AvaloniaMediaPlaybackAdapterTests
{
    [Fact]
    public void Controller_UnsubscribesPlaybackStateWhenSlotIsReleased()
    {
        var factory = new FakeBackendFactory();
        var controller = new AvaloniaSlideShowMediaController(new Canvas(), factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 41,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                Bytes = [1, 2, 3],
                ContentType = "audio/wav",
                PlaybackStartMode = MediaPlaybackStartMode.Automatically
            }
        });
        controller.EnterSlide(slide, 960, 720, 960, 720);
        var session = factory.Backend.Sessions.Single();
        session.StateSubscriberCount.Should().Be(1);
        controller.Teardown();
        session.StateSubscriberCount.Should().Be(0);
    }

    [Fact]
    public void RepeatedSlide_ControlsTheNewOccurrenceWhileRetainingEarlierAudio()
    {
        var factory = new FakeBackendFactory();
        var controller = new AvaloniaSlideShowMediaController(new Canvas(), factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                StopAfterSlides = 3,
                PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                Bytes = [1, 2, 3],
                ContentType = "audio/wav",
            }
        });
        controller.EnterSlide(slide, 960, 720, 960, 720, presentationSlideIndex: 0);
        controller.EnterSlide(slide, 960, 720, 960, 720, presentationSlideIndex: 1);
        var first = factory.Backend.Sessions[0];
        var second = factory.Backend.Sessions[1];

        controller.TryHandleClick(slide, 960, 720, 960, 720, 480, 360).Should().BeTrue();
        first.PauseCount.Should().Be(0);
        second.PauseCount.Should().Be(1);
        controller.TrySetVolume(42, 25).Should().BeTrue();
        first.Volume.Should().Be(80);
        second.Volume.Should().Be(25);
        controller.Teardown();
    }

    [Fact]
    public void DefaultFactory_ProbesNativeRuntimeWithoutThrowing()
    {
        var availability = new LibVlcMediaPlaybackBackendFactory().Probe();

        availability.Capabilities.BackendName.Should().Be("LibVLC");
        if (availability.IsAvailable)
        {
            availability.Capabilities.Audio.Should().BeTrue();
            availability.Capabilities.Video.Should().BeTrue();
            availability.Capabilities.VideoSurface.Should().BeTrue();
            availability.Capabilities.Seek.Should().BeTrue();
            availability.Capabilities.Volume.Should().BeTrue();
        }
        else
        {
            availability.Capabilities.Audio.Should().BeFalse();
            availability.Capabilities.Video.Should().BeFalse();
            availability.Capabilities.VideoSurface.Should().BeFalse();
            availability.Capabilities.Seek.Should().BeFalse();
            availability.Capabilities.Volume.Should().BeFalse();
            availability.FailureReason.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void Controller_UsesInjectedBackendForMediaAndTransitionSoundLifecycle()
    {
        var factory = new FakeBackendFactory();
        var overlay = new Canvas();
        var controller = new AvaloniaSlideShowMediaController(overlay, factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = false,
                PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                Loop = true,
                Bytes = new byte[] { 1, 2, 3 },
                ContentType = "audio/wav",
            },
        });

        controller.EnterSlide(slide, 960, 720, 960, 720);
        overlay.Width.Should().Be(960);
        overlay.Height.Should().Be(720);
        controller.SetCanvasBounds(1280, 720);
        overlay.Width.Should().Be(1280);
        overlay.Height.Should().Be(720);

        var mediaSession = factory.Backend.Sessions[0];
        mediaSession.OpenCount.Should().Be(1);
        mediaSession.PlayCount.Should().Be(1);
        mediaSession.LastSource!.Loop.Should().BeFalse(
            "the portable slideshow session owns authored media looping");
        controller.Availability!.IsAvailable.Should().BeTrue();

        controller.TryHandleClick(slide, 960, 720, 960, 720, 480, 360).Should().BeTrue();
        mediaSession.PauseCount.Should().Be(1);
        controller.TryHandleClick(slide, 960, 720, 960, 720, 480, 360).Should().BeTrue();
        mediaSession.PlayCount.Should().Be(2);
        controller.TrySeek(42, TimeSpan.FromSeconds(3)).Should().BeTrue();
        controller.TrySeek(42, TimeSpan.FromSeconds(-1)).Should().BeFalse();
        controller.TrySetVolume(42, 35).Should().BeTrue();
        mediaSession.LastSeek.Should().Be(TimeSpan.FromSeconds(3));
        mediaSession.Volume.Should().Be(35);

        controller.PlayTransitionSound(new TransitionSound
        {
            AudioBytes = new byte[] { 4, 5, 6 },
            ContentType = "audio/wav",
            Loop = true,
        }).Should().BeTrue();
        factory.Backend.Sessions.Should().HaveCount(2);
        factory.Backend.Sessions[1].PlayCount.Should().Be(1);
        factory.Backend.Sessions[1].LastSource!.Loop.Should().BeTrue();

        controller.Teardown();
        mediaSession.Disposed.Should().BeTrue();
        factory.Backend.Sessions[1].Disposed.Should().BeTrue();
        factory.Backend.Disposed.Should().BeTrue();
        overlay.Children.Should().BeEmpty();
        controller.Active.Should().BeEmpty();
    }

    [Fact]
    public void Controller_AppliesTrimWindowOnStartAndSeek()
    {
        var factory = new FakeBackendFactory();
        var controller = new AvaloniaSlideShowMediaController(new Canvas(), factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 43,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = false,
                PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                TrimStartMilliseconds = 1250,
                TrimEndMilliseconds = 2750,
                Bytes = [1, 2, 3],
                ContentType = "audio/wav",
            },
        });

        controller.EnterSlide(slide, 960, 720, 960, 720);

        var session = factory.Backend.Sessions.Single();
        session.LastSeek.Should().Be(TimeSpan.FromMilliseconds(1250));
        controller.TrySeek(43, TimeSpan.Zero).Should().BeTrue();
        session.LastSeek.Should().Be(TimeSpan.FromMilliseconds(1250));
        controller.TrySeek(43, TimeSpan.FromSeconds(70)).Should().BeTrue();
        session.LastSeek.Should().Be(TimeSpan.FromSeconds(57.25));
    }

    [Fact]
    public void Controller_AppliesFadeEnvelopeToStartAndSeekVolume()
    {
        var factory = new FakeBackendFactory();
        var controller = new AvaloniaSlideShowMediaController(new Canvas(), factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 44,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = false,
                PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                VolumePercent = 80,
                FadeInMilliseconds = 4000,
                FadeOutMilliseconds = 3000,
                Bytes = [1, 2, 3],
                ContentType = "audio/wav",
            },
        });

        controller.EnterSlide(slide, 960, 720, 960, 720);

        var session = factory.Backend.Sessions.Single();
        session.Volume.Should().Be(0);
        controller.TrySeek(44, TimeSpan.FromSeconds(2)).Should().BeTrue();
        session.Volume.Should().Be(40);
        controller.TrySeek(44, TimeSpan.FromSeconds(58.5)).Should().BeTrue();
        session.Volume.Should().Be(40);
    }

    [Fact]
    public void Controller_SeeksNamedMediaBookmarkAndReappliesFade()
    {
        var factory = new FakeBackendFactory();
        var controller = new AvaloniaSlideShowMediaController(new Canvas(), factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 45,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = false,
                PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                VolumePercent = 80,
                FadeInMilliseconds = 4000,
                Bytes = [1, 2, 3],
                ContentType = "audio/wav",
                Bookmarks = { new MediaBookmarkInfo { Name = "Cue", TimeMilliseconds = 2000 } },
            },
        });

        controller.EnterSlide(slide, 960, 720, 960, 720);

        var session = factory.Backend.Sessions.Single();
        controller.TrySeekToBookmark(45, " cue ").Should().BeTrue();
        session.LastSeek.Should().Be(TimeSpan.FromSeconds(2));
        session.Volume.Should().Be(40);
        controller.TrySeekToBookmark(45, "unknown").Should().BeFalse();
    }

    [Fact]
    public void Controller_ClampsVolumeToSharedZeroToHundredRange()
    {
        var factory = new FakeBackendFactory();
        var controller = new AvaloniaSlideShowMediaController(new Canvas(), factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = false,
                Bytes = [1, 2, 3],
                ContentType = "audio/wav",
            },
        });

        controller.EnterSlide(slide, 960, 720, 960, 720);
        var mediaSession = factory.Backend.Sessions.Single();

        controller.TrySetVolume(42, 150).Should().BeTrue();
        mediaSession.Volume.Should().Be(100);
        controller.TrySetVolume(42, -25).Should().BeTrue();
        mediaSession.Volume.Should().Be(0);
        controller.Teardown();
    }

    [Fact]
    public void Controller_ResolvesGroupedMediaForPlaybackAndResize()
    {
        var factory = new FakeBackendFactory();
        var controller = new AvaloniaSlideShowMediaController(new Canvas(), factory);
        var slide = new Slide();
        var group = new SlideShape { Id = 10, Kind = SlideShapeKind.Group };
        group.Children.Add(new SlideShape
        {
            Id = 42,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = false,
                PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                Loop = true,
                Bytes = [1, 2, 3],
                ContentType = "audio/wav",
            },
        });
        slide.Shapes.Add(group);

        controller.EnterSlide(slide, 960, 720, 960, 720);

        controller.Active.Should().ContainSingle(plan => plan.ShapeId == 42);
        factory.Backend.Sessions.Should().ContainSingle();
        factory.Backend.Sessions[0].PlayCount.Should().Be(1);

        controller.UpdateLayout(slide, 960, 720, 1280, 720);
        factory.Backend.Sessions[0].OpenCount.Should().Be(1);
    }

    [Fact]
    public void Controller_DoesNotAutoPlayClickSequenceMedia()
    {
        var factory = new FakeBackendFactory();
        var controller = new AvaloniaSlideShowMediaController(new Canvas(), factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = true,
                Loop = true,
                Bytes = [1, 2, 3],
                ContentType = "video/mp4",
            },
        });

        controller.EnterSlide(slide, 960, 720, 960, 720);
        var mediaSession = factory.Backend.Sessions.Single();
        mediaSession.PlayCount.Should().Be(0);

        controller.TryHandleClick(slide, 960, 720, 960, 720, 480, 360).Should().BeTrue();
        mediaSession.PlayCount.Should().Be(1);
        mediaSession.LastSource!.Loop.Should().BeFalse(
            "the portable slideshow session owns authored media looping");
    }

    [Fact]
    public void Controller_UsesTopmostOverlappingMediaShapeForClicks()
    {
        var factory = new FakeBackendFactory();
        var overlay = new Canvas();
        var controller = new AvaloniaSlideShowMediaController(overlay, factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 10,
            Kind = SlideShapeKind.Media,
            OffsetXEmu = 0,
            OffsetYEmu = 0,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo { IsVideo = true, Bytes = [1, 2, 3], ContentType = "video/mp4" },
        });
        slide.Shapes.Add(new SlideShape
        {
            Id = 20,
            Kind = SlideShapeKind.Media,
            OffsetXEmu = 0,
            OffsetYEmu = 0,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo { IsVideo = true, Bytes = [4, 5, 6], ContentType = "video/mp4" },
        });

        controller.EnterSlide(slide, 960, 720, 960, 720, Array.Empty<PresentationMediaTranscriptTrackDescriptor>());

        controller.TryHandleClick(slide, 960, 720, 960, 720, 480, 360).Should().BeTrue();
        controller.LastClick.Media!.ShapeId.Should().Be(20);
    }

    [Fact]
    public void Controller_OverlappingCaptions_ReconcileIndependentStyledViews()
    {
        var factory = new FakeBackendFactory();
        var overlay = new Canvas();
        var controller = new AvaloniaSlideShowMediaController(overlay, factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42, Kind = SlideShapeKind.Media, ExtentCxEmu = 9144000, ExtentCyEmu = 40 * 9525,
            Media = new MediaInfo { IsVideo = true, PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                Bytes = [1, 2, 3], ContentType = "video/mp4" }
        });
        var track = new PresentationMediaTranscriptTrackDescriptor(0, 42, "Video", 0, "English", "en",
            "captions.vtt", "text/vtt", PresentationMediaTranscriptTrackStatus.Available, "",
            [new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "First"),
             new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), "Second")
             { Spans = [new("Second", Bold: true)], Alignment = PresentationMediaTranscriptCueAlignment.Right }]);
        controller.EnterSlide(slide, 960, 720, 960, 720, [track]);
        var session = factory.Backend.Sessions[0];
        session.Seek(TimeSpan.FromSeconds(1));
        controller.RefreshCaptionsForTest();
        var views = controller.CaptionViewsForTest(42);
        views.Should().HaveCount(2);
        views[1].Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().Single().FontWeight
            .Should().Be(global::Avalonia.Media.FontWeight.Bold);
        views[1].TextAlignment.Should().Be(global::Avalonia.Media.TextAlignment.Right);
        var hosts = overlay.Children.OfType<Border>().ToArray();
        hosts.Should().HaveCount(2);
        Math.Abs(Canvas.GetTop(hosts[0]) - Canvas.GetTop(hosts[1]))
            .Should().BeGreaterThanOrEqualTo(Math.Min(hosts[0].Height, hosts[1].Height));
        session.Seek(TimeSpan.FromSeconds(2));
        controller.RefreshCaptionsForTest();
        controller.CaptionViewsForTest(42).Should().ContainSingle();
        session.Seek(TimeSpan.FromSeconds(1)); // Reinsert the earlier cue after the later one.
        controller.RefreshCaptionsForTest();
        views = controller.CaptionViewsForTest(42);
        var reordered = overlay.Children.OfType<Border>().ToArray();
        var firstHost = reordered.Single(host => ReferenceEquals(host.Child, views[0]));
        var secondHost = reordered.Single(host => ReferenceEquals(host.Child, views[1]));
        firstHost.ZIndex.Should().BeLessThan(secondHost.ZIndex);
        session.Seek(TimeSpan.FromSeconds(3));
        controller.RefreshCaptionsForTest();
        overlay.Children.OfType<Border>().Should().BeEmpty();
        controller.Teardown();
    }

    [Fact]
    public void Controller_RefreshesCaptionOverlayFromPlaybackPosition()
    {
        var factory = new FakeBackendFactory();
        var overlay = new Canvas();
        var controller = new AvaloniaSlideShowMediaController(overlay, factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = true,
                PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                Bytes = new byte[] { 1, 2, 3 },
                ContentType = "video/mp4",
            },
        });
        var track = new PresentationMediaTranscriptTrackDescriptor(
            SlideIndex: 0,
            ShapeId: 42,
            ShapeName: "Video",
            TrackIndex: 0,
            Label: "English",
            Language: "en-US",
            Source: "captions.vtt",
            ContentType: "text/vtt",
            Status: PresentationMediaTranscriptTrackStatus.Available,
            StatusMessage: string.Empty,
            Cues:
            [
                new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "Hello from the video")
                {
                    Spans =
                    [
                        new("Hello from the video")
                        {
                            ForegroundColorHex = "FFCC00",
                            BackgroundColorHex = "000000",
                            FontFamily = "Aptos",
                            FontSizePx = 24,
                            Opacity = 0.5
                        }
                    ]
                }
            ]);

        controller.EnterSlide(slide, 960, 720, 960, 720, [track]);
        var session = factory.Backend.Sessions[0];
        session.Seek(TimeSpan.FromMilliseconds(500));
        controller.RefreshCaptionsForTest();
        overlay.Children.OfType<Border>().Should().Contain(border => border.IsVisible);
        var captionText = overlay.Children.OfType<Border>().Single().Child
            .Should().BeOfType<TextBlock>().Subject;
        var captionRun = captionText.Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().Single();
        captionRun.Text.Should().Be("Hello from the video");
        captionRun.Foreground.Should().BeOfType<global::Avalonia.Media.SolidColorBrush>()
            .Which.Color.Should().Be(global::Avalonia.Media.Color.FromArgb(0x80, 0xFF, 0xCC, 0x00));
        captionRun.Background.Should().BeOfType<global::Avalonia.Media.SolidColorBrush>()
            .Which.Color.Should().Be(global::Avalonia.Media.Color.FromArgb(0x80, 0x00, 0x00, 0x00));
        captionRun.FontFamily.ToString().Should().Contain("Aptos");
        captionRun.FontSize.Should().Be(24);

        session.Seek(TimeSpan.FromSeconds(2));
        controller.RefreshCaptionsForTest();
        controller.CaptionTextForTest(42).Should().BeEmpty();
        overlay.Children.OfType<Border>().Should().NotContain(border => border.IsVisible);

        controller.Teardown();
    }

    [Fact]
    public void Controller_RendersResolvedTtmlStyleProperties()
    {
        var factory = new FakeBackendFactory();
        var overlay = new Canvas();
        var controller = new AvaloniaSlideShowMediaController(overlay, factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = true,
                PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                Bytes = [1, 2, 3],
                ContentType = "video/mp4",
            },
        });
        var track = new PresentationMediaTranscriptTrackDescriptor(
            SlideIndex: 0,
            ShapeId: 42,
            ShapeName: "Video",
            TrackIndex: 0,
            Label: "English",
            Language: "en-US",
            Source: "captions.ttml",
            ContentType: "application/ttml+xml",
            Status: PresentationMediaTranscriptTrackStatus.Available,
            StatusMessage: string.Empty,
            Cues:
            [
                new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "Resolved")
                {
                    Spans =
                    [
                        new("Resolved", Bold: true, Italic: true, Underline: true)
                        {
                            ForegroundColorHex = "112233",
                            BackgroundColorHex = "000000",
                            FontFamily = "Aptos",
                            FontSizePx = 18,
                            Opacity = 0.4
                        }
                    ]
                }
            ]);

        controller.EnterSlide(slide, 960, 720, 960, 720, [track]);
        factory.Backend.Sessions.Single().Seek(TimeSpan.FromMilliseconds(500));
        controller.RefreshCaptionsForTest();

        var run = overlay.Children.OfType<Border>().Single().Child
            .Should().BeOfType<TextBlock>().Subject
            .Inlines!.OfType<global::Avalonia.Controls.Documents.Run>().Single();
        run.FontWeight.Should().Be(global::Avalonia.Media.FontWeight.Bold);
        run.FontStyle.Should().Be(global::Avalonia.Media.FontStyle.Italic);
        run.TextDecorations.Should().ContainSingle()
            .Which.Location.Should().Be(global::Avalonia.Media.TextDecorationLocation.Underline);
        run.Foreground.Should().BeOfType<global::Avalonia.Media.SolidColorBrush>()
            .Which.Color.Should().Be(global::Avalonia.Media.Color.FromArgb(0x66, 0x11, 0x22, 0x33));
        run.Background.Should().BeOfType<global::Avalonia.Media.SolidColorBrush>()
            .Which.Color.Should().Be(global::Avalonia.Media.Color.FromArgb(0x66, 0x00, 0x00, 0x00));
        run.FontFamily.ToString().Should().Contain("Aptos");
        run.FontSize.Should().Be(18);
        controller.Teardown();
    }

    [Fact]
    public void Controller_UsesPreferredCaptionTrackAndRetainsFallback()
    {
        var factory = new FakeBackendFactory();
        var overlay = new Canvas();
        var controller = new AvaloniaSlideShowMediaController(overlay, factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = true,
                PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                Bytes = [1, 2, 3],
                ContentType = "video/mp4",
            },
        });
        var tracks = new[]
        {
            new PresentationMediaTranscriptTrackDescriptor(
                0, 42, "Video", 0, "English", "en-US", "english.vtt", "text/vtt",
                PresentationMediaTranscriptTrackStatus.Available, string.Empty,
                [new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "English caption")]),
            new PresentationMediaTranscriptTrackDescriptor(
                0, 42, "Video", 1, "Spanish", "es-ES", "spanish.vtt", "text/vtt",
                PresentationMediaTranscriptTrackStatus.Available, string.Empty,
                [new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "Subtitulo")])
        };

        controller.EnterSlide(slide, 960, 720, 960, 720, tracks, 42, 1);
        factory.Backend.Sessions.Single().Seek(TimeSpan.FromMilliseconds(500));
        controller.RefreshCaptionsForTest();
        controller.CaptionTextForTest(42).Should().Be("Subtitulo");
        controller.Teardown();
    }

    [Fact]
    public void Controller_UsesAuthoredWebVttCuePlacement()
    {
        var factory = new FakeBackendFactory();
        var overlay = new Canvas();
        var controller = new AvaloniaSlideShowMediaController(overlay, factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = true,
                PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                Bytes = [1, 2, 3],
                ContentType = "video/mp4",
            },
        });
        var track = new PresentationMediaTranscriptTrackDescriptor(
            SlideIndex: 0,
            ShapeId: 42,
            ShapeName: "Video",
            TrackIndex: 0,
            Label: "English",
            Language: "en-US",
            Source: "captions.vtt",
            ContentType: "text/vtt",
            Status: PresentationMediaTranscriptTrackStatus.Available,
            StatusMessage: string.Empty,
            Cues:
            [
                new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "Positioned")
                {
                    PositionPercent = 25,
                    LinePercent = 30,
                    SizePercent = 50,
                    Alignment = PresentationMediaTranscriptCueAlignment.Start
                }
            ]);

        controller.EnterSlide(slide, 960, 720, 960, 720, [track]);
        factory.Backend.Sessions.Single().Seek(TimeSpan.FromMilliseconds(500));
        controller.RefreshCaptionsForTest();

        var caption = overlay.Children.OfType<Border>().Single();
        Canvas.GetLeft(caption).Should().Be(240);
        Canvas.GetTop(caption).Should().Be(216);
        caption.Width.Should().Be(480);
        caption.Height.Should().Be(86);
    }

    [Fact]
    public void Controller_UsesVerticalWebVttCueWritingDirection()
    {
        var factory = new FakeBackendFactory();
        var overlay = new Canvas();
        var controller = new AvaloniaSlideShowMediaController(overlay, factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = true,
                PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                Bytes = [1, 2, 3],
                ContentType = "video/mp4",
            },
        });
        var track = new PresentationMediaTranscriptTrackDescriptor(
            SlideIndex: 0,
            ShapeId: 42,
            ShapeName: "Video",
            TrackIndex: 0,
            Label: "Japanese",
            Language: "ja-JP",
            Source: "captions.vtt",
            ContentType: "text/vtt",
            Status: PresentationMediaTranscriptTrackStatus.Available,
            StatusMessage: string.Empty,
            Cues:
            [
                new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "Vertical")
                {
                    PositionPercent = 75,
                    SizePercent = 40,
                    WritingMode = PresentationMediaTranscriptCueWritingMode.VerticalRightToLeft
                }
            ]);

        controller.EnterSlide(slide, 960, 720, 960, 720, [track]);
        factory.Backend.Sessions.Single().Seek(TimeSpan.FromMilliseconds(500));
        controller.RefreshCaptionsForTest();

        var caption = overlay.Children.OfType<Border>().Single();
        Canvas.GetLeft(caption).Should().Be(874);
        Canvas.GetTop(caption).Should().Be(396);
        caption.Width.Should().Be(86);
        caption.Height.Should().Be(288);
        var text = caption.Child.Should().BeOfType<TextBlock>().Subject;
        text.RenderTransform.Should().BeOfType<global::Avalonia.Media.RotateTransform>()
            .Which.Angle.Should().Be(90);
        text.Width.Should().Be(288);
        text.Height.Should().Be(86);
    }

    [Fact]
    public void Controller_UpdateLayout_RepositionsCaptionOverlayAfterCanvasResize()
    {
        var factory = new FakeBackendFactory();
        var overlay = new Canvas();
        var controller = new AvaloniaSlideShowMediaController(overlay, factory);
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42,
            Kind = SlideShapeKind.Media,
            ExtentCxEmu = 9144000,
            ExtentCyEmu = 6858000,
            Media = new MediaInfo
            {
                IsVideo = true,
                PlaybackStartMode = MediaPlaybackStartMode.Automatically,
                Bytes = [1, 2, 3],
                ContentType = "video/mp4",
            },
        });
        var track = new PresentationMediaTranscriptTrackDescriptor(
            SlideIndex: 0,
            ShapeId: 42,
            ShapeName: "Video",
            TrackIndex: 0,
            Label: "English",
            Language: "en-US",
            Source: "captions.vtt",
            ContentType: "text/vtt",
            Status: PresentationMediaTranscriptTrackStatus.Available,
            StatusMessage: string.Empty,
            Cues: [new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "Resize me")]);

        controller.EnterSlide(slide, 960, 720, 960, 720, [track]);
        factory.Backend.Sessions.Single().State.Should().Be(MediaPlaybackState.Playing);
        var caption = overlay.Children.OfType<Border>().Single();
        Canvas.GetLeft(caption).Should().Be(0);

        controller.UpdateLayout(slide, 960, 720, 1280, 720);

        Canvas.GetLeft(caption).Should().Be(160);
        caption.Width.Should().Be(960);

        controller.UpdateLayout(new Slide(), 960, 720, 1280, 720);
        overlay.Children.Should().BeEmpty(
            "a size event for a new slide must not leave old media overlays behind");
    }

    private sealed class FakeBackendFactory : IMediaPlaybackBackendFactory
    {
        public FakeBackend Backend { get; } = new();

        public MediaPlaybackBackendAvailability Probe() =>
            new(true, Backend.Capabilities);

        public bool TryCreate(out IMediaPlaybackBackend? backend, out MediaPlaybackFailure? failure)
        {
            backend = Backend;
            failure = null;
            return true;
        }
    }

    private sealed class FakeBackend : IMediaPlaybackBackend
    {
        public List<FakeSession> Sessions { get; } = new();
        public bool Disposed { get; private set; }
        public MediaPlaybackCapabilities Capabilities { get; } = new(
            true, true, true, true, true, "fake");

        public IMediaPlaybackSession CreateSession()
        {
            var session = new FakeSession(Capabilities);
            Sessions.Add(session);
            return session;
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeSession : IMediaPlaybackSession
    {
        public FakeSession(MediaPlaybackCapabilities capabilities) => Capabilities = capabilities;

        event EventHandler? IMediaPlaybackSession.Ended
        {
            add { }
            remove { }
        }

        event EventHandler<MediaPlaybackFailure>? IMediaPlaybackSession.Failed
        {
            add { }
            remove { }
        }
        public event EventHandler<MediaPlaybackState>? StateChanged;
        public int StateSubscriberCount => StateChanged?.GetInvocationList().Length ?? 0;
        public MediaPlaybackCapabilities Capabilities { get; }
        public MediaPlaybackState State { get; private set; } = MediaPlaybackState.Idle;
        public TimeSpan Position { get; private set; }
        public TimeSpan Duration { get; } = TimeSpan.FromMinutes(1);
        public int Volume { get; set; } = 100;
        public int OpenCount { get; private set; }
        public int PlayCount { get; private set; }
        public int PauseCount { get; private set; }
        public TimeSpan LastSeek { get; private set; }
        public MediaPlaybackSource? LastSource { get; private set; }
        public bool Disposed { get; private set; }

        public void Open(MediaPlaybackSource source)
        {
            LastSource = source;
            OpenCount++;
            SetState(MediaPlaybackState.Opening);
        }

        public void Play()
        {
            PlayCount++;
            SetState(MediaPlaybackState.Playing);
        }

        public void Pause()
        {
            PauseCount++;
            SetState(MediaPlaybackState.Paused);
        }

        public void Stop() => SetState(MediaPlaybackState.Stopped);

        public bool Seek(TimeSpan position)
        {
            LastSeek = position;
            Position = position;
            return true;
        }

        public void Dispose() => Disposed = true;

        private void SetState(MediaPlaybackState state)
        {
            State = state;
            StateChanged?.Invoke(this, state);
        }
    }
}
