using System.Reflection;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using FreeX.App.Services;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class InsertPictureSourceDpiTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    // Valid 4×2 PNG with pHYs of 7560 × 3780 pixels per metre.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAQAAAACCAYAAAB/qH1jAAAACXBIWXMAAB2IAAAOxAG7h0JfAAAAEElEQVR4nGNgYGD4j4ZRBQB7pgf5fzpslgAAAABJRU5ErkJggg==");

    [Fact]
    public async Task PictureAndEmbeddedPreviewSizeResolverUsesSourceDensity()
    {
        await Session.Dispatch(() =>
        {
            using var stream = new MemoryStream(Png);
            using var bitmap = new Bitmap(stream);
            // The headless backend may substitute a 1×1 bitmap. Use its decoded pixel dimensions
            // while checking the original PNG's independent horizontal and vertical densities.
            var expectedWidth = bitmap.PixelSize.Width * 96d / (7560 * 0.0254);
            var expectedHeight = bitmap.PixelSize.Height * 96d / (3780 * 0.0254);
            var resolved = Assert.IsType<PictureInsertionSize>(Invoke("ResolveDecodedPictureSize", bitmap, Png));
            Assert.Equal(expectedWidth, resolved.Width, precision: 6);
            Assert.Equal(expectedHeight, resolved.Height, precision: 6);

            var inserted = Assert.IsType<PictureInsertionSize>(Invoke("DecodePictureSize", Png));
            Assert.Equal(resolved, inserted);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PictureSizeWithoutDensityUsesDefaultDpi()
    {
        await Session.Dispatch(() =>
        {
            // Remove the complete pHYs chunk following IHDR.
            var plain = Png[..33].Concat(Png[54..]).ToArray();
            using var stream = new MemoryStream(plain);
            using var bitmap = new Bitmap(stream);
            var resolved = Assert.IsType<PictureInsertionSize>(Invoke("ResolveDecodedPictureSize", bitmap, plain));
            Assert.Equal((double)bitmap.PixelSize.Width, resolved.Width);
            Assert.Equal((double)bitmap.PixelSize.Height, resolved.Height);
        }, CancellationToken.None);
    }

    private static object? Invoke(string method, params object[] args) =>
        (typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException($"Missing {method}.")).Invoke(null, args);
}
