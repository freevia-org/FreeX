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
        views.Select(view => view.CueIndex).Should().Equal(0, 1, 2);
        views[0].Placement.CaptionBounds.Y.Should().Be(634);
        views[1].Placement.CaptionBounds.Y.Should().Be(548);
        views[1].Cue.Spans[0].Bold.Should().BeTrue();
        views[2].Placement.CaptionBounds.Y.Should().Be(72);
        At(2).Views.Select(view => view.CueIndex).Should().Equal(1, 2);
        At(4).Views.Should().BeEmpty();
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
