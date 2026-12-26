using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Free.Shared.IO;
using Free.Shared.Shell;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

public sealed record PresentationVideoFramePackagePlan(
    PresentationVideoExportPlan ExportPlan,
    string ContentType,
    string DefaultExtensionWithDot,
    bool CanBuildPackage,
    IReadOnlyList<string> DeferredCapabilities,
    string? DisabledReason);

public enum PresentationVideoExportHandoffStatus
{
    EncoderInputPackageReadyHostDeferred,
    HostEncoderReady,
    NoSlides,
}

public sealed record PresentationVideoExportHandoffHostCapabilities(
    string HostName,
    bool CanEncodeMp4,
    bool CanCaptureNarration,
    bool CanCaptureCameraAndMedia,
    string UnavailableReason,
    bool CanMuxTimedCaptions = false)
{
    public static PresentationVideoExportHandoffHostCapabilities Deferred(string hostName, string unavailableReason) =>
        new(hostName, CanEncodeMp4: false, CanCaptureNarration: false, CanCaptureCameraAndMedia: false, unavailableReason, CanMuxTimedCaptions: false);
}

public sealed record PresentationVideoExportCapabilityPlan(
    string Name,
    bool IsAvailable,
    bool IsDeferred,
    string StatusText);

/// <summary>Caption muxing is optional and must not disable ordinary MP4 export.</summary>
public static class PresentationVideoCaptionPreflight
{
    public const string UnavailableReason =
        "Timed caption export requires an available ffmpeg caption muxer. Install ffmpeg or export without captions.";

    public static string? GetFailureReason(bool canMuxTimedCaptions, bool hasCaptionTracks) =>
        hasCaptionTracks && !canMuxTimedCaptions ? UnavailableReason : null;
}

public sealed record PresentationVideoExportHandoffPlan(
    PresentationVideoFramePackagePlan PackagePlan,
    PresentationVideoExportHandoffHostCapabilities HostCapabilities,
    PresentationVideoExportHandoffStatus Status,
    bool IsFramePackageReady,
    bool RequiresHostEncoder,
    bool CanOpenHostEncoder,
    bool Mp4EncoderDeferredByHost,
    string StatusText,
    string Reason,
    IReadOnlyList<PresentationVideoExportCapabilityPlan> Capabilities);

public sealed record PresentationVideoFramePackageFrame(
    int SegmentIndex,
    int SlideIndex,
    int SlideNumber,
    string SlideTitle,
    string FileName,
    long ByteCount,
    int WidthPx,
    int HeightPx,
    TimeSpan StartTime,
    TimeSpan Duration,
    PresentationVideoTimingSource TimingSource);

public sealed record PresentationVideoFramePackage(
    PresentationVideoFramePackagePlan Plan,
    IReadOnlyList<PresentationVideoFramePackageFrame> Frames,
    byte[] Bytes)
{
    public IReadOnlyList<string> TimelineDiagnostics { get; init; } = [];
}

public sealed record PresentationVideoFramePackageArtifact(
    PresentationVideoFramePackage Package,
    IReadOnlyList<string> ImageDiagnostics);

public sealed record PresentationVideoFramePackageValidation(
    int ByteCount,
    bool HasBytes,
    bool HasZipContainer,
    bool HasManifest,
    bool HasEncoderDeferredMarker,
    int ExpectedFrameCount,
    int ManifestFrameCount,
    int ZipFrameEntryCount,
    bool FrameCountMatchesPackage,
    bool ContentTypeIsZip,
    bool ExtensionIsZip,
    bool PlanCanBuildPackage,
    bool IsValid,
    string? FailureReason);

public sealed record PresentationVideoFramePackageExecutionDescriptor(
    PresentationVideoFramePackagePlan PackagePlan,
    PresentationVideoExportHandoffPlan HandoffPlan,
    PresentationVideoFramePackageValidation Validation,
    string PackageKind,
    string ContentType,
    string DefaultExtensionWithDot,
    string SuggestedPackageName,
    int FrameCount,
    int ByteCount,
    bool IsEncoderInputPackage,
    bool CanMaterialize,
    string? DisabledReason);

public sealed record PresentationVideoFramePackageMaterializationResult(
    PresentationVideoFramePackageExecutionDescriptor Descriptor,
    string TargetPath,
    bool Succeeded,
    string? FailureReason);

/// <summary>
/// Shared video encoder-input execution for FreeP. Hosts provide only a slide PNG renderer;
/// range, quality, timing, metadata, and the MP4-deferred boundary stay in the presentation layer.
/// </summary>
public static class PresentationVideoFramePackageExecutor
{
    /// <summary>
    /// Maximum size of an in-memory encoder-input ZIP, including its manifest and ZIP headers.
    /// Larger packages are rejected rather than allocating unbounded frame and archive buffers.
    /// </summary>
    public const int MaxPackageBytes = 128 * 1024 * 1024;

