using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationVideoMorphTests
{
    private static Presentation Deck()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        var source = new Slide();
        var target = new Slide { Transition = new SlideTransition { Kind = TransitionKind.Morph, DurationMs = 500 } };
        source.Shapes.Add(new SlideShape { Id = 7, OffsetXEmu = 100 * 9525, OffsetYEmu = 80 * 9525,
            ExtentCxEmu = 200 * 9525, ExtentCyEmu = 100 * 9525 });
        target.Shapes.Add(new SlideShape { Id = 7, OffsetXEmu = 300 * 9525, OffsetYEmu = 120 * 9525,
            ExtentCxEmu = 200 * 9525, ExtentCyEmu = 100 * 9525 });
        deck.Slides.Add(source);
        deck.Slides.Add(target);
        return deck;
    }

    [Fact]
    public void SamplesObjectSpaceTranslationAndClampsEndpoints()
    {
        var deck = Deck();
        var plan = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(
            deck.Slides[1].Transition!, deck.Slides[0], deck.Slides[1]));
        Assert.Equal(new PresentationVideoShapeAnimationState(7, 1, -200, -40, 1, 1), Assert.Single(plan.Sample(-1)));
        Assert.Equal(new PresentationVideoShapeAnimationState(7, 1, -100, -20, 1, 1), Assert.Single(plan.Sample(0.5)));
        Assert.Equal(new PresentationVideoShapeAnimationState(7, 1, 0, 0, 1, 1), Assert.Single(plan.Sample(2)));
    }

    [Fact]
    public void UnsupportedScenesStayStatic()
    {
        var deck = Deck();
        var source = deck.Slides[0];
        var target = deck.Slides[1];
        var transition = target.Transition!;
        transition.MorphOption = "byWord";
        Assert.Null(PresentationVideoMorphPlanner.Plan(transition, source, target));
        transition.MorphOption = "byObject";
        target.Shapes[0].ExtentCxEmu = 0;
        Assert.Null(PresentationVideoMorphPlanner.Plan(transition, source, target));
        target.Shapes[0].ExtentCxEmu = source.Shapes[0].ExtentCxEmu;
        target.Shapes[0].Id = 0;
        Assert.Null(PresentationVideoMorphPlanner.Plan(transition, source, target));
    }

    [Fact]
    public void ResizeRotateAndTranslateAboutCenters()
    {
        var deck = Deck();
        var a = deck.Slides[0].Shapes[0];
        var b = deck.Slides[1].Shapes[0];
        a.ExtentCxEmu = 100 * 9525;
        a.ExtentCyEmu = 50 * 9525;
        a.RotationDeg = 350;
        b.RotationDeg = 10;
        var plan = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(
            deck.Slides[1].Transition!, deck.Slides[0], deck.Slides[1]));
        var start = Assert.Single(plan.Sample(0));
        Assert.Equal(-250, start.TranslateXDip);
        Assert.Equal(-65, start.TranslateYDip);
        Assert.Equal(0.5, start.ScaleX);
        Assert.Equal(0.5, start.ScaleY);
        Assert.Equal(-20, start.RotationDegrees);
        var mid = Assert.Single(plan.Sample(0.5));
        Assert.Equal(0.75, mid.ScaleX);
        Assert.Equal(-10, mid.RotationDegrees);
        Assert.Equal(new PresentationVideoShapeAnimationState(7, 1, 0, 0, 1, 1), Assert.Single(plan.Sample(1)));
    }

    [Fact]
    public void AnisotropicScalingRequiresAxisAlignedTarget()
    {
        var deck = Deck();
        var a = deck.Slides[0].Shapes[0];
        var b = deck.Slides[1].Shapes[0];
        a.ExtentCxEmu /= 2;
        b.RotationDeg = 45;
        Assert.Null(PresentationVideoMorphPlanner.Plan(deck.Slides[1].Transition!, deck.Slides[0], deck.Slides[1]));
        b.RotationDeg = 90;
        var plan = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(
            deck.Slides[1].Transition!, deck.Slides[0], deck.Slides[1]));
        var start = Assert.Single(plan.Sample(0));
        Assert.Equal(1, start.ScaleX);
        Assert.Equal(0.5, start.ScaleY);
        Assert.Equal(-90, start.RotationDegrees);
    }

    [Fact]
    public void TargetOnlyObjectsFadeInAlongsideMatchedObjects()
    {
        var deck = Deck();
        var target = deck.Slides[1];
        target.Shapes.Add(new SlideShape { Id = 9, ExtentCxEmu = 100 * 9525, ExtentCyEmu = 50 * 9525 });
        var plan = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(
            target.Transition!, deck.Slides[0], target));
        foreach (var progress in new[] { -1.0, 0, 0.5, 1, 2, double.NaN })
        {
            var states = plan.Sample(progress);
            Assert.Equal(1, states.Single(s => s.ShapeId == 7).Opacity);
            Assert.Equal(double.IsFinite(progress) ? Math.Clamp(progress, 0, 1) : 0,
                states.Single(s => s.ShapeId == 9).Opacity);
        }
    }

    [Fact]
    public void DeparturesAndArrivalsUseVerifiedSceneHandoff()
    {
        var deck = Deck();
        var source = deck.Slides[0];
        var target = deck.Slides[1];
        source.Shapes.Add(new SlideShape { Id = 8, ExtentCxEmu = 100, ExtentCyEmu = 100 });
        var departure = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(target.Transition!, source, target));
        Assert.True(departure.UsesSourceScene);
        Assert.Equal(1, departure.Sample(0).Single(s => s.ShapeId == 8).Opacity);
        Assert.Equal(0.5, departure.Sample(0.5).Single(s => s.ShapeId == 8).Opacity);
        Assert.Equal(0, departure.Sample(1).Single(s => s.ShapeId == 8).Opacity);
        Assert.Equal(100, departure.Sample(0.5).Single(s => s.ShapeId == 7).TranslateXDip);
        target.Shapes.Add(new SlideShape { Id = 9, ExtentCxEmu = 100, ExtentCyEmu = 100 });
        var mixed = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(target.Transition!, source, target));
        Assert.True(mixed.IsMixed);
        Assert.True(mixed.UsesSourceSceneAt(0.25));
        Assert.False(mixed.UsesSourceSceneAt(0.5));
        Assert.Equal(0.5, mixed.Sample(0.25).Single(s => s.ShapeId == 8).Opacity);
        Assert.Equal(0, mixed.SampleOutgoingHandoff().Single(s => s.ShapeId == 8).Opacity);
        Assert.Equal(0, mixed.Sample(0.5).Single(s => s.ShapeId == 9).Opacity);
        Assert.Equal(0.5, mixed.Sample(0.75).Single(s => s.ShapeId == 9).Opacity);
        Assert.Equal(1, mixed.Sample(1).Single(s => s.ShapeId == 9).Opacity);
        target.Shapes.RemoveAt(1);
        source.Shapes.RemoveAt(1);
        target.Shapes.Add(new SlideShape { Id = 9, ExtentCxEmu = 0, ExtentCyEmu = 100 });
        Assert.Null(PresentationVideoMorphPlanner.Plan(target.Transition!, source, target));
    }

    [Fact]
    public void MixedMorphMovesMatchedGeometryAcrossBothScenes()
    {
        var deck = Deck();
        var source = deck.Slides[0];
        var target = deck.Slides[1];
        source.Shapes[0].ExtentCxEmu /= 4;
        source.Shapes[0].ExtentCyEmu /= 4;
        source.Shapes.Add(new SlideShape { Id = 8, ExtentCxEmu = 100, ExtentCyEmu = 100 });
        target.Shapes.Add(new SlideShape { Id = 9, ExtentCxEmu = 100, ExtentCyEmu = 100 });
        var plan = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(target.Transition!, source, target));
        var early = plan.Sample(0.25).Single(s => s.ShapeId == 7);
        var late = plan.Sample(0.75).Single(s => s.ShapeId == 7);
        var outgoing = plan.SampleOutgoingHandoff().Single(s => s.ShapeId == 7);
        var incoming = plan.Sample(0.5).Single(s => s.ShapeId == 7);
        Assert.NotEqual(early.TranslateXDip, outgoing.TranslateXDip);
        Assert.NotEqual(late.TranslateXDip, incoming.TranslateXDip);
        Assert.Equal(2, outgoing.ScaleX, 10);
        Assert.Equal(0.5, incoming.ScaleX, 10);
        Assert.Equal(0, plan.SampleOutgoingHandoff().Single(s => s.ShapeId == 8).Opacity);
        Assert.Equal(0, plan.Sample(0.5).Single(s => s.ShapeId == 9).Opacity);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExportRequiresMatchingInitialScene(bool matching)
    {
        var deck = Deck();
        var renderer = new SceneRenderer(matching);
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
            new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 10)], renderShapes: renderer);
        if (matching)
        {
            Assert.True(package.Frames.Count > 2, string.Join("; ", package.TimelineDiagnostics));
            Assert.Contains(renderer.Translations, x => x > -200 && x < 0);
            Assert.Empty(package.TimelineDiagnostics);
        }
        else
        {
            Assert.Equal(2, package.Frames.Count);
            Assert.Contains(package.TimelineDiagnostics, d => d.Contains("Morph") && d.Contains("static"));
        }
    }

    [Fact]
    public void ExportRejectsDifferentUncoveredScenes()
    {
        var deck = Deck();
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
            new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 10)], renderShapes: new SceneRenderer(true, differentBases: true));
        Assert.Equal(2, package.Frames.Count);
        Assert.Contains(package.TimelineDiagnostics, d => d.Contains("Morph") && d.Contains("static"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DepartureExportChecksBothEndpoints(bool matchingEnd)
    {
        var deck = Deck();
        deck.Slides[0].Shapes.Add(new SlideShape { Id = 8, ExtentCxEmu = 100, ExtentCyEmu = 100 });
        var renderer = new DepartureRenderer(matchingEnd);
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
            new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 10)], renderShapes: renderer);
        if (matchingEnd)
        {
            Assert.True(package.Frames.Count > 2, string.Join("; ", package.TimelineDiagnostics));
            Assert.Contains(renderer.DepartureOpacities, opacity => opacity > 0 && opacity < 1);
            Assert.Empty(package.TimelineDiagnostics);
        }
        else
        {
            Assert.Equal(2, package.Frames.Count);
            Assert.Contains(package.TimelineDiagnostics, d => d.Contains("Morph") && d.Contains("static"));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MixedExportRequiresMatchingHandoff(bool matchingHandoff)
    {
        var deck = Deck();
        deck.Slides[0].Shapes.Add(new SlideShape { Id = 8, ExtentCxEmu = 100, ExtentCyEmu = 100 });
        deck.Slides[1].Shapes.Add(new SlideShape { Id = 9, ExtentCxEmu = 100, ExtentCyEmu = 100 });
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
            new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 10)], renderShapes: new MixedRenderer(matchingHandoff));
        if (matchingHandoff)
        {
            Assert.True(package.Frames.Count > 2);
            Assert.Empty(package.TimelineDiagnostics);
        }
        else
        {
            Assert.Equal(2, package.Frames.Count);
            Assert.Contains(package.TimelineDiagnostics, d => d.Contains("Morph") && d.Contains("static"));
        }
    }

    private sealed class MixedRenderer(bool matchingHandoff) : IPresentationVideoShapeAnimationRenderer
    {
        public byte[] RenderSlide(Presentation presentation, int slideIndex, int width, int height,
            IReadOnlyList<PresentationVideoShapeAnimationState> states)
        {
            if (states.Count == 0) return [slideIndex == 0 ? (byte)1 : (byte)3];
            if (states.All(s => s.Opacity == 0)) return [4];
            if (slideIndex == 0)
                return states.Single(s => s.ShapeId == 8).Opacity == 1 ? [1] : [2];
            var opacity = states.Single(s => s.ShapeId == 9).Opacity;
            return opacity == 1 ? [3] : [matchingHandoff ? (byte)2 : (byte)5];
        }
    }

    private sealed class DepartureRenderer(bool matchingEnd) : IPresentationVideoShapeAnimationRenderer
    {
        public List<double> DepartureOpacities { get; } = [];

        public byte[] RenderSlide(Presentation presentation, int slideIndex, int width, int height,
            IReadOnlyList<PresentationVideoShapeAnimationState> states)
        {
            if (states.Count == 0) return [slideIndex == 0 ? (byte)1 : (byte)2];
            if (states.All(s => s.Opacity == 0)) return [3];
            Assert.Equal(0, slideIndex);
            var opacity = states.Single(s => s.ShapeId == 8).Opacity;
            DepartureOpacities.Add(opacity);
            return opacity == 1 ? [1] : opacity == 0 ? [matchingEnd ? (byte)2 : (byte)4] : [5];
        }
    }

    private sealed class SceneRenderer(bool matching, bool differentBases = false) : IPresentationVideoShapeAnimationRenderer
    {
        public List<double> Translations { get; } = [];

        public byte[] RenderSlide(Presentation presentation, int slideIndex, int width, int height,
            IReadOnlyList<PresentationVideoShapeAnimationState> states)
        {
            if (states.Count == 0) return [1];
            if (states[0].Opacity == 0) return [differentBases ? (byte)(slideIndex + 3) : (byte)3];
            var x = states[0].TranslateXDip;
            Translations.Add(x);
            return [x == -200 && matching ? (byte)1 : (byte)2];
        }
    }
}
