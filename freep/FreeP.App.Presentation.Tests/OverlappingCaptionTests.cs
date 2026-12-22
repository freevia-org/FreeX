using System.Text;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class OverlappingCaptionTests
{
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
