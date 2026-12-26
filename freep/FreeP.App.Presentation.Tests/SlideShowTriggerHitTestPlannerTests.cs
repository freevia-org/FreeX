using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class SlideShowTriggerHitTestPlannerTests
{
    private static SlideShape Shape(uint id, double x, double y, double width, double height) => new()
    {
        Id = id, Kind = SlideShapeKind.AutoShape,
        OffsetXEmu = (long)(x * 9525), OffsetYEmu = (long)(y * 9525),
        ExtentCxEmu = (long)(width * 9525), ExtentCyEmu = (long)(height * 9525)
    };

    private static void Trigger(Slide slide, uint id) => slide.Animations.Add(new ShapeAnimation
    {
        ShapeId = 999, TriggerShapeId = id, Trigger = AnimationTrigger.OnClick,
        Kind = AnimationKind.Entrance, Preset = AnimationPreset.Appear
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void RotatedAndFlippedShapeUsesItsDisplayedBounds(bool flipH, bool flipV)
    {
        var slide = new Slide();
        var shape = Shape(1, 0, 0, 100, 20);
        shape.RotationDeg = 90;
        shape.FlipH = flipH;
        shape.FlipV = flipV;
        slide.Shapes.Add(shape);
        Trigger(slide, 1);
        Assert.Equal(1u, SlideShowTriggerHitTestPlanner.HitTest(slide, new(50, 45)));
        Assert.Null(SlideShowTriggerHitTestPlanner.HitTest(slide, new(5, 10)));
    }

    [Fact]
    public void NestedGroupsApplyChildSpaceScalingAndRotation()
    {
        var slide = new Slide();
        var outer = Shape(10, 100, 100, 200, 200);
        outer.Kind = SlideShapeKind.Group;
        outer.ChildOffsetXEmu = outer.ChildOffsetYEmu = 0;
        outer.ChildExtentCxEmu = outer.ChildExtentCyEmu = 100 * 9525;
        var inner = Shape(11, 10, 10, 40, 40);
        inner.Kind = SlideShapeKind.Group;
        inner.ChildOffsetXEmu = inner.ChildOffsetYEmu = 0;
        inner.ChildExtentCxEmu = inner.ChildExtentCyEmu = 40 * 9525;
        inner.RotationDeg = 90;
        inner.Children.Add(Shape(1, 0, 0, 20, 10));
        outer.Children.Add(inner);
        slide.Shapes.Add(outer);
        Trigger(slide, 1);
        Assert.Equal(1u, SlideShowTriggerHitTestPlanner.HitTest(slide, new(185, 140)));
        Assert.Null(SlideShowTriggerHitTestPlanner.HitTest(slide, new(125, 125)));
    }

    [Fact]
    public void GroupFlipsMoveChildrenAndReflectTheirRotation()
    {
        var slide = new Slide();
        var group = Shape(10, 100, 100, 200, 200);
        group.Kind = SlideShapeKind.Group;
        group.ChildOffsetXEmu = group.ChildOffsetYEmu = 0;
        group.ChildExtentCxEmu = group.ChildExtentCyEmu = 100 * 9525;
        group.FlipH = true;
        var child = Shape(1, 10, 20, 20, 10);
        child.RotationDeg = 30;
        group.Children.Add(child);
        slide.Shapes.Add(group);
        Trigger(slide, 1);
        var mapped = SlideCompositor.TransformGroupChild(group, child);
        Assert.True(mapped.FlipH);
        Assert.Equal(-30, mapped.RotationDeg);
        Assert.Equal(1u, SlideShowTriggerHitTestPlanner.HitTest(slide, new(260, 150)));
        Assert.Null(SlideShowTriggerHitTestPlanner.HitTest(slide, new(140, 150)));
    }

    [Fact]
    public void ForegroundAndHiddenShapesRespectPaintOrder()
    {
        var slide = new Slide();
        var back = Shape(1, 0, 0, 100, 100);
        var front = Shape(2, 0, 0, 100, 100);
        slide.Shapes.Add(back);
        slide.Shapes.Add(front);
        Trigger(slide, 2);
        Trigger(slide, 1);
        Assert.Equal(2u, SlideShowTriggerHitTestPlanner.HitTest(slide, new(50, 50)));
        front.IsHidden = true;
        Assert.Equal(1u, SlideShowTriggerHitTestPlanner.HitTest(slide, new(50, 50)));
        front.IsHidden = false;
        slide.Animations.RemoveAt(0);
        Assert.Null(SlideShowTriggerHitTestPlanner.HitTest(slide, new(50, 50)));
    }

    [Fact]
    public void PointerRouteMapsScaledCanvasCoordinates()
    {
        var slide = new Slide();
        var shape = Shape(1, 0, 0, 100, 20);
        shape.RotationDeg = 90;
        slide.Shapes.Add(shape);
        Trigger(slide, 1);
        var pointer = new SlideShowCanvasPointer(100, 90, 1920, 1080, new(960, 540));
        Assert.Equal(1u, SlideShowPointerInteractionPlanner.HitTestTriggerShape(slide, pointer));
    }
}
