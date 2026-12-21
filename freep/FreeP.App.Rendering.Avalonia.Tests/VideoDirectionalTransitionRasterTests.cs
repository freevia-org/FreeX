using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Avalonia;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Rendering.Avalonia.Tests;

public sealed class VideoDirectionalTransitionRasterTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(SlideHeadlessApp).Assembly);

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

    private static byte[] Solid(Color color)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(8, 8));
        using (var context = bitmap.CreateDrawingContext())
            context.DrawRectangle(new SolidColorBrush(color), null, new Rect(0, 0, 8, 8));
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return stream.ToArray();
    }

    private static byte[] Pixel(byte[] png, int x, int y)
    {
        using var stream = new MemoryStream(png);
        using var bitmap = new Bitmap(stream);
        var pixels = new byte[8 * 8 * 4];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var target = new PinnedFramebuffer(handle.AddrOfPinnedObject());
            bitmap.CopyPixels(target);
        }
        finally { handle.Free(); }
        return pixels.AsSpan((y * 8 + x) * 4, 4).ToArray();
    }

    private sealed class PinnedFramebuffer(IntPtr address) : ILockedFramebuffer
    {
        public IntPtr Address => address;
        public PixelSize Size => new(8, 8);
        public int RowBytes => 32;
        public Vector Dpi => new(96, 96);
        public PixelFormat Format => PixelFormat.Bgra8888;
        public AlphaFormat AlphaFormat => AlphaFormat.Premul;
        public void Dispose() { }
    }
}
