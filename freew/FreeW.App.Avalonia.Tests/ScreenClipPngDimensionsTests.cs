using System.Buffers.Binary;
using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia.Tests;

public sealed class ScreenClipPngDimensionsTests
{
    private static byte[] Header(uint width, uint height)
    {
        byte[] png = new byte[33];
        new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }.CopyTo(png, 0);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(8, 4), 13);
        "IHDR"u8.CopyTo(png.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16, 4), width);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(20, 4), height);
        return png;
    }

    [Fact]
    public void ReadsBackingRasterDimensionsFromPngHeader()
    {
        ScreenClipPngDimensions.TryRead(Header(200, 100), out var width, out var height).Should().BeTrue();
        width.Should().Be(200);
        height.Should().Be(100);
    }

    [Fact]
    public void RejectsInvalidOrTruncatedHeadersAndDimensions()
    {
        ScreenClipPngDimensions.TryRead([], out _, out _).Should().BeFalse();
        ScreenClipPngDimensions.TryRead(Header(0, 100), out _, out _).Should().BeFalse();
        ScreenClipPngDimensions.TryRead(Header(uint.MaxValue, 100), out _, out _).Should().BeFalse();
        ScreenClipPngDimensions.TryRead(Header(20, 10).AsSpan(0, 24), out _, out _).Should().BeFalse();
        var wrongType = Header(20, 10);
        wrongType[12] = 0;
        ScreenClipPngDimensions.TryRead(wrongType, out _, out _).Should().BeFalse();
    }
}
