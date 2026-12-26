using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Avalonia;
using FreeP.Core.Model;
using Free.Shared.Drawing;
using Xunit;

namespace FreeP.App.Rendering.Avalonia.Tests;

public sealed class VideoDirectionalTransitionRasterTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(SlideHeadlessApp).Assembly);

    [Theory]
    [InlineData(TransitionKind.Honeycomb)]
    [InlineData(TransitionKind.Glitter)]
    [InlineData(TransitionKind.Ripple)]
    [InlineData(TransitionKind.Curtains)]
    [InlineData(TransitionKind.Shred)]
    [InlineData(TransitionKind.Drape)]
    [InlineData(TransitionKind.Fracture)]
    [InlineData(TransitionKind.Crush)]
    [InlineData(TransitionKind.Prism)]
    [InlineData(TransitionKind.Prestige)]
    public async Task PolygonClipsRevealIncomingOverOutgoing(TransitionKind kind)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = kind, Direction = TransitionDirection.Left };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red, 96, 96);
            var incoming = Solid(Colors.Blue, 96, 96);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            var pixels = from y in Enumerable.Range(0, 96) from x in Enumerable.Range(0, 96) select Pixel(middle, x, y);
            Assert.Contains(pixels, p => p.SequenceEqual(new byte[] { 0, 0, 255, 255 }));
            Assert.Contains(pixels, p => p.SequenceEqual(new byte[] { 255, 0, 0, 255 }));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionKind.Wind)]
    [InlineData(TransitionKind.Warp)]
    [InlineData(TransitionKind.Vortex)]
    public async Task SweptMasksRevealIncomingOverOutgoing(TransitionKind kind)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = kind, Direction = TransitionDirection.Right };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red, 96, 96);
            var incoming = Solid(Colors.Blue, 96, 96);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            var pixels = from y in Enumerable.Range(0, 96) from x in Enumerable.Range(0, 96) select Pixel(middle, x, y);
            Assert.Contains(pixels, p => p.SequenceEqual(new byte[] { 0, 0, 255, 255 }));
            Assert.Contains(pixels, p => p.SequenceEqual(new byte[] { 255, 0, 0, 255 }));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionDirection.Left)]
    [InlineData(TransitionDirection.Right)]
    [InlineData(TransitionDirection.Up)]
    [InlineData(TransitionDirection.Down)]
    public async Task GalleryExchangesSurfacesInAuthoredDirection(TransitionDirection direction)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.Gallery, Direction = direction };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red, 96, 96);
            var incoming = Solid(Colors.Blue, 96, 96);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var positive = direction is TransitionDirection.Left or TransitionDirection.Up;
            var horizontal = direction is TransitionDirection.Left or TransitionDirection.Right;
            byte[] At(byte[] image, int along) => Pixel(image, horizontal ? along : 48, horizontal ? 48 : along);
            var start = renderer.Render(outgoing, incoming, frame);
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, At(start, 48));
            var quarter = renderer.Render(outgoing, incoming, frame with { Progress = 0.25 });
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, At(quarter, positive ? 1 : 94));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, At(quarter, positive ? 20 : 75));
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, At(quarter, positive ? 65 : 30));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task GalleryKeepsIncomingPatternAboveOutgoingAtStartAndMidpoint()
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.Gallery, Direction = TransitionDirection.Left };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red, 96, 96);
            var incoming = Solid(Colors.Blue, 96, 96, centerStripe: true);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            foreach (var progress in new[] { 0.0, 0.001 })
            {
                var start = renderer.Render(outgoing, incoming, frame with { Progress = progress });
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(start, 70, 48));
                Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(start, 92, 48));
            }
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, Pixel(middle, 10, 48));
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(middle, 45, 48));
            Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(middle, 72, 48));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionDirection.Left)]
    [InlineData(TransitionDirection.Right)]
    [InlineData(TransitionDirection.Up)]
    [InlineData(TransitionDirection.Down)]
    public async Task PanMovesIncomingFromAuthoredDirection(TransitionDirection direction)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.Pan, Direction = direction };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red, 96, 96);
            var incoming = Solid(Colors.Blue, 96, 96);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var (x, y) = direction switch
            {
                TransitionDirection.Left => (88, 48), TransitionDirection.Right => (8, 48),
                TransitionDirection.Up => (48, 88), _ => (48, 8)
            };
            var start = renderer.Render(outgoing, incoming, frame);
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(start, x == 88 ? 94 : x == 8 ? 2 : 48, y == 88 ? 94 : y == 8 ? 2 : 48));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(start, 48, 48));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(middle, x, y));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(middle, 96 - x, 96 - y));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PanPreservesPatternAtStartAndDuringTravel()
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.Pan, Direction = TransitionDirection.Left };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red, 96, 96);
            var incoming = Solid(Colors.Blue, 96, 96, centerStripe: true);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            foreach (var progress in new[] { 0.0, 0.001 })
            {
                var start = renderer.Render(outgoing, incoming, frame with { Progress = progress });
                Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(start, 85, 48));
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(start, 94, 48));
            }
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(middle, 10, 48));
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(middle, 60, 48));
            Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(middle, 90, 48));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionDirection.In)]
    [InlineData(TransitionDirection.Out)]
    public async Task ZoomScalesIncomingAroundCenter(TransitionDirection direction)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.Zoom, Direction = direction };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red, 96, 96);
            var incoming = Solid(Colors.Blue, 96, 96, centerStripe: true);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            Assert.Equal(direction == TransitionDirection.In ? new byte[] { 0, 0, 255, 255 } : new byte[] { 255, 0, 0, 255 }, Pixel(middle, 2, 48));
            Assert.Equal(direction == TransitionDirection.In ? new byte[] { 255, 0, 0, 255 } : new byte[] { 0, 255, 0, 255 }, Pixel(middle, 31, 48));
            Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(middle, 48, 48));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionDirection.Horizontal)]
    [InlineData(TransitionDirection.Vertical)]
    public async Task RandomBarRevealsShuffledBandsOnAuthoredAxis(TransitionDirection direction)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.RandomBar, Direction = direction };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red, 96, 96);
            var incoming = Solid(Colors.Blue, 96, 96);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.25 });
            bool horizontal = direction == TransitionDirection.Horizontal;
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(middle, horizontal ? 40 : 18, horizontal ? 18 : 40));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(middle, horizontal ? 40 : 54, horizontal ? 54 : 40));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionKind.Wheel, 1)]
    [InlineData(TransitionKind.Wheel, 4)]
    [InlineData(TransitionKind.WheelReverse, 1)]
    [InlineData(TransitionKind.WheelReverse, 4)]
    public async Task WheelRevealsInAuthoredDirectionAndSpokes(TransitionKind kind, int spokes)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = kind, WheelSpokeCount = spokes };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red, 96, 96);
            var incoming = Solid(Colors.Blue, 96, 96);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            bool reverse = kind == TransitionKind.WheelReverse;
            var blue = new byte[] { 255, 0, 0, 255 };
            var red = new byte[] { 0, 0, 255, 255 };
            Assert.Equal(blue, Pixel(middle, reverse ? 36 : 60, 18));
            Assert.Equal(red, Pixel(middle, reverse ? 60 : 36, 18));
            Assert.Equal(spokes == 1 ? blue : red, Pixel(middle, reverse ? 18 : 78, 36));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task DissolveCompositesDeterministicTiles()
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.Dissolve };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red, 96, 48);
            var incoming = Solid(Colors.Blue, 96, 48, centerStripe: true);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            var all = frame.DissolvePlan!.Sample(1, 96, 48);
            foreach (var index in new[] { 0, all.Count - 1 })
            {
                var tile = all[index];
                int x = (int)(tile.X + tile.Width / 2), y = (int)(tile.Y + tile.Height / 2);
                Assert.Equal(Pixel(index == 0 ? incoming : outgoing, x, y), Pixel(middle, x, y));
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionDirection.Horizontal)]
    [InlineData(TransitionDirection.Vertical)]
    public async Task BlindsRevealAlongAuthoredAxis(TransitionDirection direction)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.Blinds, Direction = direction };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red, 96, 96);
            var incoming = Solid(Colors.Blue, 96, 96);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(middle, 2, 2));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(middle,
                direction == TransitionDirection.Horizontal ? 2 : 9,
                direction == TransitionDirection.Horizontal ? 9 : 2));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionDirection.Left)]
    [InlineData(TransitionDirection.Right)]
    [InlineData(TransitionDirection.Up)]
    [InlineData(TransitionDirection.Down)]
    public async Task CombAlternatesIncomingBands(TransitionDirection direction)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.Comb, Direction = direction };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            frame = frame with { CombPlan = frame.CombPlan! with { ToothCount = 4 } };
            var outgoing = Solid(Colors.Red);
            var incoming = Solid(Colors.Blue);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            bool horizontal = direction is TransitionDirection.Left or TransitionDirection.Right;
            bool reverse = direction is TransitionDirection.Right or TransitionDirection.Down;
            byte[] At(int along, int band) => horizontal ? Pixel(middle, along, band) : Pixel(middle, band, along);
            var blue = new byte[] { 255, 0, 0, 255 };
            var red = new byte[] { 0, 0, 255, 255 };
            Assert.Equal(blue, At(reverse ? 1 : 6, 0));
            Assert.Equal(red, At(reverse ? 6 : 1, 0));
            Assert.Equal(blue, At(reverse ? 6 : 1, 2));
            Assert.Equal(red, At(reverse ? 1 : 6, 2));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionDirection.LeftUp)]
    [InlineData(TransitionDirection.LeftDown)]
    [InlineData(TransitionDirection.RightUp)]
    [InlineData(TransitionDirection.RightDown)]
    public async Task StripsRevealDirectionalPolygons(TransitionDirection direction)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.Strips, Direction = direction };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red, 96, 24);
            var incoming = Solid(Colors.Blue, 96, 24);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.25 });
            var (blue, red, y) = direction switch
            {
                TransitionDirection.RightUp => (12, 23, 1),
                TransitionDirection.RightDown => (3, 12, 1),
                TransitionDirection.LeftDown => (83, 72, 22),
                _ => (92, 83, 22)
            };
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(middle, blue, y));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(middle, red, y));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task StripsOverlappingBandsRemainFilled()
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.Strips, Direction = TransitionDirection.RightUp };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            var image = renderer.Render(Solid(Colors.Red, 96, 24), Solid(Colors.Blue, 96, 24), frame with { Progress = 0.7 });
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(image, 8, 12));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionKind.PageCurlSingle, TransitionDirection.Right)]
    [InlineData(TransitionKind.PageCurlSingle, TransitionDirection.Left)]
    [InlineData(TransitionKind.PageCurlSingle, TransitionDirection.Up)]
    [InlineData(TransitionKind.PageCurlSingle, TransitionDirection.Down)]
    [InlineData(TransitionKind.PageCurlDouble, TransitionDirection.Right)]
    [InlineData(TransitionKind.PageCurlDouble, TransitionDirection.Left)]
    [InlineData(TransitionKind.PageCurlDouble, TransitionDirection.Up)]
    [InlineData(TransitionKind.PageCurlDouble, TransitionDirection.Down)]
    public async Task PageCurlUsesTypedOutgoingGeometry(TransitionKind kind, TransitionDirection direction)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = kind, Direction = direction };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red);
            var incoming = Solid(Colors.Blue);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            var (x, y) = direction switch
            {
                TransitionDirection.Right => (1, 4),
                TransitionDirection.Left => (6, 4),
                TransitionDirection.Down => (4, 1),
                _ => (4, 6)
            };
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(middle, x, y));
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, kind == TransitionKind.PageCurlDouble
            ? Pixel(middle, direction is TransitionDirection.Left or TransitionDirection.Right ? 4 : 1,
                direction is TransitionDirection.Left or TransitionDirection.Right ? 1 : 4)
            : Pixel(middle, 7 - x, 7 - y));
        }, CancellationToken.None);
    }

    [Fact]
    public void CancelledAndDisposedRenderersRejectFrames()
    {
        var plan = SlideShowPlaybackPlanner.PlanTransition(new SlideTransition { Kind = TransitionKind.Wipe });
        var frame = new PresentationVideoTransitionFrame(TransitionKind.Wipe, 0.5, plan);
        using var renderer = new AvaloniaVideoTransitionRenderer(new CancellationToken(true));
        Assert.Throws<OperationCanceledException>(() => renderer.Render([], [], frame));
        renderer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => renderer.Render([], [], frame));
    }

    [Theory]
    [InlineData(TransitionDirection.Right, 4, 4)]
    [InlineData(TransitionDirection.Down, 7, 4)]
    public async Task DoubleCurlKeepsOverlappingFoldsFilled(TransitionDirection direction, int x, int y)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.PageCurlDouble, Direction = direction };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            var image = renderer.Render(Solid(Colors.Red), Solid(Colors.Blue), frame with { Progress = 0.1 });
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(image, x, y));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionKind.Cover, TransitionDirection.Right)]
    [InlineData(TransitionKind.Cover, TransitionDirection.Left)]
    [InlineData(TransitionKind.Cover, TransitionDirection.Down)]
    [InlineData(TransitionKind.Cover, TransitionDirection.Up)]
    [InlineData(TransitionKind.Uncover, TransitionDirection.Right)]
    [InlineData(TransitionKind.Uncover, TransitionDirection.Left)]
    [InlineData(TransitionKind.Uncover, TransitionDirection.Down)]
    [InlineData(TransitionKind.Uncover, TransitionDirection.Up)]
    public async Task CoverAndUncoverUseDirectionalPixels(TransitionKind kind, TransitionDirection direction)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = kind, Direction = direction };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red);
            var incoming = Solid(Colors.Blue);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            var (x, y) = direction switch
            {
                TransitionDirection.Right => (1, 4),
                TransitionDirection.Left => (6, 4),
                TransitionDirection.Down => (4, 1),
                _ => (4, 6)
            };
            if (kind == TransitionKind.Uncover) (x, y) = (7 - x, 7 - y);
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(middle, x, y));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(middle, 7 - x, 7 - y));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionDirection.Horizontal, TransitionDirection.In)]
    [InlineData(TransitionDirection.Horizontal, TransitionDirection.Out)]
    [InlineData(TransitionDirection.Vertical, TransitionDirection.In)]
    [InlineData(TransitionDirection.Vertical, TransitionDirection.Out)]
    public async Task SplitUsesOrientationAndDirection(TransitionDirection orientation, TransitionDirection direction)
    {
        await Session.Dispatch(() =>
        {
            var transition = new SlideTransition { Kind = TransitionKind.Split, SplitOrientation = orientation, Direction = direction };
            var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
            var outgoing = Solid(Colors.Red);
            var incoming = Solid(Colors.Blue);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            bool horizontal = orientation == TransitionDirection.Horizontal;
            var edge = horizontal ? Pixel(middle, 0, 4) : Pixel(middle, 4, 0);
            var center = Pixel(middle, 3, 3);
            Assert.Equal(direction == TransitionDirection.Out ? new byte[] { 0, 0, 255, 255 } : new byte[] { 255, 0, 0, 255 }, edge);
            Assert.Equal(direction == TransitionDirection.Out ? new byte[] { 255, 0, 0, 255 } : new byte[] { 0, 0, 255, 255 }, center);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ThroughBlackReachesBlackAtMidpoint()
    {
        await Session.Dispatch(() =>
        {
            var plan = SlideShowPlaybackPlanner.PlanTransition(new SlideTransition { Kind = TransitionKind.Fade });
            var frame = new PresentationVideoTransitionFrame(TransitionKind.Fade, 0.5, plan) { FadeThroughBlack = true };
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, Pixel(renderer.Render(Solid(Colors.Red), Solid(Colors.Blue), frame), 4, 4));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(TransitionKind.Wipe, TransitionDirection.Right)]
    [InlineData(TransitionKind.Wipe, TransitionDirection.Left)]
    [InlineData(TransitionKind.Wipe, TransitionDirection.Down)]
    [InlineData(TransitionKind.Wipe, TransitionDirection.Up)]
    [InlineData(TransitionKind.Push, TransitionDirection.Right)]
    [InlineData(TransitionKind.Push, TransitionDirection.Left)]
    [InlineData(TransitionKind.Push, TransitionDirection.Down)]
    [InlineData(TransitionKind.Push, TransitionDirection.Up)]
    [InlineData(TransitionKind.Fly, TransitionDirection.Right)]
    [InlineData(TransitionKind.Fly, TransitionDirection.Left)]
    [InlineData(TransitionKind.Fly, TransitionDirection.Down)]
    [InlineData(TransitionKind.Fly, TransitionDirection.Up)]
    public async Task DirectionalFramesContainExpectedPixels(TransitionKind kind, TransitionDirection direction)
    {
        await Session.Dispatch(() =>
        {
            var outgoing = Solid(Colors.Red);
            var incoming = Solid(Colors.Blue);
            var plan = SlideShowPlaybackPlanner.PlanTransition(new SlideTransition { Kind = kind, Direction = direction });
            var frame = new PresentationVideoTransitionFrame(kind, 0, plan);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
            Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
            var mid = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            var (x, y) = direction switch
            {
                TransitionDirection.Right => (0, 4),
                TransitionDirection.Left => (7, 4),
                TransitionDirection.Down => (4, 0),
                _ => (4, 7)
            };
            if (kind == TransitionKind.Wipe)
                (x, y) = (7 - x, 7 - y);
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(mid, x, y));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(mid, 7 - x, 7 - y));
            var repeated = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
            Assert.Equal(Pixel(mid, x, y), Pixel(repeated, x, y));
            var swapped = renderer.Render(incoming, outgoing, frame with { Progress = 0.5 });
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(swapped, x, y));
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShapeAnimationPackageRendersInPainterOrder(bool useMotion)
    {
        await Session.Dispatch(() =>
        {
            var deck = Presentation.CreateEmpty();
            var slide = deck.Slides[0];
            slide.Shapes.Clear();
            foreach (var (id, color) in new[] { (1u, new SrgbColor(255, 0, 0)), (2u, new SrgbColor(0, 0, 255)) })
                slide.Shapes.Add(new SlideShape
                {
                    Id = id, AutoShapeKind = DrawingShapeKind.Rectangle,
                    ExtentCxEmu = deck.SlideSizeCxEmu, ExtentCyEmu = deck.SlideSizeCyEmu,
                    Fill = new ShapeFill.Solid(color), Outline = ShapeOutline.None.Instance
                });
            var motion = new MotionPath();
            motion.Segments.Add(MotionPathSegment.MoveTo(0, 0));
            motion.Segments.Add(MotionPathSegment.LineTo(0.5, 0));
            slide.Animations.Add(new ShapeAnimation
            {
                ShapeId = 2, Kind = useMotion ? AnimationKind.Motion : AnimationKind.Entrance,
                Preset = AnimationPreset.Fade, Motion = useMotion ? motion : null, DurationMs = 1000
            });
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
                new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
                (_, _, _, _) => throw new InvalidOperationException("Unexpected static rendering"), renderShapes: renderer);
            Assert.Empty(package.TimelineDiagnostics);
            using var zip = new System.IO.Compression.ZipArchive(new System.IO.MemoryStream(package.Bytes));
            byte[] Image(PresentationVideoFramePackageFrame frame)
            {
                using var input = zip.GetEntry(frame.FileName)!.Open();
                using var output = new System.IO.MemoryStream();
                input.CopyTo(output);
                return output.ToArray();
            }
            var first = package.Frames[0];
            var middle = Assert.Single(package.Frames, f => f.StartTime == TimeSpan.FromMilliseconds(500));
            var last = package.Frames[^1];
            byte[] Center(PresentationVideoFramePackageFrame f) => Pixel(Image(f), f.WidthPx / 2, f.HeightPx / 2);
            if (useMotion)
            {
                byte[] Left(PresentationVideoFramePackageFrame f) => Pixel(Image(f), f.WidthPx / 8, f.HeightPx / 2);
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, Left(first));
                Assert.Equal(new byte[] { 0, 0, 255, 255 }, Left(middle));
                Assert.Equal(new byte[] { 0, 0, 255, 255 }, Left(last));
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, Center(middle));
            }
            else
            {
                Assert.Equal(new byte[] { 0, 0, 255, 255 }, Center(first));
                var blend = Center(middle);
                Assert.InRange(blend[0], (byte)80, (byte)180);
                Assert.InRange(blend[2], (byte)80, (byte)180);
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, Center(last));
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CollidingInheritedIdsRemainVisibleInExport()
    {
        await Session.Dispatch(() =>
        {
            var deck = new Presentation();
            var master = new SlideMaster { Id = "master" };
            var layout = new SlideLayout { Id = "layout", MasterId = master.Id };
            var slide = new Slide { LayoutId = layout.Id, Background = new ShapeFill.Solid(new SrgbColor(255, 255, 255)) };
            long third = deck.SlideSizeCxEmu / 3;
            SlideShape Box(long x, SrgbColor color) => new()
            {
                Id = 42, OffsetXEmu = x, ExtentCxEmu = third, ExtentCyEmu = deck.SlideSizeCyEmu,
                Fill = new ShapeFill.Solid(color), Outline = ShapeOutline.None.Instance
            };
            master.Placeholders.Add(Box(0, new SrgbColor(255, 0, 0)));
            layout.Placeholders.Add(Box(third, new SrgbColor(0, 255, 0)));
            slide.Shapes.Add(Box(2 * third, new SrgbColor(0, 0, 255)));
            slide.Animations.Add(new ShapeAnimation
            {
                ShapeId = 42, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade, DurationMs = 1000
            });
            deck.Masters.Add(master);
            deck.Layouts.Add(layout);
            deck.Slides.Add(slide);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
                new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
                (_, _, _, _) => throw new InvalidOperationException("Unexpected static rendering"), renderShapes: renderer);
            Assert.Empty(package.TimelineDiagnostics);
            using var zip = new System.IO.Compression.ZipArchive(new System.IO.MemoryStream(package.Bytes));
            byte[] Image(PresentationVideoFramePackageFrame frame)
            {
                using var input = zip.GetEntry(frame.FileName)!.Open();
                using var output = new System.IO.MemoryStream();
                input.CopyTo(output);
                return output.ToArray();
            }
            var first = package.Frames[0];
            var image = Image(first);
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Pixel(image, first.WidthPx / 6, first.HeightPx / 2));
            Assert.Equal(new byte[] { 0, 255, 0, 255 }, Pixel(image, first.WidthPx / 2, first.HeightPx / 2));
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, Pixel(image, first.WidthPx * 5 / 6, first.HeightPx / 2));
            var last = package.Frames[^1];
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Pixel(Image(last), last.WidthPx * 5 / 6, last.HeightPx / 2));
        }, CancellationToken.None);
    }

    private static byte[] Solid(Color color, int width = 8, int height = 8, bool centerStripe = false)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
        using (var context = bitmap.CreateDrawingContext())
        {
            context.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, width, height));
            if (centerStripe)
                context.DrawRectangle(Brushes.Lime, null, new Rect(width / 3, 0, width / 3, height));
        }
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return stream.ToArray();
    }

    private static byte[] Pixel(byte[] png, int x, int y)
    {
        using var stream = new MemoryStream(png);
        using var bitmap = new Bitmap(stream);
        var size = bitmap.PixelSize;
        var pixels = new byte[size.Width * size.Height * 4];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var target = new PinnedFramebuffer(handle.AddrOfPinnedObject(), size);
            bitmap.CopyPixels(target);
        }
        finally { handle.Free(); }
        return pixels.AsSpan((y * size.Width + x) * 4, 4).ToArray();
    }

    private sealed class PinnedFramebuffer(IntPtr address, PixelSize size) : ILockedFramebuffer
    {
        public IntPtr Address => address;
        public PixelSize Size => size;
        public int RowBytes => size.Width * 4;
        public Vector Dpi => new(96, 96);
        public PixelFormat Format => PixelFormat.Bgra8888;
        public AlphaFormat AlphaFormat => AlphaFormat.Premul;
        public void Dispose() { }
    }
}
