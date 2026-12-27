namespace FreeP.App.Recording.Tests;

public sealed class PresentationVideoMediaMuxPlannerTests
{
    private const string ConcatPath = "concat.txt";
    private const string OutputPath = "output.mp4";
    private const string Encoder = "libx264";

    private static PresentationVideoMediaMuxPlan PlanWithNarration(
        TimeSpan videoDuration,
        TimeSpan narrationDuration) =>
        new(
            NarrationTracks: [new PresentationVideoMediaMuxTrack(
                PresentationRecordingMediaArtifactKind.NarrationAudio,
                "narration-0000.audio",
                TimeSpan.Zero,
                narrationDuration)],
            CameraTracks: [],
            CaptionTracks: [],
            VideoDuration: videoDuration);

    private static string ValueAfter(IReadOnlyList<string> arguments, string flag)
    {
        var list = arguments.ToList();
        var index = list.IndexOf(flag);
        index.Should().BeGreaterThanOrEqualTo(0, $"expected '{flag}' to be present in the ffmpeg arguments");
        return list[index + 1];
    }

    [Fact]
    public void Narration_tracks_are_trimmed_before_delay_without_trimming_unknown_durations()
    {
        var mediaPlan = new PresentationVideoMediaMuxPlan(
            NarrationTracks:
            [
                new(PresentationRecordingMediaArtifactKind.NarrationAudio, "first.audio",
                    TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(1250)),
                new(PresentationRecordingMediaArtifactKind.NarrationAudio, "second.audio",
                    TimeSpan.FromSeconds(4), TimeSpan.Zero),
            ],
            CameraTracks: [],
            CaptionTracks: [],
            VideoDuration: TimeSpan.FromSeconds(10));

        var arguments = PresentationVideoMediaMuxPlanner.BuildFfmpegArguments(
            ConcatPath, OutputPath, Encoder, mediaPlan);

        ValueAfter(arguments, "-filter_complex").Should()
            .Contain("[1:a]atrim=duration=1.25,adelay=2000:all=1[a0]")
            .And.Contain("[2:a]adelay=4000:all=1[a1]")
            .And.Contain("amix=inputs=2");
        ValueAfter(arguments, "-t").Should().Be("10");
    }

    [Fact]
    public void Narration_shorter_than_video_does_not_truncate_the_export_to_narration_length()
    {
        // 60s of slides, 20s of narration: the whole 60s deck must still be exported.
        var mediaPlan = PlanWithNarration(
            videoDuration: TimeSpan.FromSeconds(60),
            narrationDuration: TimeSpan.FromSeconds(20));

        var arguments = PresentationVideoMediaMuxPlanner.BuildFfmpegArguments(
            ConcatPath, OutputPath, Encoder, mediaPlan);

        arguments.Should().NotContain("-shortest",
            "-shortest would truncate the output to the shorter narration track, silently dropping video content");
        ValueAfter(arguments, "-t").Should().Be("60");
    }

    [Fact]
    public void Narration_longer_than_video_trims_the_export_to_the_video_timeline()
    {
        // 20s of slides, 60s of narration: output should be pinned to the 20s video, not extend to 60s.
        var mediaPlan = PlanWithNarration(
            videoDuration: TimeSpan.FromSeconds(20),
            narrationDuration: TimeSpan.FromSeconds(60));

        var arguments = PresentationVideoMediaMuxPlanner.BuildFfmpegArguments(
            ConcatPath, OutputPath, Encoder, mediaPlan);

        arguments.Should().NotContain("-shortest");
        ValueAfter(arguments, "-t").Should().Be("20");
    }

    [Fact]
    public void Narration_equal_to_video_pins_duration_to_the_shared_length()
    {
        var mediaPlan = PlanWithNarration(
            videoDuration: TimeSpan.FromSeconds(30),
            narrationDuration: TimeSpan.FromSeconds(30));

        var arguments = PresentationVideoMediaMuxPlanner.BuildFfmpegArguments(
            ConcatPath, OutputPath, Encoder, mediaPlan);

        arguments.Should().NotContain("-shortest");
        ValueAfter(arguments, "-t").Should().Be("30");
    }

    [Fact]
    public void Narration_absent_still_caps_video_duration_and_disables_audio()
    {
        var mediaPlan = new PresentationVideoMediaMuxPlan(
            NarrationTracks: [],
            CameraTracks: [],
            CaptionTracks: [],
            VideoDuration: TimeSpan.FromSeconds(45));

        var arguments = PresentationVideoMediaMuxPlanner.BuildFfmpegArguments(
            ConcatPath, OutputPath, Encoder, mediaPlan);

        arguments.Should().NotContain("-shortest");
        ValueAfter(arguments, "-t").Should().Be("45");
        ValueAfter(arguments, "-fps_mode").Should().Be("vfr");
        ValueAfter(arguments, "-enc_time_base").Should().Be("1:1000");
        arguments.Should().Contain("-an");
    }

    [Fact]
    public void Caption_only_export_maps_timed_text_and_clamps_to_video_duration()
    {
        var mediaPlan = new PresentationVideoMediaMuxPlan(
            NarrationTracks: [],
            CameraTracks: [],
            CaptionTracks:
            [
                new PresentationVideoMediaCaptionTrack(
                    PresentationRecordingMediaArtifactKind.NarrationCaption,
                    "caption-0000.vtt",
                    TimeSpan.FromSeconds(3),
                    TimeSpan.FromSeconds(5)),
            ],
            VideoDuration: TimeSpan.FromSeconds(20));

        var arguments = PresentationVideoMediaMuxPlanner.BuildFfmpegArguments(
            ConcatPath, OutputPath, Encoder, mediaPlan);

        arguments.Should().ContainInOrder("-itsoffset", "3", "-i", "caption-0000.vtt");
        arguments.Should().ContainInOrder("-map", "1:0", "-c:s", "mov_text");
        arguments.Should().ContainInOrder("-t", "20", "-c:v", Encoder);
        arguments.Should().NotContain("-shortest");
    }
}
