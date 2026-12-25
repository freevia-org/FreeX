using System.Text;
using System.Diagnostics;
using System.Globalization;
using FreeP.App.Compositor;
using FreeP.App.Recording;
using FreeP.Core.Model;

namespace FreeP.App.Recording.Tests;

public sealed class PresentationVideoExportOrchestratorTests : IDisposable
{
    private static readonly byte[] EvenTwoByTwoPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAB0lEQVRj+M/AAEMAzJWb4gAAAABJRU5ErkJggg==");
    private static readonly byte[] EncodablePng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAIAAAAlC+aJAAAACXBIWXMAAAABAAAAAQBPJcTWAAAAYElEQVR4nO3PwQkAIBDAMAX33/jAIXwEoZmg3bP+dnTAqwa0BrQGtAa0BrQGtAa0BrQGtAa0BrQGtAa0BrQGtAa0BrQGtAa0BrQGtAa0BrQGtAa0BrQGtAa0BrQGtAa0C9JsAftUoA/TAAAAAElFTkSuQmCC");

    private readonly TestTemporaryDirectory _temporaryDirectory =
        new("FreeP.VideoExportOrchestratorTests-");

    public void Dispose() => _temporaryDirectory.Dispose();

    [Fact]
    public async Task CaptionPreflight_RejectsOnlyIncludedTracksWithoutMuxSupport()
    {
        var calls = 0;
        var backend = new DelegateBackend((workspace, _, _) =>
        {
            calls++;
            File.WriteAllBytes(workspace.FullOutputPath, ValidMp4Bytes());
            return Task.FromResult(PresentationVideoExportBackendResult.Encoded("test"));
        });
        var caption = new PresentationRecordingMediaArtifact(
            PresentationRecordingMediaArtifactKind.NarrationCaption,
            SlideIndex: 0,
            SuggestedFileName: "caption.vtt",
            ContentType: "text/vtt",
            PackagePath: "ppt/media/caption.vtt",
            ContentLengthBytes: 6,
            ContentSha256: "test",
            DurationMs: 200,
            CapturedByHost: "test",
            StatusText: "captured",
            PayloadBytes: "WEBVTT"u8.ToArray());
        var orchestrator = CreateOrchestrator(backend);
        var output = Path.Combine(_temporaryDirectory.Path, "video.mp4");

        var blocked = await orchestrator.ExportAsync(BuildPackage(includeNarration: true), output, mediaArtifacts: [caption]);
        blocked.FailureReason.Should().Be(PresentationVideoCaptionPreflight.UnavailableReason);
        calls.Should().Be(0);
        File.Exists(output).Should().BeFalse();

        var ordinary = await orchestrator.ExportAsync(BuildPackage(includeNarration: false), output, mediaArtifacts: [caption]);
        ordinary.Succeeded.Should().BeTrue(ordinary.FailureReason);
        calls.Should().Be(1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ExportAsync_FfmpegPreservesFinalHold(int slideCount)
    {
        var ffmpeg = Environment.GetEnvironmentVariable("FREEP_TEST_FFMPEG");
        var ffprobe = Environment.GetEnvironmentVariable("FREEP_TEST_FFPROBE");
        if (string.IsNullOrWhiteSpace(ffmpeg) || string.IsNullOrWhiteSpace(ffprobe))
            return; // Opt in with local FFmpeg and FFprobe paths.

        var deck = Presentation.CreateEmpty();
        while (deck.Slides.Count < slideCount)
            deck.Slides.Add(new Slide());
        var package = PresentationVideoFramePackageExecutor.BuildPackage(
            deck, new PresentationVideoExportRequest(SecondsPerSlide: 1, UseRecordedTimings: false),
            static (_, _, _, _) => EncodablePng);
        var backend = new DelegateBackend(async (workspace, _, token) =>
        {
            var args = PresentationVideoMediaMuxPlanner.BuildFfmpegArguments(
                workspace.ConcatPath!, workspace.FullOutputPath, "libx264", workspace.MediaPlan);
            await RunToolAsync(ffmpeg, args, token);
            return PresentationVideoExportBackendResult.Encoded("libx264");
        });
        var output = Path.Combine(_temporaryDirectory.Path, "duration.mp4");
        var result = await CreateOrchestrator(backend, buildConcatFile: true).ExportAsync(package, output);
        result.Succeeded.Should().BeTrue(result.FailureReason);
        var probe = await RunToolAsync(ffprobe,
            ["-v", "error", "-select_streams", "v:0", "-show_entries", "stream=duration",
             "-of", "default=noprint_wrappers=1:nokey=1", output], CancellationToken.None);
        var actual = double.Parse(probe.Trim(), CultureInfo.InvariantCulture);
        var expected = package.Frames.Max(frame => frame.StartTime + frame.Duration).TotalSeconds;
        Math.Abs(actual - expected).Should().BeLessThanOrEqualTo(0.002);
    }

    private static async Task<string> RunToolAsync(
        string executable, IReadOnlyList<string> arguments, CancellationToken token)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start tool.");
        var output = process.StandardOutput.ReadToEndAsync(token);
        var error = process.StandardError.ReadToEndAsync(token);
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        var stderr = await error;
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{executable} exited with {process.ExitCode}: {stderr}");
        return await output;
    }

    [Theory]
    [InlineData(TransitionKind.Fade)]
    [InlineData(TransitionKind.PageCurlSingle)]
    [InlineData(TransitionKind.PageCurlDouble)]
    [InlineData(TransitionKind.Cover)]
    [InlineData(TransitionKind.Uncover)]
    [InlineData(TransitionKind.Split)]
    [InlineData(TransitionKind.Comb)]
    [InlineData(TransitionKind.Strips)]
    public async Task ExportAsync_TransitionSamplesHaveDistinctWorkspaceFiles(TransitionKind kind)
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Add(new Slide
        {
            Title = "Transition",
            Transition = new SlideTransition { Kind = kind, DurationMs = 250 }
        });
        var sample = 10;
        var package = PresentationVideoFramePackageExecutor.BuildPackage(
            deck, new PresentationVideoExportRequest(SecondsPerSlide: 1, UseRecordedTimings: false),
            (_, index, _, _) => [.. EvenTwoByTwoPng, (byte)index],
            renderTransition: (_, _, _) => [.. EvenTwoByTwoPng, (byte)sample++]);
        var backend = new DelegateBackend((workspace, _, _) =>
        {
            workspace.Frames.Select(frame => frame.Frame.SegmentIndex).Should().Equal(0, 1, 1, 1);
            workspace.Frames.Select(frame => frame.Path).Distinct().Should().HaveCount(4);
            workspace.Frames.Select(frame => File.ReadAllBytes(frame.Path)[^1])
                .Should().Equal((byte)0, (byte)10, (byte)11, (byte)1);
            var concat = File.ReadAllText(workspace.ConcatPath!);
            foreach (var frame in workspace.Frames)
                concat.Should().Contain(frame.Path.Replace("'", "'\\''"));
            var tail = File.ReadAllLines(workspace.ConcatPath!)[^5..];
            var last = workspace.Frames[^1];
            var fileLine = $"file '{last.Path.Replace("'", "'\\''")}'";
            tail.Should().Equal(fileLine, "option framerate 1000",
                $"duration {(last.Frame.Duration - TimeSpan.FromMilliseconds(1)).TotalSeconds.ToString("0.######", CultureInfo.InvariantCulture)}",
                fileLine, "option framerate 1000");
            File.WriteAllBytes(workspace.FullOutputPath, ValidMp4Bytes());
            return Task.FromResult(PresentationVideoExportBackendResult.Encoded("test"));
        });
        var result = await CreateOrchestrator(backend, buildConcatFile: true)
            .ExportAsync(package, Path.Combine(_temporaryDirectory.Path, "timeline.mp4"));
        result.Succeeded.Should().BeTrue(result.FailureReason);
    }