    public const string PackageContentType = "application/zip";
    public const string PackageExtension = ".zip";
    public const string EncoderInputPackageKind = "FreePVideoEncoderInputPackage";
    public const string EncoderDeferred = nameof(EncoderDeferred);
    public const string Mp4EncoderDeferred = nameof(Mp4EncoderDeferred);
    public const string NarrationCaptureDeferred = nameof(NarrationCaptureDeferred);
    public const string CameraCaptureDeferred = nameof(CameraCaptureDeferred);
    public const string MediaCaptureDeferred = nameof(MediaCaptureDeferred);
    public const string EncoderDeferredReason =
        "Video frame package execution is available; MP4 encoding, narration, camera, and media capture execution are deferred.";
    public const string HostEncoderDeferredReason =
        "Video frame package is ready for host handoff; MP4 encoder integration is deferred by this host.";
    public const string HostEncoderReadyStatus =
        "Video frame package is ready for host MP4 encoder handoff.";
    public const string InvalidPackageReason =
        "Video encoder-input handoff requires a valid ZIP package.";

    private static readonly DateTimeOffset DeterministicZipTimestamp = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        WriteIndented = true,
    };

    private static readonly PresentationVideoExportHandoffHostCapabilities DefaultHostCapabilities =
        PresentationVideoExportHandoffHostCapabilities.Deferred("Host video export host", HostEncoderDeferredReason);

    public static PresentationVideoFramePackagePlan BuildPackagePlan(
        PresentationVideoExportRequest? request,
        int slideCount)
    {
        var exportPlan = PresentationExportPlanner.BuildVideoExportPlan(request, slideCount);
        return BuildPackagePlan(exportPlan);
    }

    public static PresentationVideoFramePackagePlan BuildPackagePlan(
        PresentationVideoExportRequest? request,
        Presentation presentation,
        PresentationVideoExportHandoffHostCapabilities? hostCapabilities = null)
    {
        ArgumentNullException.ThrowIfNull(presentation);

        var exportPlan = PresentationExportPlanner.BuildVideoExportPlan(
            request,
            presentation,
            hostCapabilities);
        return BuildPackagePlan(exportPlan);
    }

    public static PresentationVideoFramePackage BuildPackage(
        Presentation presentation,
        PresentationVideoExportRequest? request,
        PresentationSlideImageRenderer renderSlideToPng,
        PresentationVideoExportHandoffHostCapabilities? hostCapabilities = null,
        Func<byte[], byte[], double, byte[]>? renderFade = null,
        PresentationVideoTransitionComposer? renderTransition = null,
        CancellationToken cancellationToken = default,
        IPresentationVideoShapeAnimationRenderer? renderShapes = null)
        => BuildPackageWithLimit(MaxPackageBytes, presentation, request, renderSlideToPng,
            hostCapabilities, renderFade, renderTransition, cancellationToken, renderShapes);

    internal static PresentationVideoFramePackage BuildPackageWithLimit(
        int maxPackageBytes,
        Presentation presentation,
        PresentationVideoExportRequest? request,
        PresentationSlideImageRenderer renderSlideToPng,
        PresentationVideoExportHandoffHostCapabilities? hostCapabilities = null,
        Func<byte[], byte[], double, byte[]>? renderFade = null,
        PresentationVideoTransitionComposer? renderTransition = null,
        CancellationToken cancellationToken = default,
        IPresentationVideoShapeAnimationRenderer? renderShapes = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPackageBytes);
        ArgumentNullException.ThrowIfNull(presentation);
        ArgumentNullException.ThrowIfNull(renderSlideToPng);

        var plan = BuildPackagePlan(request, presentation, hostCapabilities);
        if (!plan.CanBuildPackage)
            return new PresentationVideoFramePackage(plan, [], []);

        var storyboard = plan.ExportPlan.Storyboard;
        var frameDigits = Math.Max(4, storyboard.Segments.Count.ToString().Length);
        var slideDigits = Math.Max(2, presentation.Slides.Count.ToString().Length);
        var frames = new List<PresentationVideoFramePackageFrame>(storyboard.Segments.Count);
        // The manifest needs rendered byte counts, but must precede frames in the archive.
        // Stage only the frame payloads, not the renderer's individual image arrays.
        using var frameData = new PackageSizeLimitedStream(maxPackageBytes);
        byte[]? previous = null;
        var morphPlans = new PresentationVideoMorphPlan?[storyboard.Segments.Count];
        var morphFallbacks = new bool[storyboard.Segments.Count];
        var transitions = storyboard.Segments.Select((segment, index) =>
        {
            if (index == 0 || segment.Duration <= TimeSpan.Zero) return null;
            var transition = presentation.Slides[segment.SlideIndex].Transition;
            if (transition?.Kind == TransitionKind.Morph)
            {
                if (transition.DurationMs <= 0) return null;
                morphFallbacks[index] = true;
                if (renderShapes is null) return null;
                var sourceIndex = storyboard.Segments[index - 1].SlideIndex;
                var morph = PresentationVideoMorphPlanner.Plan(transition,
                    presentation.Slides[sourceIndex], presentation.Slides[segment.SlideIndex]);
                if (morph is null) return null;

                // Exact PNG equality is intentionally conservative: it also checks
                // backgrounds, inherited content, object appearance and painter order.
                cancellationToken.ThrowIfCancellationRequested();
                var source = renderShapes.RenderSlide(presentation, sourceIndex,
                    storyboard.OutputWidthPx, storyboard.OutputHeightPx, []);
                var start = renderShapes.RenderSlide(presentation, morph.UsesSourceSceneAt(0) ? sourceIndex : segment.SlideIndex,
                    storyboard.OutputWidthPx, storyboard.OutputHeightPx, morph.Sample(0));
                if (morph.IsMixed)
                {
                    var outgoing = renderShapes.RenderSlide(presentation, sourceIndex,
                        storyboard.OutputWidthPx, storyboard.OutputHeightPx, morph.SampleOutgoingHandoff());
                    var incoming = renderShapes.RenderSlide(presentation, segment.SlideIndex,
                        storyboard.OutputWidthPx, storyboard.OutputHeightPx, morph.Sample(0.5));
                    var end = renderShapes.RenderSlide(presentation, segment.SlideIndex,
                        storyboard.OutputWidthPx, storyboard.OutputHeightPx, morph.Sample(1));
                    var target = renderShapes.RenderSlide(presentation, segment.SlideIndex,
                        storyboard.OutputWidthPx, storyboard.OutputHeightPx, []);
                    if (outgoing.Length == 0 || !outgoing.AsSpan().SequenceEqual(incoming) || !end.AsSpan().SequenceEqual(target)) return null;
                }
                if (morph.UsesSourceScene)
                {
                    var end = renderShapes.RenderSlide(presentation, sourceIndex,
                        storyboard.OutputWidthPx, storyboard.OutputHeightPx, morph.Sample(1));
                    var target = renderShapes.RenderSlide(presentation, segment.SlideIndex,
                        storyboard.OutputWidthPx, storyboard.OutputHeightPx, []);
                    if (end.Length == 0 || !end.AsSpan().SequenceEqual(target)) return null;
                }
                if (source.Length == 0 || !source.AsSpan().SequenceEqual(start)) return null;
                // Compare the uncovered scene too: a difference hidden behind an
                // object at the start must not appear when that object moves.
                var sourceHidden = presentation.Slides[sourceIndex].Shapes.Select(s =>
                    new PresentationVideoShapeAnimationState(s.Id, 0, 0, 0, 1, 1)).ToArray();
                var targetHidden = presentation.Slides[segment.SlideIndex].Shapes.Select(s =>
                    new PresentationVideoShapeAnimationState(s.Id, 0, 0, 0, 1, 1)).ToArray();
                var sourceBase = renderShapes.RenderSlide(presentation, sourceIndex,
                    storyboard.OutputWidthPx, storyboard.OutputHeightPx, sourceHidden);
                var targetBase = renderShapes.RenderSlide(presentation, segment.SlideIndex,
                    storyboard.OutputWidthPx, storyboard.OutputHeightPx, targetHidden);
                if (sourceBase.Length == 0 || !sourceBase.AsSpan().SequenceEqual(targetBase)) return null;
                morphPlans[index] = morph;
                morphFallbacks[index] = false;
                return transition;
            }
            if (renderTransition is null && (renderFade is null || transition?.Kind != TransitionKind.Fade || transition.FadeThroughBlack))
                return null;
            return transition;
        }).ToArray();
        var requested = storyboard.Segments.Select((segment, index) =>
            transitions[index] is { } transition
                ? PresentationVideoFrameTimeline.Plan(transition, segment.Duration, PresentationVideoFrameTimeline.MaxTransitionSamplesPerSegment)
                    .Count(sample => sample.TransitionProgress.HasValue)
                : 0).ToArray();
        var diagnostics = new List<string>();
        for (int i = 0; i < morphFallbacks.Length; i++)
            if (morphFallbacks[i])
                diagnostics.Add($"Slide {storyboard.Segments[i].SlideNumber}: Morph scene unavailable or initial scene differs. Exporting the static slide.");
        var animationPlans = new PresentationVideoShapeAnimationPlan?[storyboard.Segments.Count];
        var animationWindows = new TimeSpan[storyboard.Segments.Count];
        var transitionWindows = new TimeSpan[storyboard.Segments.Count];
        var demands = new int[storyboard.Segments.Count * 2];
        for (int i = 0; i < storyboard.Segments.Count; i++)
        {
            var segment = storyboard.Segments[i];
            demands[2 * i] = requested[i];
            var slide = presentation.Slides[segment.SlideIndex];
            if (slide.Animations.Count == 0) continue;
            var transition = transitions[i];
            var transitionTicks = PresentationVideoFrameTimeline.Supports(transition?.Kind)
                ? Math.Min(segment.Duration.Ticks, Math.Max(0L, transition!.DurationMs) * TimeSpan.TicksPerMillisecond) : 0;
            transitionWindows[i] = TimeSpan.FromTicks(Math.Max(0, transitionTicks));
            animationWindows[i] = segment.Duration - transitionWindows[i];
            if (renderShapes is null || animationWindows[i] <= TimeSpan.Zero ||
                animationWindows[i].TotalMilliseconds > int.MaxValue ||
                presentation.SlideSizeCxEmu <= 0 || presentation.SlideSizeCyEmu <= 0)
            {
                diagnostics.Add($"Slide {segment.SlideNumber}: shape animation unavailable (renderer, time window or slide dimensions). Exporting the static slide.");
                continue;
            }
            int durationMs = Math.Max(1, (int)Math.Ceiling(animationWindows[i].TotalMilliseconds));
            var animation = PresentationVideoShapeAnimationPlanner.Plan(slide, durationMs,
                presentation.SlideSizeCxEmu / 9525d, presentation.SlideSizeCyEmu / 9525d,
                PresentationVideoShapeAnimationPlanner.MaxSamples, presentation);
            if (!animation.CanRender)
            {
                foreach (var diagnostic in animation.Diagnostics)
                    diagnostics.Add($"Slide {segment.SlideNumber}, shape {diagnostic.ShapeId}: {diagnostic.Reason} Exporting the static slide.");
                continue;
            }
            animationPlans[i] = animation;
            demands[2 * i + 1] = Math.Max(0, animation.SampleOffsetsMs.Count - 1);
        }
        var allocation = PresentationVideoFrameTimeline.AllocateBudget(demands, PresentationVideoFrameTimeline.MaxExtraSamplesPerPackage);
        var allocated = Enumerable.Range(0, requested.Length).Select(i => allocation[2 * i]).ToArray();
        for (var i = 0; i < requested.Length; i++)
            if (allocated[i] < requested[i])
                diagnostics.Add($"Slide {storyboard.Segments[i].SlideNumber}: video transition reduced from {requested[i]} to {allocated[i]} samples by the package budget.");

        for (var index = 0; index < storyboard.Segments.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var segment = storyboard.Segments[index];
            if (animationPlans[index] is { } animation)
            {
                int budget = allocation[2 * index + 1] + 1;
                if (budget < animation.SampleOffsetsMs.Count)
                    animation = PresentationVideoShapeAnimationPlanner.Plan(presentation.Slides[segment.SlideIndex],
                        animation.DurationMs, presentation.SlideSizeCxEmu / 9525d,
                        presentation.SlideSizeCyEmu / 9525d, budget, presentation);
                if (!animation.CanRender)
                {
                    diagnostics.Add($"Slide {segment.SlideNumber}: shape animation exceeds the package sample budget. Exporting the static slide.");
                }
                else
                {
                    int frameCheckpoint = frames.Count;
                    long dataCheckpoint = frameData.Position;
                    try
                    {
                        byte[] RenderState(int ms)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var result = renderShapes!.RenderSlide(presentation, segment.SlideIndex,
                                storyboard.OutputWidthPx, storyboard.OutputHeightPx, animation.SampleAt(ms));
                            if (result.Length == 0) throw new InvalidOperationException("Video shape renderer returned no bytes.");
                            return result;
                        }
                        var initial = RenderState(0);
                        var animatedTransition = transitions[index];
                        if (transitionWindows[index] > TimeSpan.Zero)
                        {
                            var animatedPlayback = SlideShowPlaybackPlanner.PlanTransition(presentation,
                                presentation.Slides[segment.SlideIndex], animatedTransition!);
                            var frame = PresentationVideoTransitionFrame.Create(animatedTransition!, animatedPlayback);
                            foreach (var sample in PresentationVideoFrameTimeline.Plan(animatedTransition, transitionWindows[index], allocated[index]))
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                var image = sample.TransitionProgress is double progress
                                    ? renderTransition is not null
                                        ? renderTransition(previous!, initial, frame with { Progress = progress })
                                        : renderFade!(previous!, initial, progress)
                                    : initial;
                                AddFrame(image, sample.Offset, sample.Duration);
                            }
                        }
                        foreach (var sample in PresentationVideoAnimationTimeline.Samples(animation, animationWindows[index]))
                            AddFrame(sample.Offset == TimeSpan.Zero ? initial : RenderState(
                                (int)(sample.Offset.Ticks / TimeSpan.TicksPerMillisecond)),
                                transitionWindows[index] + sample.Offset, sample.Duration);
                        previous = RenderState(animation.DurationMs);
                        continue;
                    }
                    catch (PresentationVideoCharacterMeasurementException ex)
                    {
                        frames.RemoveRange(frameCheckpoint, frames.Count - frameCheckpoint);
                        frameData.SetLength(dataCheckpoint);
                        frameData.Position = dataCheckpoint;
                        diagnostics.Add($"Slide {segment.SlideNumber}: {ex.Message} Exporting the static slide.");
                    }
                }
            }
            var bytes = renderSlideToPng(
                presentation,
                segment.SlideIndex,
                storyboard.OutputWidthPx,
                storyboard.OutputHeightPx);
            if (bytes.Length == 0)
                throw new InvalidOperationException($"Video frame renderer returned no bytes for slide {segment.SlideNumber}.");

            var transition = transitions[index];
            var playback = transition is not null && PresentationVideoFrameTimeline.Supports(transition.Kind)
                ? SlideShowPlaybackPlanner.PlanTransition(presentation, presentation.Slides[segment.SlideIndex], transition)
                : null;
            var transitionFrame = playback is not null ? PresentationVideoTransitionFrame.Create(transition!, playback) : null;
            var samples = segment.Duration > TimeSpan.Zero
                ? PresentationVideoFrameTimeline.Plan(transition, segment.Duration, allocated[index])
                : new[] { new PresentationVideoTimelineSample(TimeSpan.Zero, segment.Duration, null) };
            foreach (var sample in samples)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var image = sample.TransitionProgress is double progress
                    ? morphPlans[index] is { } morph
                        ? renderShapes!.RenderSlide(presentation, morph.UsesSourceSceneAt(progress)
                                ? storyboard.Segments[index - 1].SlideIndex : segment.SlideIndex,
                            storyboard.OutputWidthPx, storyboard.OutputHeightPx, morph.Sample(progress))
                        : renderTransition is not null
                        ? renderTransition(previous!, bytes, transitionFrame! with { Progress = progress })
                        : renderFade!(previous!, bytes, progress)
                    : bytes;
                AddFrame(image, sample.Offset, sample.Duration);
            }
            previous = bytes;

            void AddFrame(byte[] image, TimeSpan offset, TimeSpan duration)
            {
                if (image.Length == 0) throw new InvalidOperationException("Video timeline renderer returned an empty frame.");
                var frameIndex = frames.Count;
                var fileName =
                    $"frames/slide-{segment.SlideNumber.ToString($"D{slideDigits}")}-frame-{(frameIndex + 1).ToString($"D{frameDigits}")}.png";
                var frame = new PresentationVideoFramePackageFrame(
                    index, segment.SlideIndex, segment.SlideNumber, segment.SlideTitle,
                    fileName, image.Length, storyboard.OutputWidthPx, storyboard.OutputHeightPx,
                    segment.StartTime + offset, duration, segment.TimingSource);
                frames.Add(frame);
                frameData.Write(image, 0, image.Length);
            }
        }

        using var stream = new PackageSizeLimitedStream(maxPackageBytes);
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteTextEntry(archive, "manifest.json", JsonSerializer.Serialize(BuildManifest(plan, frames), ManifestJsonOptions));
            WriteTextEntry(archive, "encoder-deferred.txt", EncoderDeferredReason);
            var offset = 0;
            foreach (var frame in frames)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var length = checked((int)frame.ByteCount);
                WriteBytesEntry(archive, frame.FileName, frameData.GetBuffer().AsSpan(offset, length));
                offset = checked(offset + length);
            }
        }
        return new PresentationVideoFramePackage(plan, frames, stream.ToArray()) { TimelineDiagnostics = diagnostics };
    }

    internal sealed class PackageSizeLimitedStream(int limit) : MemoryStream
    {
        private void EnsureBoundedCapacity(long length)
        {
            if (length > limit)
                throw new InvalidOperationException($"Video frame package exceeds the {limit} byte limit.");
            if (length > base.Capacity)
                base.Capacity = (int)Math.Min(limit, Math.Max(length, Math.Max(256L, base.Capacity * 2L)));
        }

        public override int Capacity
        {
            get => base.Capacity;
            set
            {
                if (value > limit)
                    throw new InvalidOperationException($"Video frame package exceeds the {limit} byte limit.");
                base.Capacity = value;
            }
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            EnsureBoundedCapacity(checked(Position + count));
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            EnsureBoundedCapacity(checked(Position + buffer.Length));
            base.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            EnsureBoundedCapacity(checked(Position + 1));
            base.WriteByte(value);
        }

        public override void SetLength(long value)
        {
            EnsureBoundedCapacity(value);
            base.SetLength(value);
        }
    }

    public static PresentationVideoFramePackageArtifact BuildPackageWithDiagnostics(
        Presentation presentation,
        PresentationVideoExportRequest? request,
        PresentationSlideImageRenderer renderSlideToPng,
        PresentationVideoExportHandoffHostCapabilities? hostCapabilities = null,
        Func<byte[], byte[], double, byte[]>? renderFade = null,
        PresentationVideoTransitionComposer? renderTransition = null,
        CancellationToken cancellationToken = default,
        IPresentationVideoShapeAnimationRenderer? renderShapes = null)
    {
        var imageDiagnostics = new List<string>();
        using var capture = SlideImageRenderDiagnostics.Capture(imageDiagnostics);
        var package = BuildPackage(presentation, request, renderSlideToPng, hostCapabilities, renderFade, renderTransition, cancellationToken, renderShapes);
        imageDiagnostics.AddRange(package.TimelineDiagnostics);
        return new PresentationVideoFramePackageArtifact(package, imageDiagnostics);
    }

    public static PresentationVideoExportHandoffPlan BuildHandoffPlan(
        PresentationVideoFramePackagePlan packagePlan,
        PresentationVideoExportHandoffHostCapabilities hostCapabilities)
    {
        ArgumentNullException.ThrowIfNull(packagePlan);
        ArgumentNullException.ThrowIfNull(hostCapabilities);

        var noSlides = !packagePlan.CanBuildPackage;
        var canOpenHostEncoder = packagePlan.CanBuildPackage && hostCapabilities.CanEncodeMp4;
        var status = noSlides
            ? PresentationVideoExportHandoffStatus.NoSlides
            : canOpenHostEncoder
                ? PresentationVideoExportHandoffStatus.HostEncoderReady
                : PresentationVideoExportHandoffStatus.EncoderInputPackageReadyHostDeferred;
        var reason = status switch
        {
            PresentationVideoExportHandoffStatus.NoSlides =>
                packagePlan.DisabledReason ?? "Video export requires at least one slide.",
            PresentationVideoExportHandoffStatus.HostEncoderReady => HostEncoderReadyStatus,
            _ => string.IsNullOrWhiteSpace(hostCapabilities.UnavailableReason)
                ? HostEncoderDeferredReason
                : hostCapabilities.UnavailableReason,
        };

        return new PresentationVideoExportHandoffPlan(
            packagePlan,
            hostCapabilities,
            status,
            IsFramePackageReady: packagePlan.CanBuildPackage,
            RequiresHostEncoder: packagePlan.CanBuildPackage,
            CanOpenHostEncoder: canOpenHostEncoder,
            Mp4EncoderDeferredByHost: packagePlan.CanBuildPackage && !hostCapabilities.CanEncodeMp4,
            FormatHandoffStatusText(status, hostCapabilities.HostName),
            reason,
            BuildCapabilityPlans(packagePlan, hostCapabilities));
    }

    public static PresentationVideoFramePackageValidation ValidatePackage(PresentationVideoFramePackage package)
    {
        ArgumentNullException.ThrowIfNull(package);

        var bytes = package.Bytes;
        var expectedFrameCount = package.Frames.Count;
        var hasBytes = bytes.Length > 0;
        var hasZipContainer = false;
        var hasManifest = false;
        var hasEncoderDeferredMarker = false;
        var manifestFrameCount = -1;
        var zipFrameEntryCount = 0;
        string? zipFailureReason = null;

        if (hasBytes)
        {
            try
            {
                using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
                hasZipContainer = true;
                hasManifest = archive.GetEntry("manifest.json") is not null;
                hasEncoderDeferredMarker = EntryContains(archive.GetEntry("encoder-deferred.txt"), "MP4 encoding");
                zipFrameEntryCount = archive.Entries.Count(entry =>
                    entry.FullName.StartsWith("frames/", StringComparison.Ordinal) &&
                    entry.FullName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) &&
                    entry.Length > 0);
                manifestFrameCount = CountManifestFrames(archive.GetEntry("manifest.json"));
            }
            catch (InvalidDataException)
            {
                zipFailureReason = "Video encoder-input package is not a valid ZIP archive.";
            }
        }

        var frameCountMatchesPackage =
            expectedFrameCount > 0 &&
            manifestFrameCount == expectedFrameCount &&
            zipFrameEntryCount == expectedFrameCount;
        var contentTypeIsZip = string.Equals(package.Plan.ContentType, PackageContentType, StringComparison.OrdinalIgnoreCase);
        var extensionIsZip = string.Equals(package.Plan.DefaultExtensionWithDot, PackageExtension, StringComparison.OrdinalIgnoreCase);
        var planCanBuild = package.Plan.CanBuildPackage && expectedFrameCount > 0;
        var failureReason =
            !planCanBuild ? package.Plan.DisabledReason ?? "Video encoder-input package requires at least one frame." :
            !hasBytes ? "Video encoder-input package contains no bytes." :
            !hasZipContainer ? zipFailureReason ?? "Video encoder-input package is not a valid ZIP archive." :
            !contentTypeIsZip ? "Video encoder-input package content type must be application/zip." :
            !extensionIsZip ? "Video encoder-input package extension must be .zip." :
            !hasManifest ? "Video encoder-input package is missing manifest.json." :
            !hasEncoderDeferredMarker ? "Video encoder-input package is missing encoder-deferred.txt." :
            !frameCountMatchesPackage ? "Video encoder-input package frame counts do not match the manifest and ZIP entries." :
            null;

        return new PresentationVideoFramePackageValidation(
            bytes.Length,
            hasBytes,
            hasZipContainer,
            hasManifest,
            hasEncoderDeferredMarker,
            expectedFrameCount,
            manifestFrameCount,
            zipFrameEntryCount,
            frameCountMatchesPackage,
            contentTypeIsZip,
            extensionIsZip,
            planCanBuild,
            failureReason is null,
            failureReason);
    }

    public static PresentationVideoFramePackageExecutionDescriptor BuildExecutionDescriptor(
        PresentationVideoFramePackage package,
        PresentationVideoExportHandoffHostCapabilities? hostCapabilities = null,
        string? suggestedBaseFileName = null)
    {
        ArgumentNullException.ThrowIfNull(package);

        var handoffPlan = BuildHandoffPlan(package.Plan, hostCapabilities ?? DefaultHostCapabilities);
        var validation = ValidatePackage(package);
        var isEncoderInputPackage = validation.IsValid &&
            string.Equals(package.Plan.ContentType, PackageContentType, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(package.Plan.DefaultExtensionWithDot, PackageExtension, StringComparison.OrdinalIgnoreCase);
        var disabledReason = isEncoderInputPackage ? null : validation.FailureReason ?? InvalidPackageReason;

        return new PresentationVideoFramePackageExecutionDescriptor(
            package.Plan,
            handoffPlan,
            validation,
            EncoderInputPackageKind,
            package.Plan.ContentType,
            package.Plan.DefaultExtensionWithDot,
            BuildSuggestedPackageName(suggestedBaseFileName),
            package.Frames.Count,
            validation.ByteCount,
            isEncoderInputPackage,
            isEncoderInputPackage,
            disabledReason);
    }

    public static PresentationVideoFramePackageMaterializationResult MaterializePackageForHandoff(
        PresentationVideoFramePackage package,
        string targetPath,
        PresentationVideoExportHandoffHostCapabilities? hostCapabilities = null,
        string? suggestedBaseFileName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        var descriptor = BuildExecutionDescriptor(package, hostCapabilities, suggestedBaseFileName);
        if (!descriptor.CanMaterialize)
        {
            return new PresentationVideoFramePackageMaterializationResult(
                descriptor,
                targetPath,
                Succeeded: false,
                descriptor.DisabledReason);
        }

        AtomicFileWriter.WriteAllBytes(targetPath, package.Bytes);
        return new PresentationVideoFramePackageMaterializationResult(
            descriptor,
            targetPath,
            Succeeded: true,
            FailureReason: null);
    }

    private static PresentationVideoFramePackagePlan BuildPackagePlan(PresentationVideoExportPlan exportPlan)
    {
        var canBuild = exportPlan.Storyboard.Segments.Count > 0;
        return new PresentationVideoFramePackagePlan(
            exportPlan,
            PackageContentType,
            PackageExtension,
            canBuild,
            [
                EncoderDeferred,
                Mp4EncoderDeferred,
                NarrationCaptureDeferred,
                CameraCaptureDeferred,
                MediaCaptureDeferred,
            ],
            canBuild ? null : "Video frame package requires at least one slide.");
    }

    private static string BuildSuggestedPackageName(string? suggestedBaseFileName)
    {
        var stem = OutputFileNameStemPolicy.Normalize(
            suggestedBaseFileName,
            fallback: "Presentation",
            invalidCharacterReplacement: '-');
        return $"{stem}-video-encoder-input{PackageExtension}";
    }

    private static IReadOnlyList<PresentationVideoExportCapabilityPlan> BuildCapabilityPlans(
        PresentationVideoFramePackagePlan packagePlan,
        PresentationVideoExportHandoffHostCapabilities hostCapabilities)
    {
        var framePackageStatus = packagePlan.CanBuildPackage
            ? "Encoder input frame package can be built."
            : packagePlan.DisabledReason ?? "Video frame package requires at least one slide.";
        return
        [
            new("Frame package", packagePlan.CanBuildPackage, IsDeferred: false, framePackageStatus),
            BuildHostCapability("MP4 encoder", hostCapabilities.CanEncodeMp4, hostCapabilities.UnavailableReason),
            BuildHostCapability("Narration capture", hostCapabilities.CanCaptureNarration, hostCapabilities.UnavailableReason),
            BuildHostCapability("Camera and media capture", hostCapabilities.CanCaptureCameraAndMedia, hostCapabilities.UnavailableReason),
            BuildHostCapability(
                "Timed captions",
                hostCapabilities.CanMuxTimedCaptions,
                PresentationVideoCaptionPreflight.UnavailableReason),
        ];
    }

    private static PresentationVideoExportCapabilityPlan BuildHostCapability(
        string name,
        bool isAvailable,
        string unavailableReason) =>
        new(
            name,
            isAvailable,
            IsDeferred: !isAvailable,
            isAvailable ? $"{name} available through host adapter." : unavailableReason);

    private static string FormatHandoffStatusText(
        PresentationVideoExportHandoffStatus status,
        string hostName) =>
        status switch
        {
            PresentationVideoExportHandoffStatus.NoSlides => "Video export requires at least one slide.",
            PresentationVideoExportHandoffStatus.HostEncoderReady => $"{hostName}: host MP4 encoder ready",
            _ => $"{hostName}: MP4 encoder deferred; frame package ready",
        };

    private static PresentationVideoFramePackageManifest BuildManifest(
        PresentationVideoFramePackagePlan plan,
        IReadOnlyList<PresentationVideoFramePackageFrame> frames)
    {
        var export = plan.ExportPlan;
        var storyboard = export.Storyboard;
        return new PresentationVideoFramePackageManifest(
            PackageKind: EncoderInputPackageKind,
            PackageStatus: "EncoderInputPackageBuilt",
            DeferredCapabilities: plan.DeferredCapabilities,
            EncoderDeferredReason,
            ExportCommandId: export.CommandId,
            Mp4ExportPlanImplemented: export.IsImplemented,
            Mp4ExportCanExecute: export.CanExecute,
            Mp4ExportDisabledReason: export.DisabledReason,
            SlideRange: new PresentationVideoFramePackageRangeManifest(
                export.SlideRange.Kind.ToString(),
                export.SlideRange.DisplayName,
                export.SlideRange.SlideNumbers),
            Quality: new PresentationVideoFramePackageQualityManifest(
                export.Quality.Quality.ToString(),
                export.Quality.DisplayName,
                storyboard.OutputWidthPx,
                storyboard.OutputHeightPx,
                storyboard.PixelsPerSecondHint,
                storyboard.FrameRateHint),
            SecondsPerSlide: export.SecondsPerSlide,
            UseRecordedTimings: export.UseRecordedTimings,
            IncludeNarrationIntent: export.IncludeNarration,
            TotalDuration: storyboard.TotalDuration,
            Frames: frames.Select(frame => new PresentationVideoFramePackageFrameManifest(
                frame.SegmentIndex,
                frame.SlideIndex,
                frame.SlideNumber,
                frame.SlideTitle,
                frame.FileName,
                frame.ByteCount,
                frame.WidthPx,
                frame.HeightPx,
                frame.StartTime,
                frame.Duration,
                frame.TimingSource.ToString())).ToArray());
    }

    private static void WriteTextEntry(ZipArchive archive, string name, string text) =>
        WriteBytesEntry(archive, name, Encoding.UTF8.GetBytes(text));

    private static void WriteBytesEntry(ZipArchive archive, string name, ReadOnlySpan<byte> bytes)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.NoCompression);
        entry.LastWriteTime = DeterministicZipTimestamp;
        using var entryStream = entry.Open();
        entryStream.Write(bytes);
    }

    private static bool EntryContains(ZipArchiveEntry? entry, string marker)
    {
        if (entry is null)
            return false;

        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Contains(marker, StringComparison.Ordinal);
    }

    private static int CountManifestFrames(ZipArchiveEntry? entry)
    {
        if (entry is null)
            return -1;

        try
        {
            using var stream = entry.Open();
            using var document = JsonDocument.Parse(stream);
            return document.RootElement.TryGetProperty("Frames", out var frames) &&
                frames.ValueKind == JsonValueKind.Array
                    ? frames.GetArrayLength()
                    : -1;
        }
        catch (JsonException)
        {
            return -1;
        }
    }

    private sealed record PresentationVideoFramePackageManifest(
        string PackageKind,
        string PackageStatus,
        IReadOnlyList<string> DeferredCapabilities,
        string EncoderDeferredReason,
        string ExportCommandId,
        bool Mp4ExportPlanImplemented,
        bool Mp4ExportCanExecute,
        string? Mp4ExportDisabledReason,
        PresentationVideoFramePackageRangeManifest SlideRange,
        PresentationVideoFramePackageQualityManifest Quality,
        double SecondsPerSlide,
        bool UseRecordedTimings,
        bool IncludeNarrationIntent,
        TimeSpan TotalDuration,
        IReadOnlyList<PresentationVideoFramePackageFrameManifest> Frames);

    private sealed record PresentationVideoFramePackageRangeManifest(
        string Kind,
        string DisplayName,
        IReadOnlyList<int> SlideNumbers);

    private sealed record PresentationVideoFramePackageQualityManifest(
        string Quality,
        string DisplayName,
        int WidthPx,
        int HeightPx,
        int PixelsPerSecondHint,
        double FrameRateHint);

    private sealed record PresentationVideoFramePackageFrameManifest(
        int SegmentIndex,
        int SlideIndex,
        int SlideNumber,
        string SlideTitle,
        string FileName,
        long ByteCount,
        int WidthPx,
        int HeightPx,
        TimeSpan StartTime,
        TimeSpan Duration,
        string TimingSource);
}
