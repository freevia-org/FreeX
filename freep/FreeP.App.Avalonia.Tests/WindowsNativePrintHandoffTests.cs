using System.Buffers.Binary;
using System.Text;
using Free.Shared.AppServices.Printing;
using FreeP.App.Recording;
using FreeP.App.Recording.Windows;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Avalonia.Tests;

public sealed class WindowsNativePrintHandoffTests
{
    [Fact]
    public void AvaloniaWindowUsesSharedWindowsPrintingAndKeepsNativeQueueSelection()
    {
        var repo = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var source = File.ReadAllText(Path.Combine(repo, "freep", "FreeP.App.Avalonia", "MainWindow.cs"));

        source.Should().Contain("WindowsNativePrintOutput.Detect()");
        source.Should().Contain("new WindowsPrintService(");
        source.Should().Contain("WindowsNativePrintOutput.TryShowPrinterSelectionDialog(");
        source.Should().Contain("WindowsNativePrintOutput.CreateVideoAdapter(capability)");
        source.Should().NotContain("WindowsNativePrintHandoffAdapter");
        source.Should().Contain("FREEP_WINDOWS_CAPTURE");
    }

    [Fact]
    public void AvaloniaWindowValidatesPdfBeforeSharedSubmission()
    {
        var repo = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var source = File.ReadAllText(Path.Combine(repo, "freep", "FreeP.App.Avalonia", "MainWindow.cs"));

        source.Should().Contain("PresentationPrintOutputPackageExecutor.ValidatePackage(package)");
        source.Should().Contain("if (!validation.IsValid)");
        source.Should().Contain("throw new InvalidDataException(packageFailureMessage)");
        source.Should().Contain("return package.Bytes;");
        source.Should().Contain("await output.WriteAsync(bytes, token)");
        var validation = source.IndexOf("ValidatePackage(package)", StringComparison.Ordinal);
        var bytes = source.IndexOf("return package.Bytes;", StringComparison.Ordinal);
        var write = source.IndexOf("await output.WriteAsync(bytes, token)", StringComparison.Ordinal);
        validation.Should().BeGreaterThanOrEqualTo(0);
        bytes.Should().BeGreaterThan(validation);
        write.Should().BeGreaterThan(bytes);
        source.Should().Contain("_portablePrintWorkflow.ExecuteAsync(");
        source.Should().NotContain("_printService.SubmitAsync(");
    }

    [Fact]
    public void WindowsDetectionAdvertisesNativeVideoComposition()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var capability = WindowsNativePrintOutput.Detect().Video;
        var devices = new WindowsNativeRecordingDeviceCatalog().EnumerateDevices();

