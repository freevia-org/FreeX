using System.Text;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class OverlappingCaptionTests
{
    [Fact]
    public void ExpiredOtherSlot_DoesNotClampAnActiveDisplacedCueBackToItsMedia()
    {
        var slide = SmallMediaSlide();
        var first = new PresentationMediaTranscriptTrackDescriptor(0, 42, "", 0, "", "", "first.vtt", "text/vtt",
            PresentationMediaTranscriptTrackStatus.Available, "", [new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "First")]);
        var second = first with { SlideIndex = 1, Cues = [new(TimeSpan.Zero, TimeSpan.FromSeconds(4), "Second")] };
        var firstState = new SlideShowCaptionDisplayState();
        var secondState = new SlideShowCaptionDisplayState();

        SlideShowMediaCaptionProjectionPlan Project(PresentationMediaTranscriptTrackDescriptor track, double time,
            SlideShowCaptionDisplayState state, IReadOnlyList<Free.Shared.Drawing.LayoutRect>? occupied = null) =>
            SlideShowMediaInteractionPlanner.PlanCaptionProjection(slide, 42, track, TimeSpan.FromSeconds(time),
                false, 960, 720, 960, 720, state, occupied);

        var initial = Project(first, 1, firstState);
        var displaced = Project(second, 1, secondState, initial.Views.Select(view => view.Placement.CaptionBounds).ToArray())
            .Views.Single().Placement.CaptionBounds;
        displaced.Y.Should().BeLessThan(initial.Views.Single().Placement.MediaBounds.Y);
        var expired = Project(first, 2, firstState);
        expired.Views.Should().BeEmpty();
        Project(second, 2, secondState, expired.Views.Select(view => view.Placement.CaptionBounds).ToArray())
            .Views.Single().Placement.CaptionBounds.Should().Be(displaced);
    }

    [Fact]
    public void SameTrack_UsesViewportWhenMediaIsTooSmallForOverlappingCues()
    {
        var slide = SmallMediaSlide();
        var track = new PresentationMediaTranscriptTrackDescriptor(0, 42, "", 0, "", "", "captions.vtt", "text/vtt",
            PresentationMediaTranscriptTrackStatus.Available, "",
            [new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "First"),
             new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4), "Second")]);
        var state = new SlideShowCaptionDisplayState();
        SlideShowMediaCaptionProjectionPlan At(double time) => SlideShowMediaInteractionPlanner.PlanCaptionProjection(
            slide, 42, track, TimeSpan.FromSeconds(time), false, 960, 720, 960, 720, state);

        var views = At(1).Views;
        var first = views[0].Placement.CaptionBounds;
        var second = views[1].Placement.CaptionBounds;
        (second.Y + second.Height).Should().BeLessThanOrEqualTo(first.Y);
        At(2).Views.Single().Placement.CaptionBounds.Should().Be(second);
    }

    private static Slide SmallMediaSlide()
    {
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape { Id = 42, Kind = SlideShapeKind.Media,
            OffsetYEmu = 200 * 9525, ExtentCxEmu = 400 * 9525, ExtentCyEmu = 40 * 9525, Media = new MediaInfo() });
        return slide;
    }

    [Fact]
    public void SeparateAudioSlots_AvoidEachOtherAndKeepTheirPositions()
    {
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape { Id = 42, Kind = SlideShapeKind.Media,
            ExtentCxEmu = 960 * 9525, ExtentCyEmu = 720 * 9525, Media = new MediaInfo() });
        var track = new PresentationMediaTranscriptTrackDescriptor(0, 42, "", 0, "", "", "captions.vtt", "text/vtt",
            PresentationMediaTranscriptTrackStatus.Available, "",
            [new(TimeSpan.Zero, TimeSpan.FromSeconds(4), "First")]);
        var other = track with { SlideIndex = 1 };
        var firstState = new SlideShowCaptionDisplayState();
        var secondState = new SlideShowCaptionDisplayState();

        void Check(double seconds)
        {
            var first = SlideShowMediaInteractionPlanner.PlanCaptionProjection(slide, 42, track,
                TimeSpan.FromSeconds(seconds), false, 960, 720, 960, 720, firstState);
            var second = SlideShowMediaInteractionPlanner.PlanCaptionProjection(slide, 42, other,
                TimeSpan.FromSeconds(seconds), false, 960, 720, 960, 720, secondState,
                first.Views.Select(view => view.Placement.CaptionBounds).ToArray());
            first.Views.Single().Placement.CaptionBounds.Y.Should().Be(634);
            second.Views.Single().Placement.CaptionBounds.Y.Should().Be(548);
        }

        Check(0);
        Check(1);
    }

    [Fact]
    public void Seek_ResetsOnlyTheCurrentOccurrenceWithTheSameShapeId()
    {
        var session = new SlideShowMediaPlaybackSession();
        var states = new Dictionary<SlideShowMediaPlaybackHandle, SlideShowCaptionDisplayState>();
        SlideShowMediaPlaybackHandle? reset = null;
        var commands = new SlideShowMediaPlaybackCommandCoordinator(_ => { }, session, handle =>
        {
            reset = handle;
            states[handle].Reset();
        });
        session.EnterSlide(new SlideShowMediaEntry(0));
        var first = session.Register(42, new MediaInfo { StopAfterSlides = 3 }, new CaptionTestPort());
        states.Add(first, new());
        session.EnterSlide(new SlideShowMediaEntry(1, true));
        var second = session.Register(42, new MediaInfo { StopAfterSlides = 2 }, new CaptionTestPort());
        states.Add(second, new());

        commands.TrySeek(42, TimeSpan.FromSeconds(1)).Should().BeTrue();
        reset.Should().BeSameAs(second);
        commands.TrySeek(42, TimeSpan.FromSeconds(-1)).Should().BeFalse();
        reset.Should().BeSameAs(second);
        session.Teardown();
    }

    [Fact]
    public void RetainedAudio_CaptionsUseOriginSlideWhenNextSlideReusesShapeId()
    {
        var origin = new Slide();
        origin.Shapes.Add(new SlideShape
        {
            Id = 42, Kind = SlideShapeKind.Media, ExtentCxEmu = 400 * 9525,
            ExtentCyEmu = 200 * 9525, Media = new MediaInfo { StopAfterSlides = 2 }
        });
        var next = new Slide();
        next.Shapes.Add(new SlideShape
        {
            Id = 42, Kind = SlideShapeKind.Media, ExtentCxEmu = 100 * 9525,
            ExtentCyEmu = 100 * 9525, Media = new MediaInfo()
        });
        var track = new PresentationMediaTranscriptTrackDescriptor(0, 42, "Audio", 0, "English", "en",
            "captions.vtt", "text/vtt", PresentationMediaTranscriptTrackStatus.Available, "",
            [new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "First"),
             new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), "Second")]);
        var entry = SlideShowMediaInteractionPlanner.PlanSlideEntry(origin, 960, 720, 960, 720,
            [track], captionSlideIndex: 0).Items.Single();
        var source = entry.CaptionSource!;
        var playback = new SlideShowMediaPlaybackSession();
        playback.EnterSlide(new SlideShowMediaEntry(0));
        var audio = playback.Register(42, entry.Media, new CaptionTestPort());
        playback.EnterSlide(new SlideShowMediaEntry(1, true)).Retained.Should().Equal(audio);

        var projection = SlideShowMediaInteractionPlanner.PlanCaptionProjection(
            source.Slide, source.ShapeId, source.Track, TimeSpan.FromSeconds(3), false, 960, 720, 960, 720);
        projection.Views.Single().Cue.Text.Should().Be("Second");
        projection.Placement!.MediaBounds.Width.Should().Be(400);
        source.Slide.Should().NotBeSameAs(next);
        playback.EnterSlide(new SlideShowMediaEntry(2, true)).Released.Should().Equal(audio);
    }

    private sealed class CaptionTestPort : IMediaPlaybackPort
    {
        public bool IsPlaying => false;
        public TimeSpan Position => TimeSpan.Zero;
        public TimeSpan Duration => TimeSpan.FromSeconds(10);
        public int VolumePercent { set { } }
        public void Play() { }
        public void Pause() { }
        public void Stop() { }
        public bool Seek(TimeSpan position) => true;
    }

    [Fact]
    public void Projection_UsesHalfOpenIntervalsAndAvoidsCollisionsWithoutDiscardingAnchors()
    {
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape
        {
            Id = 42, Kind = SlideShapeKind.Media, ExtentCxEmu = 960 * 9525,
            ExtentCyEmu = 720 * 9525, Media = new MediaInfo { IsVideo = true }
        });
        var track = new PresentationMediaTranscriptTrackDescriptor(0, 42, "Video", 0, "English", "en",
            "captions.vtt", "text/vtt", PresentationMediaTranscriptTrackStatus.Available, "",
            [
                new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "First"),
                new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), "Second")
                { Spans = [new("Second", Bold: true)] },
                new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4), "Top")
                { LinePercent = 10, PositionPercent = 50, SizePercent = 50 }
            ]);

        SlideShowMediaCaptionProjectionPlan At(double seconds) =>
            SlideShowMediaInteractionPlanner.PlanCaptionProjection(slide, 42, track,
                TimeSpan.FromSeconds(seconds), false, 960, 720, 960, 720);

        var views = At(1).Views;
        views.Select(view => view.CueIndex).Should().Equal(0, 2, 1);
        views[0].Placement.CaptionBounds.Y.Should().Be(634);
        views[2].Placement.CaptionBounds.Y.Should().Be(548);
        views[2].Cue.Spans[0].Bold.Should().BeTrue();
        views[1].Placement.CaptionBounds.Y.Should().Be(72);
        At(2).Views.Select(view => view.CueIndex).Should().Equal(2, 1);
        At(4).Views.Should().BeEmpty();
    }

    [Fact]
    public void ActiveCues_OrderByStartThenLongestThenInsertion()
    {
        var track = new PresentationMediaTranscriptTrackDescriptor(0, 1, "", 0, "", "", "", "text/vtt",
            PresentationMediaTranscriptTrackStatus.Available, "",
            [new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), "later"),
             new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "short"),
             new(TimeSpan.Zero, TimeSpan.FromSeconds(4), "long A"),
             new(TimeSpan.Zero, TimeSpan.FromSeconds(4), "long B")]);
        PresentationMediaTranscriptPlanner.FindActiveCues(track, TimeSpan.FromSeconds(1))
            .Select(item => item.Index).Should().Equal(2, 3, 1, 0);
    }

    [Theory]
    [InlineData(PresentationMediaTranscriptCueAlignment.Left, 0)]
    [InlineData(PresentationMediaTranscriptCueAlignment.Start, 500)]
    [InlineData(PresentationMediaTranscriptCueAlignment.Center, 300)]
    [InlineData(PresentationMediaTranscriptCueAlignment.Right, 600)]
    [InlineData(PresentationMediaTranscriptCueAlignment.End, 100)]
    public void Placement_AutoPositionUsesAlignmentButPreservesExplicitPosition(
        PresentationMediaTranscriptCueAlignment alignment, double expectedX)
    {
        var cue = new PresentationMediaTranscriptCueDescriptor(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Hello")
            { Alignment = alignment, SizePercent = 40 };
        var placement = PresentationMediaTranscriptPlanner.ComputeCaptionPlacement(cue, 1000, 500, 40);
        placement.X.Should().Be(expectedX);
        placement.Width.Should().Be(400);

        var vertical = PresentationMediaTranscriptPlanner.ComputeCaptionPlacement(cue with
            { WritingMode = PresentationMediaTranscriptCueWritingMode.VerticalRightToLeft }, 1000, 500, 40);
        vertical.Y.Should().Be(expectedX / 2);
        vertical.Height.Should().Be(200);

        var explicitPosition = PresentationMediaTranscriptPlanner.ComputeCaptionPlacement(cue with
            { PositionPercent = 50 }, 1000, 500, 40);
        explicitPosition.X.Should().Be(alignment is PresentationMediaTranscriptCueAlignment.Left or PresentationMediaTranscriptCueAlignment.Start
            ? 500 : alignment is PresentationMediaTranscriptCueAlignment.Right or PresentationMediaTranscriptCueAlignment.End ? 100 : 300);
    }

    [Fact]
    public void DisplayState_RetainsActivePositionsAndResetsOnSeekOrTrackChange()
    {
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape { Id = 42, Kind = SlideShapeKind.Media, ExtentCxEmu = 960 * 9525,
            ExtentCyEmu = 720 * 9525, Media = new MediaInfo { IsVideo = true } });
        var track = new PresentationMediaTranscriptTrackDescriptor(0, 42, "", 0, "", "", "", "text/vtt",
            PresentationMediaTranscriptTrackStatus.Available, "",
            [new(TimeSpan.Zero, TimeSpan.FromSeconds(2), "First"),
             new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4), "Second")]);
        var state = new SlideShowCaptionDisplayState();
        double Y(double time, PresentationMediaTranscriptTrackDescriptor current) =>
            SlideShowMediaInteractionPlanner.PlanCaptionProjection(slide, 42, current, TimeSpan.FromSeconds(time),
                false, 960, 720, 960, 720, state).Views.Last().Placement.CaptionBounds.Y;

        Y(1, track).Should().Be(548);
        Y(2, track).Should().Be(548);
        state.Reset(); // Explicit forward seek.
        Y(3, track).Should().Be(634);
        state.Reset();
        Y(1, track).Should().Be(548);
        Y(2, track with { }).Should().Be(634);
        Y(1, track).Should().Be(548); // Backward seek also resets.
    }

    [Theory]
    [InlineData("Hello", PresentationMediaTranscriptCueAlignment.Start, PresentationMediaTranscriptCueAlignment.Left)]
    [InlineData("Hello", PresentationMediaTranscriptCueAlignment.End, PresentationMediaTranscriptCueAlignment.Right)]
    [InlineData("\u05D0", PresentationMediaTranscriptCueAlignment.Start, PresentationMediaTranscriptCueAlignment.Right)]
    [InlineData("\u05D0", PresentationMediaTranscriptCueAlignment.Left, PresentationMediaTranscriptCueAlignment.Left)]
    public void TextAlignment_ResolvesLogicalAndPhysicalValues(string text, PresentationMediaTranscriptCueAlignment alignment,
        PresentationMediaTranscriptCueAlignment expected)
    {
        var cue = new PresentationMediaTranscriptCueDescriptor(TimeSpan.Zero, TimeSpan.FromSeconds(1), text)
            { Alignment = alignment };
        PresentationMediaTranscriptPlanner.ResolveTextAlignment(cue).Should().Be(expected);
    }

    [Fact]
    public void Authoring_AcceptsOverlapsButRejectsUnorderedOrInvalidTimes()
    {
        var media = new MediaInfo { IsVideo = true };
        PresentationMediaCaptionTrackAuthoringDescriptor Descriptor(string text) =>
            new("English", "en", "ppt/media/captions.vtt", text);

        var result = PresentationMediaTranscriptPlanner.CreateInternalCaptionTrack(media, Descriptor(
            "WEBVTT\n\n00:00:00.000 --> 00:00:03.000\nFirst\n\n00:00:01.000 --> 00:00:02.000\nSecond\n"));
        result.Succeeded.Should().BeTrue();
        Encoding.UTF8.GetString(result.Track!.Bytes!).Should().Contain("00:00:01.000 --> 00:00:02.000");
        var invalid = PresentationMediaTranscriptPlanner.CreateInternalCaptionTrack(media, Descriptor(
            "WEBVTT\n\n00:00:02.000 --> 00:00:03.000\nFirst\n\n00:00:01.000 --> 00:00:02.000\nSecond\n"));
        invalid.Succeeded.Should().BeFalse();
        invalid.ErrorMessage.Should().Be(PresentationMediaTranscriptPlanner.InvalidCaptionCueTimingMessage);
        PresentationMediaTranscriptPlanner.CreateInternalCaptionTrack(media, Descriptor(
            "WEBVTT\n\n00:00:01.000 --> 00:00:01.000\nInvalid\n")).Succeeded.Should().BeFalse();
    }
}
