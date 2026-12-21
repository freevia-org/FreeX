using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FreeP.App.Compositor;
using FreeP.App.Host;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Host.Tests;

public sealed class VideoDirectionalTransitionRasterTests
{
    [Theory]
    [InlineData(TransitionKind.PageCurlSingle, TransitionDirection.Right)]
    [InlineData(TransitionKind.PageCurlSingle, TransitionDirection.Left)]
    [InlineData(TransitionKind.PageCurlSingle, TransitionDirection.Up)]
    [InlineData(TransitionKind.PageCurlSingle, TransitionDirection.Down)]
    [InlineData(TransitionKind.PageCurlDouble, TransitionDirection.Right)]
    [InlineData(TransitionKind.PageCurlDouble, TransitionDirection.Left)]
    [InlineData(TransitionKind.PageCurlDouble, TransitionDirection.Up)]
    [InlineData(TransitionKind.PageCurlDouble, TransitionDirection.Down)]
    public void PageCurlUsesTypedOutgoingGeometry(TransitionKind kind, TransitionDirection direction)
    {
        var transition = new SlideTransition { Kind = kind, Direction = direction };
        var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
        var outgoing = Solid(255, 0, 0);
        var incoming = Solid(0, 0, 255);
        using var renderer = new WpfVideoTransitionRenderer(CancellationToken.None);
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
    public void CoverAndUncoverUseDirectionalPixels(TransitionKind kind, TransitionDirection direction)
    {
        var transition = new SlideTransition { Kind = kind, Direction = direction };
        var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
        var outgoing = Solid(255, 0, 0);
        var incoming = Solid(0, 0, 255);
        using var renderer = new WpfVideoTransitionRenderer(CancellationToken.None);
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
    }

    [Theory]
    [InlineData(TransitionDirection.Horizontal, TransitionDirection.In)]
    [InlineData(TransitionDirection.Horizontal, TransitionDirection.Out)]
    [InlineData(TransitionDirection.Vertical, TransitionDirection.In)]
    [InlineData(TransitionDirection.Vertical, TransitionDirection.Out)]
    public void SplitUsesOrientationAndDirection(TransitionDirection orientation, TransitionDirection direction)
    {
        var transition = new SlideTransition { Kind = TransitionKind.Split, SplitOrientation = orientation, Direction = direction };
        var frame = PresentationVideoTransitionFrame.Create(transition, SlideShowPlaybackPlanner.PlanTransition(transition));
        var outgoing = Solid(255, 0, 0);
        var incoming = Solid(0, 0, 255);
        using var renderer = new WpfVideoTransitionRenderer(CancellationToken.None);
        Assert.Equal(outgoing, renderer.Render(outgoing, incoming, frame));
        Assert.Equal(incoming, renderer.Render(outgoing, incoming, frame with { Progress = 1 }));
        var middle = renderer.Render(outgoing, incoming, frame with { Progress = 0.5 });
        bool horizontal = orientation == TransitionDirection.Horizontal;
        var edge = horizontal ? Pixel(middle, 0, 4) : Pixel(middle, 4, 0);
        var center = Pixel(middle, 3, 3);
        Assert.Equal(direction == TransitionDirection.Out ? new byte[] { 0, 0, 255, 255 } : new byte[] { 255, 0, 0, 255 }, edge);
        Assert.Equal(direction == TransitionDirection.Out ? new byte[] { 255, 0, 0, 255 } : new byte[] { 0, 0, 255, 255 }, center);
    }

    [Fact]
    public void ThroughBlackReachesBlackAtMidpointAndHonorsCancellation()
    {
        var plan = SlideShowPlaybackPlanner.PlanTransition(new SlideTransition { Kind = TransitionKind.Fade });
        var frame = new PresentationVideoTransitionFrame(TransitionKind.Fade, 0.5, plan) { FadeThroughBlack = true };
        using var renderer = new WpfVideoTransitionRenderer(CancellationToken.None);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, Pixel(renderer.Render(Solid(255, 0, 0), Solid(0, 0, 255), frame), 4, 4));
        using var cancelled = new WpfVideoTransitionRenderer(new CancellationToken(true));
        Assert.Throws<OperationCanceledException>(() => cancelled.Render([], [], frame));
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
    public void DirectionalFramesContainExpectedPixels(TransitionKind kind, TransitionDirection direction)
    {
        var outgoing = Solid(255, 0, 0);
        var incoming = Solid(0, 0, 255);
        var plan = SlideShowPlaybackPlanner.PlanTransition(new SlideTransition { Kind = kind, Direction = direction });
        var frame = new PresentationVideoTransitionFrame(kind, 0, plan);
        using var renderer = new WpfVideoTransitionRenderer(CancellationToken.None);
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
    }

    private static byte[] Solid(byte red, byte green, byte blue)
    {
        var pixels = new byte[8 * 8 * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = blue;
            pixels[i + 1] = green;
            pixels[i + 2] = red;
            pixels[i + 3] = 255;
        }
        var image = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgra32, null, pixels, 32);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static byte[] Pixel(byte[] png, int x, int y)
    {
        using var stream = new MemoryStream(png);
        var image = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[8 * 8 * 4];
        converted.CopyPixels(pixels, 32, 0);
        return pixels.AsSpan((y * 8 + x) * 4, 4).ToArray();
    }
}