    [Fact]
    public async Task ExportAsync_PreparesBackendWorkspaceAndCleansOwnedResources()
    {
        var outputPath = Path.Combine(_temporaryDirectory.Path, "prepared.mp4");
        var narrationBytes = Encoding.ASCII.GetBytes("narration payload");
        var artifact = new PresentationRecordingMediaArtifact(
            PresentationRecordingMediaArtifactKind.NarrationAudio,
            SlideIndex: 0,
            SuggestedFileName: "narration.wav",
            ContentType: "audio/wav",
            PackagePath: "ppt/media/freep-recordings/test/narration.wav",
            ContentLengthBytes: narrationBytes.Length,
            ContentSha256: "test-sha",
            DurationMs: 200,
            CapturedByHost: "test",
            StatusText: "captured",
            PayloadBytes: narrationBytes);
        PresentationVideoExportWorkspace? capturedWorkspace = null;
        string? capturedStage = null;
        var backend = new DelegateBackend((workspace, stage, _) =>
        {
            capturedWorkspace = workspace;
            capturedStage = stage.Current;
            File.WriteAllBytes(workspace.FullOutputPath, ValidMp4Bytes());
            return Task.FromResult(PresentationVideoExportBackendResult.Encoded(
                "test-encoder",
                workspace.MediaPlan.MuxedNarrationTrackCount));
        });

        var result = await CreateOrchestrator(backend, buildConcatFile: true)
            .ExportAsync(
                BuildPackage(includeNarration: true),
                outputPath,
                CancellationToken.None,
                [artifact]);

        result.Succeeded.Should().BeTrue(result.FailureReason);
        result.EncoderName.Should().Be("test-encoder");
        result.MuxedNarrationTrackCount.Should().Be(1);
        result.ByteCount.Should().Be(ValidMp4Bytes().LongLength);
        File.Exists(outputPath).Should().BeTrue();
        capturedWorkspace.Should().NotBeNull();
        capturedWorkspace!.Frames.Should().ContainSingle();
        capturedWorkspace.ConcatPath.Should().NotBeNull();
        capturedWorkspace.MediaPlan.NarrationTracks.Should().ContainSingle();
        capturedStage.Should().Be("initializing test export");
        Directory.Exists(capturedWorkspace.TemporaryDirectory).Should().BeFalse();
        File.Exists(capturedWorkspace.Frames[0].Path).Should().BeFalse();
        File.Exists(capturedWorkspace.ConcatPath!).Should().BeFalse();
        File.Exists(capturedWorkspace.MediaPlan.NarrationTracks[0].Path).Should().BeFalse();
    }

