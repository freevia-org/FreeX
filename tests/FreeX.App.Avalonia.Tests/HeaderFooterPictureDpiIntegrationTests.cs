using System.Buffers.Binary;
using System.Reflection;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using FluentAssertions;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class HeaderFooterPictureDpiIntegrationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DecodeHeaderFooterPictureSize_UsesPngPhysicalDensityOrDefaultsWhenUnitIsUnknown(bool physicalUnits)
    {
        await Session.Dispatch(() =>
        {
            var png = CreatePng(physicalUnits);
            // The headless backend may use a 1x1 bitmap stub. Use the same decoded pixel
            // dimensions as the production entry point while independently checking density.
            using var stream = new MemoryStream(png);
            using var bitmap = new Bitmap(stream);
            var method = typeof(MainWindow).GetMethod("DecodeHeaderFooterPictureSize", BindingFlags.NonPublic | BindingFlags.Static)!;
            var (width, height) = ((double, double))method.Invoke(null, [png])!;
            var expectedWidth = bitmap.PixelSize.Width * 96.0 / (physicalUnits ? 7560 * 0.0254 : 96);
            var expectedHeight = bitmap.PixelSize.Height * 96.0 / (physicalUnits ? 3780 * 0.0254 : 96);
            width.Should().BeApproximately(expectedWidth, 0.0001);
            height.Should().BeApproximately(expectedHeight, 0.0001);
        }, CancellationToken.None);
    }

    [Fact]
    public void ResolveHeaderFooterPictureSize_RejectsNonPositiveDimensions()
    {
        var method = typeof(MainWindow).GetMethod("ResolveHeaderFooterPictureSize", BindingFlags.NonPublic | BindingFlags.Static)!;
        var result = ((double, double))method.Invoke(null, [0, 10, 192.0, 96.0])!;
        result.Should().Be((160.0, 80.0));
    }

    private static byte[] CreatePng(bool physicalUnits)
    {
        using var bitmap = new SKBitmap(32, 16);
        bitmap.Erase(SKColors.Blue);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var png = encoded.ToArray();
        var chunk = new byte[21];
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(0, 4), 9);
        "pHYs"u8.CopyTo(chunk.AsSpan(4, 4));
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(8, 4), 7560);
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(12, 4), 3780);
        chunk[16] = physicalUnits ? (byte)1 : (byte)0;
        uint crc = uint.MaxValue;
        foreach (var b in chunk.AsSpan(4, 13))
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
        }
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(17, 4), ~crc);
        return [.. png.AsSpan(0, 33), .. chunk, .. png.AsSpan(33)];
    }
}
