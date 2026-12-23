using System.Buffers.Binary;
using Avalonia;
using FreeX.App.Avalonia;

namespace FreeX.App.Avalonia.Tests;

public sealed class ImageDpiTests
{
    [Fact]
    public void MissingMetadataUsesValidDecoderDensity()
    {
        Assert.Equal((144d, 192d), ImageDpi.GetDpi([1, 2, 3], 144, 192));
        Assert.Equal((96d, 96d), ImageDpi.GetDpi([1, 2, 3], double.NaN, 0));
    }

    [Fact]
    public void PngPhysicalDensityControlsEachLogicalDimension()
    {
        var png = PngWithDensity(7560, 3780, 1);
        var size = ImageDpi.GetLogicalSize(png, 192, 96);
        Assert.Equal(192 * 96 / (7560 * 0.0254), size.Width, precision: 6);
        Assert.Equal(96 * 96 / (3780 * 0.0254), size.Height, precision: 6);
    }

    [Fact]
    public void PngInvalidDensityFallsBackPerAxis()
    {
        var size = ImageDpi.GetLogicalSize(PngWithDensity(uint.MaxValue, 3780, 1), 192, 96);
        Assert.Equal(192, size.Width);
        Assert.Equal(96 * 96 / (3780 * 0.0254), size.Height, precision: 6);
        Assert.Equal(new Size(192, 96), ImageDpi.GetLogicalSize(PngWithDensity(7560, 7560, 0), 192, 96));
        Assert.Equal(new Size(192, 96), ImageDpi.GetLogicalSize(PngWithDensity(0, 0, 1), 192, 96));
    }

    [Theory]
    [InlineData(1, 192, 96, 96, 96)]
    [InlineData(2, 100, 50, 192 * 96 / 254.0, 96 * 96 / 127.0)]
    [InlineData(0, 192, 96, 192, 96)]
    public void JfifDensitySupportsInchesAndCentimetres(int unit, int x, int y, double width, double height)
    {
        var jpeg = Jfif((byte)unit, (ushort)x, (ushort)y);
        var size = ImageDpi.GetLogicalSize(jpeg, 192, 96);
        Assert.Equal(width, size.Width, precision: 6);
        Assert.Equal(height, size.Height, precision: 6);
    }

    [Fact]
    public void TruncatedAndUnknownMetadataFallsBackSafely()
    {
        var png = PngWithDensity(7560, 7560, 1);
        for (var length = 0; length < png.Length; length++)
            Assert.Equal(new Size(192, 96), ImageDpi.GetLogicalSize(png.AsSpan(0, length), 192, 96));
        var jpeg = Jfif(1, 192, 192);
        for (var length = 0; length < jpeg.Length; length++)
            Assert.Equal(new Size(192, 96), ImageDpi.GetLogicalSize(jpeg.AsSpan(0, length), 192, 96));
        Assert.Equal(new Size(192, 96), ImageDpi.GetLogicalSize([1, 2, 3], 192, 96));
    }

    // Metadata-only fixtures include the complete chunk framing. The reader does not decode pixels.
    private static byte[] PngWithDensity(uint x, uint y, byte unit)
    {
        var bytes = new byte[8 + 12 + 9];
        new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8), 9);
        "pHYs"u8.CopyTo(bytes.AsSpan(12));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16), x);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20), y);
        bytes[24] = unit;
        return bytes;
    }

    private static byte[] Jfif(byte unit, ushort x, ushort y)
    {
        var bytes = new byte[20];
        bytes[0] = 0xff;
        bytes[1] = 0xd8;
        bytes[2] = 0xff;
        bytes[3] = 0xe0;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4), 16);
        "JFIF\0"u8.CopyTo(bytes.AsSpan(6));
        bytes[11] = 1;
        bytes[12] = 2;
        bytes[13] = unit;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(14), x);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(16), y);
        return bytes;
    }
}