    [Fact]
    public async Task ExportAsync_CancellationDeletesPartialOutputAndCleansWorkspace()
    {
        var outputPath = Path.Combine(_temporaryDirectory.Path, "canceled.mp4");
        PresentationVideoExportWorkspace? capturedWorkspace = null;
        var backend = new DelegateBackend((workspace, _, cancellationToken) =>
        {
            capturedWorkspace = workspace;
            File.WriteAllText(workspace.FullOutputPath, "partial");
            throw new OperationCanceledException(cancellationToken);
        });

        var result = await CreateOrchestrator(backend).ExportAsync(BuildPackage(), outputPath);

        result.Succeeded.Should().BeFalse();
        result.Canceled.Should().BeTrue();
        File.Exists(outputPath).Should().BeFalse();
        capturedWorkspace.Should().NotBeNull();
        Directory.Exists(capturedWorkspace!.TemporaryDirectory).Should().BeFalse();
    }

    [Fact]
    public async Task ExportAsync_BackendFailureUsesCurrentStageAndDeletesPartialOutput()
    {
        var outputPath = Path.Combine(_temporaryDirectory.Path, "failed.mp4");
        PresentationVideoExportWorkspace? capturedWorkspace = null;
        var backend = new DelegateBackend((workspace, stage, _) =>
        {
            capturedWorkspace = workspace;
            File.WriteAllText(workspace.FullOutputPath, "partial");
            stage.Set("rendering native video");
            throw new InvalidOperationException("native failure");
        });

        var result = await CreateOrchestrator(backend).ExportAsync(BuildPackage(), outputPath);

        result.Succeeded.Should().BeFalse();
        result.Canceled.Should().BeFalse();
        result.FailureReason.Should().Be(
            "test export failed while rendering native video with InvalidOperationException: native failure");
        File.Exists(outputPath).Should().BeFalse();
        capturedWorkspace.Should().NotBeNull();
        Directory.Exists(capturedWorkspace!.TemporaryDirectory).Should().BeFalse();
    }