        capability.CanEncodeMp4.Should().BeTrue();
        capability.ExecutablePath.Should().Be(WindowsNativeVideoExportAdapter.ExecutablePath);
        capability.EncoderName.Should().Be("Windows MediaComposition");
        capability.CanCaptureNarration.Should().Be(devices.Any(device =>
            device.Kind == SlideShowRecordingCaptureDeviceKind.Microphone && device.IsAvailable));
        capability.CanCaptureCameraAndMedia.Should().Be(devices.Any(device =>
            device.Kind == SlideShowRecordingCaptureDeviceKind.Camera && device.IsAvailable));
    }

    [Fact]
    public void WindowsVideoCapabilityReflectsEachEnumeratedCaptureDevice()
    {
        var capability = WindowsNativePrintOutput.DetectWindowsVideoCapability(
            new FakeWindowsRecordingDeviceCatalog(
                new(SlideShowRecordingCaptureDeviceKind.Microphone, "mic", "Mic", true, true, "audio/wav"),
                new(SlideShowRecordingCaptureDeviceKind.Camera, "camera", "Camera", true, false, "video/mp4"),
                new(SlideShowRecordingCaptureDeviceKind.Camera, "camera-2", "Camera 2", true, true, "video/mp4")));

        capability.CanEncodeMp4.Should().BeTrue();
        capability.CanCaptureNarration.Should().BeTrue();
        capability.CanCaptureCameraAndMedia.Should().BeTrue();
        capability.Reason.Should().Contain("multi-track narration");
        capability.Reason.Should().Contain("camera PIP");
    }

    [Fact]
    public void WindowsVideoCapabilityDoesNotAdvertiseUnavailableDevices()
    {
        var capability = WindowsNativePrintOutput.DetectWindowsVideoCapability(
            new FakeWindowsRecordingDeviceCatalog(
                new(SlideShowRecordingCaptureDeviceKind.Microphone, "mic", "Mic", true, false, "audio/wav"),
                new(SlideShowRecordingCaptureDeviceKind.Camera, "camera", "Camera", true, false, "video/mp4")));

        capability.CanCaptureNarration.Should().BeFalse();
        capability.CanCaptureCameraAndMedia.Should().BeFalse();
        capability.Reason.Should().Contain("no microphone device");
        capability.Reason.Should().Contain("no camera device");
    }

    [Fact]
    public void WindowsVideoCapabilityAdvertisesNativePlainWebVttAndFallback()
    {
        var capability = WindowsNativePrintOutput.DetectWindowsVideoCapability(
            new FakeWindowsRecordingDeviceCatalog());

        capability.CanMuxTimedCaptions.Should().BeTrue();
        capability.Reason.Should().Contain("inline bold, italic and underline are muxed natively");
        capability.Reason.Should().Contain("unsupported captions require ffmpeg");
    }

    [Fact]
    public void WindowsVideoCapability_WhenDeviceEnumerationFails_PreservesExportContext()
    {
        var capability = WindowsNativePrintOutput.DetectWindowsVideoCapability(
            new ThrowingWindowsRecordingDeviceCatalog());

        capability.CanEncodeMp4.Should().BeTrue();
        capability.CanCaptureNarration.Should().BeFalse();
        capability.CanCaptureCameraAndMedia.Should().BeFalse();
        capability.Reason.Should().Contain("Windows MediaComposition video export is available");
        capability.Reason.Should().Contain("Device detection failed: device catalog failed");
    }

    [Fact]
    public void WindowsVideoCapabilitySelectsTheNativeAdapter()
    {
        var capability = new LinuxVideoEncoderCapability(
            CanEncodeMp4: true,
            ExecutablePath: WindowsNativeVideoExportAdapter.ExecutablePath,
            EncoderName: "Windows MediaComposition",
            CanCaptureNarration: false,
            Reason: "ready");

        var adapter = WindowsNativePrintOutput.CreateVideoAdapter(capability);

        adapter.Should().BeOfType<WindowsNativeVideoExportAdapter>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowsNativeVideoAdapter_MuxesPlainCaptionOrFallsBackForMarkup(bool markup)
    {
        if (!markup && !OperatingSystem.IsWindows())
            return;

        var presentation = Presentation.CreateEmpty();
        presentation.Slides.Add(new Slide { LayoutId = presentation.Layouts[0].Id, Title = "Second" });
        var package = PresentationVideoFramePackageExecutor.BuildPackage(
            presentation,
            new PresentationVideoExportRequest(SecondsPerSlide: 0.2),
            static (_, _, _, _) => TinyPng);
        var fallbackRunner = new CapturingVideoProcessRunner();
        var fallback = new LinuxVideoExportAdapter(
            new LinuxVideoEncoderCapability(
                CanEncodeMp4: true,
                ExecutablePath: "ffmpeg.exe",
                EncoderName: "mpeg4",
                CanCaptureNarration: false,
                Reason: "test caption fallback",
                CanMuxTimedCaptions: true),
            fallbackRunner);
        var adapter = new WindowsNativeVideoExportAdapter(
            new LinuxVideoEncoderCapability(
                CanEncodeMp4: true,
                ExecutablePath: WindowsNativeVideoExportAdapter.ExecutablePath,
                EncoderName: "Windows MediaComposition",
                CanCaptureNarration: false,
                Reason: "test",
                CanMuxTimedCaptions: true),
            captionFallback: fallback,
            captionFallbackFactory: static () => null);
        var cue = markup ? "<b>Camera caption</b>" : "Camera caption";
        var captionBytes = Encoding.UTF8.GetBytes(
            $"WEBVTT\r\n\r\n00:00.100 --> 00:00.500\r\n{cue}\r\n" +
            (markup ? "\r\n00:00.400 --> 00:00.700\r\nSecond caption\r\n" : ""));
        var caption = new PresentationRecordingMediaArtifact(
            PresentationRecordingMediaArtifactKind.CameraCaption,
            SlideIndex: 1,
            SuggestedFileName: "slide-2-camera-captions.vtt",
            ContentType: "text/vtt",
            PackagePath: "ppt/media/recording-captions/slide-2-camera-captions.vtt",
            ContentLengthBytes: captionBytes.Length,
            ContentSha256: "caption-sha",
            DurationMs: 500,
            CapturedByHost: "test",
            StatusText: "captured",
            PayloadBytes: captionBytes);
        using var temporaryDirectory = new TestTemporaryDirectory("freep-avalonia-caption-export-");
        var outputPath = Path.Combine(temporaryDirectory.Path, "captioned.mp4");

        var result = await adapter.ExportAsync(package, outputPath, CancellationToken.None, [caption]);

        result.Succeeded.Should().BeTrue(result.FailureReason);
        result.MuxedCaptionTrackCount.Should().Be(1);
        if (!markup)
        {
            fallbackRunner.Arguments.Should().BeEmpty();
            var output = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(outputPath));
            output.Should().Contain("tx3g");
            output.Should().Contain("Camera caption");
            return;
        }

        fallbackRunner.Arguments.Should().ContainInOrder("-itsoffset", "1", "-i");
        fallbackRunner.Arguments.Should().ContainInOrder("-map", "1:0", "-c:s", "mov_text");
        fallbackRunner.Arguments.Should().ContainInOrder("-t", "2", "-c:v", "mpeg4");
    }

    [Fact]
    public async Task WindowsNativeVideoAdapter_ExportsAFramePackageOnWindows()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var presentation = Presentation.CreateEmpty();
        presentation.Slides.Add(new Slide());
        var package = PresentationVideoFramePackageExecutor.BuildPackage(
            presentation,
            new PresentationVideoExportRequest(SecondsPerSlide: 0.2),
            static (_, _, _, _) => TinyPng);
        var capability = new LinuxVideoEncoderCapability(
            CanEncodeMp4: true,
            ExecutablePath: WindowsNativeVideoExportAdapter.ExecutablePath,
            EncoderName: "Windows MediaComposition",
            CanCaptureNarration: true,
            Reason: "test");
        var adapter = new WindowsNativeVideoExportAdapter(capability);
        using var temporaryDirectory = new TestTemporaryDirectory("freep-native-video-test-");
        var outputPath = Path.Combine(temporaryDirectory.Path, "video.mp4");
        var narrationOutputPath = Path.Combine(temporaryDirectory.Path, "narration-video.mp4");
        var cameraOutputPath = Path.Combine(temporaryDirectory.Path, "camera-video.mp4");

        {
            var result = await adapter.ExportAsync(package, outputPath);

            if (!result.Succeeded)
                throw new Xunit.Sdk.XunitException(
                    $"Native export failed: canceled={result.Canceled}; bytes={result.ByteCount}; " +
                    $"encoder=[{result.EncoderName}]; reason=[{result.FailureReason}].");
            result.ByteCount.Should().BeGreaterThan(0);
            File.Exists(outputPath).Should().BeTrue();

            var narrationBytes = BuildPcmWav(durationMs: 200);
            var narrationArtifact = new PresentationRecordingMediaArtifact(
                PresentationRecordingMediaArtifactKind.NarrationAudio,
                SlideIndex: 0,
                SuggestedFileName: "narration.wav",
                ContentType: "audio/wav",
                PackagePath: "ppt/media/freep-recordings/test/narration.wav",
                ContentLengthBytes: narrationBytes.LongLength,
                ContentSha256: "test-narration",
                DurationMs: 200,
                CapturedByHost: "test",
                StatusText: "captured",
                PayloadBytes: narrationBytes);
            var secondNarrationBytes = BuildPcmWav(durationMs: 100);
            var secondNarrationArtifact = new PresentationRecordingMediaArtifact(
                PresentationRecordingMediaArtifactKind.NarrationAudio,
                SlideIndex: 1,
                SuggestedFileName: "narration-2.wav",
                ContentType: "audio/wav",
                PackagePath: "ppt/media/freep-recordings/test/narration-2.wav",
                ContentLengthBytes: secondNarrationBytes.LongLength,
                ContentSha256: "test-narration-2",
                DurationMs: 100,
                CapturedByHost: "test",
                StatusText: "captured",
                PayloadBytes: secondNarrationBytes);
            var narrationPackage = PresentationVideoFramePackageExecutor.BuildPackage(
                presentation,
                new PresentationVideoExportRequest(SecondsPerSlide: 0.2, IncludeNarration: true),
                static (_, _, _, _) => TinyPng);
            var narrationResult = await adapter.ExportAsync(
                narrationPackage,
                narrationOutputPath,
                CancellationToken.None,
                [narrationArtifact, secondNarrationArtifact]);
            if (!narrationResult.Succeeded)
                throw new Xunit.Sdk.XunitException(
                    $"Native narration export failed: canceled={narrationResult.Canceled}; " +
                    $"reason=[{narrationResult.FailureReason}].");
            narrationResult.ByteCount.Should().BeGreaterThan(0);
            File.Exists(narrationOutputPath).Should().BeTrue();

            var cameraBytes = await File.ReadAllBytesAsync(outputPath);
            var cameraArtifact = new PresentationRecordingMediaArtifact(
                PresentationRecordingMediaArtifactKind.CameraVideo,
                SlideIndex: 0,
                SuggestedFileName: "camera.mp4",
                ContentType: "video/mp4",
                PackagePath: "ppt/media/freep-recordings/test/camera.mp4",
                ContentLengthBytes: cameraBytes.LongLength,
                ContentSha256: "test-camera",
                DurationMs: 200,
                CapturedByHost: "test",
                StatusText: "captured",
                PayloadBytes: cameraBytes);
            var cameraResult = await adapter.ExportAsync(
                package,
                cameraOutputPath,
                CancellationToken.None,
                [cameraArtifact]);
            if (!cameraResult.Succeeded)
                throw new Xunit.Sdk.XunitException(
                    $"Native camera overlay export failed: canceled={cameraResult.Canceled}; " +
                    $"reason=[{cameraResult.FailureReason}].");
            cameraResult.ByteCount.Should().BeGreaterThan(0);
            File.Exists(cameraOutputPath).Should().BeTrue();
        }
    }

    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    private static byte[] BuildPcmWav(int durationMs)
    {
        const int sampleRate = 8000;
        const short channels = 1;
        const short bitsPerSample = 16;
        var sampleCount = sampleRate * durationMs / 1000;
        var dataLength = sampleCount * channels * (bitsPerSample / 8);
        var wav = new byte[44 + dataLength];
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(4), (uint)(wav.Length - 8));
        "WAVE"u8.CopyTo(wav.AsSpan(8));
        "fmt "u8.CopyTo(wav.AsSpan(12));
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(22), (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(28), sampleRate * channels * (bitsPerSample / 8));
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(32), (ushort)(channels * (bitsPerSample / 8)));
        BinaryPrimitives.WriteUInt16LittleEndian(wav.AsSpan(34), (ushort)bitsPerSample);
        "data"u8.CopyTo(wav.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(40), (uint)dataLength);
        return wav;
    }

    private sealed class CapturingVideoProcessRunner : IProcessRunner
    {
        public List<string> Arguments { get; } = [];

        public Task<ProcessResult> RunAsync(
            ProcessInvocation invocation,
            CancellationToken cancellationToken = default)
        {
            Arguments.AddRange(invocation.Arguments);
            File.WriteAllBytes(
                invocation.Arguments[^1],
                Encoding.ASCII.GetBytes("0000ftyp0000moov0000mdat"));
            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty));
        }
    }

    private sealed class FakeWindowsRecordingDeviceCatalog(
        params SlideShowRecordingCaptureDeviceDescriptor[] devices) : IWindowsRecordingDeviceCatalog
    {
        public IReadOnlyList<SlideShowRecordingCaptureDeviceDescriptor> EnumerateDevices() => devices;
    }

    private sealed class ThrowingWindowsRecordingDeviceCatalog : IWindowsRecordingDeviceCatalog
    {
        public IReadOnlyList<SlideShowRecordingCaptureDeviceDescriptor> EnumerateDevices() =>
            throw new InvalidOperationException("device catalog failed");
    }
}
