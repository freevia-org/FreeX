using System.IO.Compression;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationVideoAnimationExportTests
{
    [Fact]
    public void CharacterMeasurementFailureDiscardsPartialFramesAndExportsStaticSlide()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Clear();
        var shape = new SlideShape { Id = 7 };
        shape.Text = "ABCD";
        slide.Shapes.Add(shape);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 7, CharacterRangeStart = 0, CharacterRangeEnd = 1,
            Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade, DurationMs = 1000
        });
        var renderer = new FailingCharacterRenderer();
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
            new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, _, _, _) => [42], renderShapes: renderer);
        Assert.Equal(2, renderer.Calls);
        var frame = Assert.Single(package.Frames);
        Assert.Equal(TimeSpan.FromSeconds(2), frame.Duration);
        Assert.Contains(package.TimelineDiagnostics, d => d.Contains("Cannot measure") && d.Contains("static slide"));
        using var zip = new ZipArchive(new MemoryStream(package.Bytes));
        using var stream = zip.GetEntry(frame.FileName)!.Open();
        Assert.Equal(42, stream.ReadByte());
        Assert.Equal(-1, stream.ReadByte());
    }

    private sealed class FailingCharacterRenderer : IPresentationVideoShapeAnimationRenderer
    {
        public int Calls { get; private set; }
        public byte[] RenderSlide(Presentation presentation, int slideIndex, int width, int height,
            IReadOnlyList<PresentationVideoShapeAnimationState> states)
        {
            if (++Calls == 2) throw new PresentationVideoCharacterMeasurementException("Cannot measure character target.");
            return [11];
        }
    }

    [Fact]
    public void InheritedOperationsWithCollidingIdsDoNotReceiveSlideAnimation()
    {
        var deck = new Presentation();
        var master = new SlideMaster { Id = "master" };
        var layout = new SlideLayout { Id = "layout", MasterId = master.Id };
        var slide = new Slide { LayoutId = layout.Id };
        master.Placeholders.Add(new SlideShape { Id = 42 });
        layout.Placeholders.Add(new SlideShape { Id = 42 });
        slide.Shapes.Add(new SlideShape { Id = 42 });
        deck.Masters.Add(master);
        deck.Layouts.Add(layout);
        deck.Slides.Add(slide);

        var shapes = SlideCompositor.Compose(deck, slide).OfType<DrawOp.Shape>().ToArray();
        Assert.Equal(3, shapes.Length);
        Assert.All(shapes, shape => Assert.Equal(42u, shape.ShapeId));
        var states = new Dictionary<uint, PresentationVideoShapeAnimationState>
        {
            [42] = new(42, 0.5, 10, 20, 1, 1)
        };
        Assert.False(PresentationVideoAnimationTimeline.TryGetTransform(shapes[0], states, out _, out _));
        Assert.False(PresentationVideoAnimationTimeline.TryGetTransform(shapes[1], states, out _, out _));
        Assert.True(PresentationVideoAnimationTimeline.TryGetTransform(shapes[2], states, out var state, out var transform));
        Assert.Equal(0.5, state!.Opacity);
        Assert.Equal(10, transform.OffsetX);
        Assert.Equal(20, transform.OffsetY);
    }

    [Fact]
    public void TransitionsUseAnimatedInitialAndTerminalFramesWithoutAddingTime()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        deck.Slides.Add(new Slide());
        var animated = new Slide { Transition = new SlideTransition { Kind = TransitionKind.Fade, DurationMs = 250 } };
        animated.Shapes.Add(new SlideShape { Id = 7 });
        animated.Animations.Add(new ShapeAnimation
        {
            ShapeId = 7, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade, DurationMs = 1000
        });
        deck.Slides.Add(animated);
        deck.Slides.Add(new Slide { Transition = new SlideTransition { Kind = TransitionKind.Fade, DurationMs = 250 } });
        var blends = new List<(byte From, byte To)>();
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
            new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 10)],
            renderTransition: (from, to, _) => { blends.Add((from[0], to[0])); return [99]; },
            renderShapes: new RecordingRenderer());
        Assert.Empty(package.TimelineDiagnostics);
        Assert.Contains(((byte)10, (byte)0), blends);
        Assert.Contains(((byte)255, (byte)12), blends);
        Assert.Equal(TimeSpan.FromSeconds(6).Ticks, package.Frames.Sum(f => f.Duration.Ticks));
        Assert.Equal(TimeSpan.FromMilliseconds(2250), package.Frames.First(f =>
            f.SegmentIndex == 1 && f.StartTime >= TimeSpan.FromMilliseconds(2250)).StartTime);
    }

    [Fact]
    public void PackageContainsSampledStatesAndPreservesDurationAndMetadata()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Add(new SlideShape { Id = 7 });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 7, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade,
            DurationMs = 1000
        });
        var renderer = new RecordingRenderer();
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
            new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, _, _, _) => throw new InvalidOperationException("Static rendering was used"),
            renderShapes: renderer);
        Assert.Empty(package.TimelineDiagnostics);
        Assert.True(package.Frames.Count > 2);
        Assert.Equal(TimeSpan.FromSeconds(2).Ticks, package.Frames.Sum(f => f.Duration.Ticks));
        using var zip = new ZipArchive(new MemoryStream(package.Bytes));
        byte Read(PresentationVideoFramePackageFrame frame)
        {
            using var stream = zip.GetEntry(frame.FileName)!.Open();
            return (byte)stream.ReadByte();
        }
        Assert.Equal((byte)0, Read(package.Frames[0]));
        Assert.Contains(package.Frames, f => Read(f) is > 0 and < 255);
        Assert.Equal((byte)255, Read(package.Frames[^1]));
        Assert.All(package.Frames, f => Assert.Equal(0, f.SegmentIndex));
        Assert.Equal(package.Frames.Count, package.Frames.Select(f => f.FileName).Distinct().Count());
        for (int i = 1; i < package.Frames.Count; i++)
            Assert.Equal(package.Frames[i - 1].StartTime + package.Frames[i - 1].Duration, package.Frames[i].StartTime);
    }

    [Fact]
    public void UnsupportedAnimationFallsBackWithDiagnosticAndCancellationIsObserved()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides[0].Shapes.Clear();
        deck.Slides[0].Shapes.Add(new SlideShape { Id = 1 });
        deck.Slides[0].Animations.Add(new ShapeAnimation { ShapeId = 1, Preset = AnimationPreset.Wipe });
        var request = new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false);
        var renderer = new RecordingRenderer();
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck, request,
            (_, _, _, _) => [42], renderShapes: renderer);
        Assert.Single(package.Frames);
        Assert.Contains(package.TimelineDiagnostics, d => d.Contains("not supported"));
        Assert.Equal(0, renderer.Calls);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => PresentationVideoFramePackageExecutor.BuildPackage(
            deck, request, (_, _, _, _) => [42], cancellationToken: cancellation.Token, renderShapes: renderer));
    }

    private sealed class RecordingRenderer : IPresentationVideoShapeAnimationRenderer
    {
        public int Calls { get; private set; }
        public byte[] RenderSlide(Presentation presentation, int slideIndex, int width, int height,
            IReadOnlyList<PresentationVideoShapeAnimationState> states)
        {
            Calls++;
            return [(byte)Math.Round(Assert.Single(states).Opacity * 255)];
        }
    }
}