    [Fact]
    public async Task ExportAsync_BackendFailurePreservesExistingDestination()
    {
        var outputPath = Path.Combine(_temporaryDirectory.Path, "existing.mp4");
        await File.WriteAllTextAsync(outputPath, "existing video");
        var backend = new DelegateBackend((workspace, _, _) =>
        {
            File.WriteAllText(workspace.FullOutputPath, "partial replacement");
            return Task.FromResult(PresentationVideoExportBackendResult.Failed("encoder rejected input"));
        });

        var result = await CreateOrchestrator(backend).ExportAsync(BuildPackage(), outputPath);

        result.Succeeded.Should().BeFalse();
        result.FailureReason.Should().Be("encoder rejected input");
        File.ReadAllText(outputPath).Should().Be("existing video");
    }

    [Fact]
    public async Task ExportAsync_InvalidBackendOutputUsesConfiguredFailureAndDeletesFile()
    {
        var outputPath = Path.Combine(_temporaryDirectory.Path, "invalid.mp4");
        var backend = new DelegateBackend((workspace, _, _) =>
        {
            File.WriteAllText(workspace.FullOutputPath, "not an mp4");
            return Task.FromResult(PresentationVideoExportBackendResult.Encoded("test-encoder"));
        });

        var result = await CreateOrchestrator(backend).ExportAsync(BuildPackage(), outputPath);

        result.Succeeded.Should().BeFalse();
        result.FailureReason.Should().Be("test encoder produced invalid output");
        File.Exists(outputPath).Should().BeFalse();
    }

    [Fact]
    public async Task ExportAsync_InvalidOutputPathReturnsConfiguredFailureOutcome()
    {
        var result = await CreateOrchestrator(new DelegateBackend((_, _, _) =>
                throw new InvalidOperationException("backend must not run")))
            .ExportAsync(BuildPackage(), "invalid\0output.mp4");

        result.Succeeded.Should().BeFalse();
        result.Canceled.Should().BeFalse();
        result.FailureReason.Should().Contain("initializing test export");
        result.FailureReason.Should().Contain("ArgumentException");
    }

    [Fact]
    public async Task ExportAsync_BackendFailurePreservesReasonAndDeletesPartialOutput()
    {
        var outputPath = Path.Combine(_temporaryDirectory.Path, "backend-failed.mp4");
        var backend = new DelegateBackend((workspace, _, _) =>
        {
            File.WriteAllText(workspace.FullOutputPath, "partial");
            return Task.FromResult(PresentationVideoExportBackendResult.Failed(
                "native backend is unavailable"));
        });

        var result = await CreateOrchestrator(backend).ExportAsync(BuildPackage(), outputPath);

        result.Succeeded.Should().BeFalse();
        result.Canceled.Should().BeFalse();
        result.FailureReason.Should().Be("native backend is unavailable");
        File.Exists(outputPath).Should().BeFalse();
    }

    [Fact]
    public async Task ExportAsync_ValidCompletedBackendResultPreservesFallbackOutcome()
    {
        var outputPath = Path.Combine(_temporaryDirectory.Path, "fallback.mp4");
        var fallbackResult = new LinuxVideoExportResult(
            Succeeded: true,
            Canceled: false,
            StatusText: "caption fallback completed",
            FailureReason: null,
            OutputPath: outputPath,
            EncoderName: "fallback-encoder",
            ByteCount: ValidMp4Bytes().LongLength,
            MuxedCaptionTrackCount: 1);
        var backend = new DelegateBackend((workspace, _, _) =>
        {
            File.WriteAllBytes(workspace.FullOutputPath, ValidMp4Bytes());
            return Task.FromResult(PresentationVideoExportBackendResult.Completed(fallbackResult));
        });

        var result = await CreateOrchestrator(backend).ExportAsync(BuildPackage(), outputPath);

        result.Should().BeEquivalentTo(fallbackResult);
        File.Exists(outputPath).Should().BeTrue();
    }

