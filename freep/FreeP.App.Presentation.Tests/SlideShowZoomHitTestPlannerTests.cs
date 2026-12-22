using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class SlideShowZoomHitTestPlannerTests
{
    private static Presentation Deck()
    {
        var deck = new Presentation();
        deck.Slides.Add(new Slide { Id = "a", NumericId = 256 });
        deck.Slides.Add(new Slide { Id = "b", NumericId = 257 });
        deck.Slides.Add(new Slide { Id = "c", NumericId = 258 });
        return deck;
    }

    private static SlideShape Frame(uint id, double x, double y, double w, double h, uint target) => new()
    {
        Id = id, Kind = SlideShapeKind.Zoom,
        OffsetXEmu = (long)(x * 9525), OffsetYEmu = (long)(y * 9525),
        ExtentCxEmu = (long)(w * 9525), ExtentCyEmu = (long)(h * 9525),
        PreservedObject = new PreservedObjectInfo { ObjectKind = PreservedObjectKind.Zoom, ZoomTargetSlideNumericId = target }
    };

    [Fact]
    public void RotatedSummaryUsesLocalCoordinatesIncludingFlips()
    {
        var deck = Deck();
        deck.Sections.Add(new PresentationSection { Id = "left" });
        deck.Sections.Add(new PresentationSection { Id = "right" });
        deck.Sections[0].SlideIds.Add("b");
        deck.Sections[1].SlideIds.Add("c");
        var frame = Frame(1, 0, 0, 100, 20, 257);
        frame.RotationDeg = 90;
        frame.FlipH = true;
        frame.PreservedObject!.SummaryZoomTargets.Add(new("left", "", "", 0, 0, 50000, 100000));
        frame.PreservedObject.SummaryZoomTargets.Add(new("right", "", "", 50000, 0, 50000, 100000));
        deck.Slides[0].Shapes.Add(frame);
        var intent = SlideShowHostPlanner.PlanPointerClick(deck.Slides[0], new(50, 45), deck);
        Assert.Equal(SlideShowPointerClickIntentKind.Zoom, intent.Kind);
        Assert.Equal(1, intent.TargetSlideIndex);
        Assert.Null(SlideShowZoomHitTestPlanner.HitTest(deck, deck.Slides[0], new(5, 10)));
    }

    [Fact]
    public void NestedGroupsAndForegroundVisibilityControlNavigation()
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var group = new SlideShape { Id = 10, Kind = SlideShapeKind.Group,
            OffsetXEmu = 100 * 9525, OffsetYEmu = 100 * 9525, ExtentCxEmu = 200 * 9525, ExtentCyEmu = 200 * 9525,
            ChildOffsetXEmu = 0, ChildOffsetYEmu = 0, ChildExtentCxEmu = 100 * 9525, ChildExtentCyEmu = 100 * 9525,
            FlipH = true };
        var nested = new SlideShape { Id = 11, Kind = SlideShapeKind.Group,
            OffsetXEmu = 10 * 9525, OffsetYEmu = 20 * 9525, ExtentCxEmu = 20 * 9525, ExtentCyEmu = 10 * 9525,
            ChildOffsetXEmu = 0, ChildOffsetYEmu = 0, ChildExtentCxEmu = 20 * 9525, ChildExtentCyEmu = 10 * 9525 };
        nested.Children.Add(Frame(1, 0, 0, 20, 10, 257));
        group.Children.Add(nested);
        slide.Shapes.Add(group);
        Assert.Equal(1, SlideShowZoomHitTestPlanner.HitTest(deck, slide, new(260, 150))?.SlideIndex);
        Assert.Null(SlideShowZoomHitTestPlanner.HitTest(deck, slide, new(140, 150)));

        var front = Frame(2, 240, 140, 40, 20, 258);
        slide.Shapes.Add(front);
        Assert.Equal(2, SlideShowZoomHitTestPlanner.HitTest(deck, slide, new(260, 150))?.SlideIndex);
        front.IsHidden = true;
        Assert.Equal(1, SlideShowZoomHitTestPlanner.HitTest(deck, slide, new(260, 150))?.SlideIndex);
        group.IsHidden = true;
        Assert.Null(SlideShowZoomHitTestPlanner.HitTest(deck, slide, new(260, 150)));
    }

    [Fact]
    public void TriggerPrecedesZoomAndForegroundHyperlinkBlocksZoom()
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var zoom = Frame(1, 0, 0, 100, 100, 257);
        zoom.Hyperlink = new Hyperlink { Url = "https://example.com" };
        slide.Shapes.Add(zoom);
        slide.Animations.Add(new ShapeAnimation { ShapeId = 99, TriggerShapeId = 1,
            Kind = AnimationKind.Entrance, Preset = AnimationPreset.Appear, Trigger = AnimationTrigger.OnClick });
        Assert.Equal(SlideShowPointerClickIntentKind.Trigger, SlideShowHostPlanner.PlanPointerClick(slide, new(50, 50), deck).Kind);
        slide.Animations.Clear();
        Assert.Equal(SlideShowPointerClickIntentKind.Zoom, SlideShowHostPlanner.PlanPointerClick(slide, new(50, 50), deck).Kind);
        var front = Frame(2, 0, 0, 100, 100, 258);
        front.Kind = SlideShapeKind.AutoShape;
        front.Hyperlink = new Hyperlink { Url = "https://example.org" };
        slide.Shapes.Add(front);
        var intent = SlideShowHostPlanner.PlanPointerClick(slide, new(50, 50), deck);
        Assert.Equal(SlideShowPointerClickIntentKind.Hyperlink, intent.Kind);
        Assert.Same(front.Hyperlink, intent.Hyperlink);
        front.IsHidden = true;
        Assert.Equal(SlideShowPointerClickIntentKind.Zoom, SlideShowHostPlanner.PlanPointerClick(slide, new(50, 50), deck).Kind);
        slide.Animations.Add(new ShapeAnimation { ShapeId = 99, TriggerShapeId = 1,
            Kind = AnimationKind.Entrance, Preset = AnimationPreset.Appear, Trigger = AnimationTrigger.OnClick });
        Assert.Equal(SlideShowPointerClickIntentKind.Trigger, SlideShowHostPlanner.PlanPointerClick(slide, new(50, 50), deck).Kind);
        front.IsHidden = false;
        Assert.Equal(SlideShowPointerClickIntentKind.Hyperlink, SlideShowHostPlanner.PlanPointerClick(slide, new(50, 50), deck).Kind);
    }

    [Fact]
    public void ForegroundZoomOrShapeBlocksNativeTextHitBehindIt()
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var back = Frame(1, 0, 0, 100, 100, 257);
        back.Kind = SlideShapeKind.AutoShape;
        back.Hyperlink = new Hyperlink { Url = "https://example.com" };
        slide.Shapes.Add(back);
        var front = Frame(2, 0, 0, 100, 100, 258);
        slide.Shapes.Add(front);
        var visited = new List<uint>();
        Hyperlink? NativeHit(SlideShape shape, SlideShowPoint _) { visited.Add(shape.Id); return shape.Hyperlink; }
        Assert.Null(SlideShowHostPlanner.HitTestHyperlink(slide, new(50, 50), NativeHit));
        Assert.Equal(new uint[] { 2 }, visited);
        front.IsHidden = true;
        Assert.Same(back.Hyperlink, SlideShowHostPlanner.HitTestHyperlink(slide, new(50, 50), NativeHit));
    }

    [Fact]
    public void MediaUsesTransformedVisibleForegroundAndYieldsToTrigger()
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        var media = Frame(1, 0, 0, 100, 20, 257);
        media.Kind = SlideShapeKind.Media;
        media.Media = new MediaInfo { IsVideo = true };
        media.RotationDeg = 90;
        slide.Shapes.Add(media);
        SlideShowMediaClickPlan Click(double x, double y) =>
            SlideShowMediaInteractionPlanner.PlanClick(slide, 960, 540, 960, 540, x, y);
        Assert.Equal(1u, Click(50, 45).Media?.ShapeId);
        Assert.False(Click(5, 10).IsHandled);
        var front = Frame(2, 40, 35, 20, 20, 258);
        slide.Shapes.Add(front);
        Assert.False(Click(50, 45).IsHandled);
        front.IsHidden = true;
        Assert.True(Click(50, 45).IsHandled);
        media.Hyperlink = new Hyperlink { Url = "https://example.com" };
        Assert.False(Click(50, 45).IsHandled);
        Assert.Equal(SlideShowPointerClickIntentKind.Hyperlink, SlideShowHostPlanner.PlanPointerClick(slide, new(50, 45), deck).Kind);
        media.Hyperlink = null;
        slide.Animations.Add(new ShapeAnimation { ShapeId = 99, TriggerShapeId = 1,
            Kind = AnimationKind.Entrance, Preset = AnimationPreset.Appear, Trigger = AnimationTrigger.OnClick });
        Assert.False(Click(50, 45).IsHandled);
        Assert.Equal(SlideShowPointerClickIntentKind.Trigger, SlideShowHostPlanner.PlanPointerClick(slide, new(50, 45), deck).Kind);
    }

    [Fact]
    public void AnimatedGeometryIsBlockedUntilRuntimeVisibilityIsAvailable()
    {
        var deck = Deck();
        var slide = deck.Slides[0];
        slide.Shapes.Add(Frame(1, 0, 0, 100, 100, 257));
        slide.Animations.Add(new ShapeAnimation { ShapeId = 1, Kind = AnimationKind.Entrance,
            Preset = AnimationPreset.Fade, Trigger = AnimationTrigger.OnClick });
        var intent = SlideShowHostPlanner.PlanPointerClick(slide, new(50, 50), deck);
        Assert.Equal(SlideShowPointerClickIntentKind.Blocked, intent.Kind);
        Assert.True(intent.IsHandled);
        Assert.Null(SlideShowHostPlanner.HitTestHyperlink(slide, new(50, 50)));
    }
}
