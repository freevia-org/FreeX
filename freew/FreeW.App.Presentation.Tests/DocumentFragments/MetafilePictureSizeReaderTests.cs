using System.Buffers.Binary;
using FreeW.App.Presentation.DocumentFragments;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.DocumentFragments;

public sealed class MetafilePictureSizeReaderTests
{
    [Fact]
    public void PlaceableWmfUsesUnitsPerInchAndSignedBounds()
    {
        var bytes = Wmf();
        Assert.True(MetafilePictureSizeReader.TryRead(ImageFormat.Wmf, bytes, out var facts));
        Assert.Equal(new FreeWPictureDecoderFacts(192, 96), facts);
    }

    [Fact]
    public void EmfUsesPhysicalFrameInsteadOfDeviceBounds()
    {
        var bytes = Emf();
        Assert.True(MetafilePictureSizeReader.TryRead(ImageFormat.Emf, bytes, out var facts));
        Assert.Equal(new FreeWPictureDecoderFacts(192, 96), facts);
    }

    [Fact]
    public void TruncatedInvalidAndOverflowHeadersAreUnavailable()
    {
        var wmf = Wmf();
        Assert.False(MetafilePictureSizeReader.TryRead(ImageFormat.Wmf, wmf.AsSpan(0, 39), out _));
        wmf[20] ^= 1;
        Assert.False(MetafilePictureSizeReader.TryRead(ImageFormat.Wmf, wmf, out _));

        var emf = Emf();
        Assert.False(MetafilePictureSizeReader.TryRead(ImageFormat.Emf, emf.AsSpan(0, 87), out _));
        BinaryPrimitives.WriteUInt32LittleEndian(emf.AsSpan(48), uint.MaxValue);
        Assert.False(MetafilePictureSizeReader.TryRead(ImageFormat.Emf, emf, out _));

        emf = Emf();
        BinaryPrimitives.WriteInt32LittleEndian(emf.AsSpan(24), int.MinValue);
        BinaryPrimitives.WriteInt32LittleEndian(emf.AsSpan(32), int.MaxValue);
        Assert.False(MetafilePictureSizeReader.TryRead(ImageFormat.Emf, emf, out _));
        Assert.False(MetafilePictureSizeReader.TryRead(ImageFormat.Png, emf, out _));
    }

    private static byte[] Wmf()
    {
        var bytes = new byte[46];
        U32(bytes, 0, 0x9AC6CDD7);
        I16(bytes, 6, -720);
        I16(bytes, 8, -360);
        I16(bytes, 10, 720);
        I16(bytes, 12, 360);
        U16(bytes, 14, 720);
        ushort checksum = 0;
        for (var i = 0; i < 20; i += 2)
            checksum ^= BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i));
        U16(bytes, 20, checksum);
        U16(bytes, 22, 1);
        U16(bytes, 24, 9);
        U16(bytes, 26, 0x300);
        U32(bytes, 28, 12);
        U32(bytes, 40, 3); // EOF record size in words
        return bytes;
    }

    private static byte[] Emf()
    {
        var bytes = new byte[108];
        U32(bytes, 0, 1);
        U32(bytes, 4, 88);
        I32(bytes, 24, -2540);
        I32(bytes, 28, -1270);
        I32(bytes, 32, 2540);
        I32(bytes, 36, 1270);
        U32(bytes, 40, 0x464D4520);
        U32(bytes, 48, 108);
        U32(bytes, 52, 2);
        U32(bytes, 88, 14); // EMR_EOF
        U32(bytes, 92, 20);
        return bytes;
    }

    private static void U16(byte[] b, int i, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(i), v);
    private static void I16(byte[] b, int i, short v) => BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(i), v);
    private static void U32(byte[] b, int i, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(i), v);
    private static void I32(byte[] b, int i, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(i), v);
}