    [Fact]
    public void WindowsNativeAdapter_KeepsOnlyNativeEncodingAndFallbackResponsibilities()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Recording.Windows",
            "WindowsNativeVideoExportAdapter.cs"));

        source.Should().Contain("new PresentationVideoExportOrchestrator(");
        source.Should().Contain("WindowsMediaCompositionVideoExportBackend");
        source.Should().Contain("new MediaComposition()");
        source.Should().Contain("StorageFile.GetFileFromPathAsync");
        source.Should().Contain("RenderToFileAsync");
        source.Should().Contain("MediaTrimmingPreference.Precise");
        source.Should().Contain("VideoEncodingQuality.HD1080p");
        source.Should().Contain("VideoEncodingQuality.HD720p");
        source.Should().Contain("audioTrack.Delay = narration.StartTime;");
        source.Should().Contain("AudioEnabled = false");
        source.Should().Contain("Delay = camera.StartTime");
        source.Should().Contain(
            "Windows MediaComposition cannot mux timed caption tracks. Install ffmpeg with a software MP4 encoder and mov_text to export this captioned video.");
        source.Should().NotContain("TemporaryDirectoryLease");
        source.Should().NotContain("PresentationVideoFramePackageExecutor.ValidatePackage");
        source.Should().NotContain("ZipArchive");
        source.Should().NotContain("File.ReadAllBytesAsync");
        source.Should().NotContain("HasNonEmptyMp4Payload");
        source.Should().NotContain("catch (OperationCanceledException)");
        source.Should().NotContain("LinuxVideoExportResult.CanceledResult(");
        source.Should().NotContain("LinuxVideoExportResult.Failed(");
    }

    [Fact]
    public void Orchestrator_DelegatesDestinationOwnershipToSharedAtomicExecutor()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var source = File.ReadAllText(Path.Combine(
            root,
            "freep",
            "FreeP.App.Recording",
            "Recording",
            "PresentationVideoExportOrchestrator.cs"));

        source.Should().Contain("_atomicExportExecutor.ExecutePathAsync(");
        source.Should().NotContain("Directory.CreateDirectory(Path.GetDirectoryName(");
        source.Should().NotContain("TryDelete(");
    }

    private static PresentationVideoExportOrchestrator CreateOrchestrator(
        IPresentationVideoExportBackend backend,
        bool buildConcatFile = false) =>
        new(
            new LinuxVideoEncoderCapability(
                CanEncodeMp4: true,
                ExecutablePath: "test-encoder",
                EncoderName: "test-encoder",
                CanCaptureNarration: true,
                Reason: "ready"),
            backend,
            new PresentationVideoExportOrchestrationOptions(
                TemporaryDirectoryPrefix: "freep-video-orchestrator-test-",
                InitialStage: "initializing test export",
                InvalidOutputReason: "test encoder produced invalid output",
                CanExport: static capability => capability.CanEncodeMp4,
                FormatFailureReason: static (stage, ex) =>
                    $"test export failed while {stage} with {ex.GetType().Name}: {ex.Message}",
                BuildFfmpegConcatFile: buildConcatFile,
                RequireNonEmptyFrames: true,
                FramePreparationStage: static frame => $"preparing {frame.FileName}"));

    private static PresentationVideoFramePackage BuildPackage(bool includeNarration = false) =>
        PresentationVideoFramePackageExecutor.BuildPackage(
            Presentation.CreateEmpty(),
            new PresentationVideoExportRequest(
                Quality: PresentationVideoQualityKind.Standard,
                SecondsPerSlide: 0.2,
                IncludeNarration: includeNarration),
            static (_, _, _, _) => EvenTwoByTwoPng);

    private static byte[] ValidMp4Bytes() =>
        Encoding.ASCII.GetBytes("0000ftyp0000moov0000mdat");

    private sealed class DelegateBackend(
        Func<
            PresentationVideoExportWorkspace,
            PresentationVideoExportStage,
            CancellationToken,
            Task<PresentationVideoExportBackendResult>> encodeAsync)
        : IPresentationVideoExportBackend
    {
        public Task<PresentationVideoExportBackendResult> EncodeAsync(
            PresentationVideoExportWorkspace workspace,
            PresentationVideoExportStage stage,
            CancellationToken cancellationToken) =>
            encodeAsync(workspace, stage, cancellationToken);
    }
}
