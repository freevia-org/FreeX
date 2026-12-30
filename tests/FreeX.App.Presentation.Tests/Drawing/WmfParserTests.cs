using System.Buffers.Binary;
using System.Text;
using Free.Shared.Metafiles;
using FluentAssertions;

namespace FreeX.App.Presentation.Tests.Drawing;

public sealed class WmfParserTests
{
    [Fact]
    public void TryParse_RejectsInvalidHeaderChecksumAndTruncatedRecords()
    {
        WmfParser.TryParse(null).Should().BeNull();
        WmfParser.TryParse([1, 2, 3]).Should().BeNull();
        var bytes = new Wmf().Record(0x041B, Words(30, 40, 10, 20)).Build();
        WmfParser.IsWmf(bytes).Should().BeTrue();
        WmfParser.TryParse(bytes[..^1]).Should().BeNull();
        bytes[20] ^= 1;
        WmfParser.TryParse(bytes).Should().BeNull();
        bytes = new Wmf().Record(0x041B, Words(30, 40, 10, 20)).Build();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40), uint.MaxValue);
        WmfParser.TryParse(bytes).Should().BeNull();
    }

    [Fact]
    public void TryParse_MapsWindowToViewportAndRestoresSelectedObjects()
    {
        var file = new Wmf()
            .Record(0x0103, Words(8))
            .Record(0x020B, Words(0, 500))
            .Record(0x020C, Words(1000, 1000))
            .Record(0x020D, Words(0, 0))
            .Record(0x020E, Words(100, 100))
            .Record(0x02FC, Words(0).Concat(new byte[] { 10, 20, 30, 0 }).Concat(Words(0)).ToArray())
            .Record(0x012D, Words(0))
            .Record(0x001E)
            .Record(0x012D, Words(unchecked((short)0x8004)))
            .Record(0x041B, Words(500, 1500, 0, 500))
            .Record(0x0127, Words(-1))
            .Record(0x041B, Words(500, 1500, 0, 500))
            .Build();

        var drawing = WmfParser.TryParse(file)!;
        drawing.Bounds.Should().Be(new MetafileRect(0, 0, 100, 100));
        var paths = drawing.Commands.OfType<MetafilePathCommand>().ToArray();
        paths.Should().HaveCount(2);
        paths[0].Fill.Should().Be(new MetafileColor(0, 0, 0));
        paths[1].Fill.Should().Be(new MetafileColor(10, 20, 30));
        paths[1].Figures.Single().Points.Should().Equal(
            new MetafilePoint(0, 0), new MetafilePoint(100, 0),
            new MetafilePoint(100, 50), new MetafilePoint(0, 50));
    }

    [Fact]
    public void TryParse_ReadsTextAndAlignmentFromWindowsAnsi()
    {
        var font = new byte[50];
        Words(-20, 0, 0, 0, 700).CopyTo(font, 0);
        font[10] = 1;
        Encoding.ASCII.GetBytes("Arial").CopyTo(font, 18);
        var file = new Wmf().Record(0x02FB, font).Record(0x012D, Words(0))
            .Record(0x0102, Words(1)) // transparent background
            .Record(0x012E, Words(6 | 24))
            .Record(0x0209, [0, 0, 255, 0])
            .Record(0x0521, [2, 0, 0xE9, (byte)'!', .. Words(50, 25)]).Build();

        var text = WmfParser.TryParse(file)!.Commands.OfType<MetafileTextCommand>().Single();
        text.Text.Should().Be("é!");
        text.FontFamily.Should().Be("Arial");
        text.EmHeight.Should().Be(20);
        text.FontWeight.Should().Be(700);
        text.Italic.Should().BeTrue();
        text.Color.Should().Be(new MetafileColor(0, 0, 255));
        text.Anchor.Should().Be(MetafileTextAnchor.Center);
        text.Baseline.Should().Be(MetafileTextBaseline.Baseline);
        (text.X, text.Y).Should().Be((25, 50));
    }

    [Fact]
    public void TryParse_RejectsImplicitOpaqueTextBackground()
    {
        var file = new Wmf().Record(0x0521, [1, 0, (byte)'A', 0, .. Words(20, 10)]).Build();
        WmfParser.TryParse(file).Should().BeNull();
    }

    [Fact]
    public void TryParse_ReadsPolygonsAndLinesWithoutFillingPolylines()
    {
        var file = new Wmf().Record(0x0324, Words(3, 0, 0, 20, 0, 20, 10))
            .Record(0x0325, Words(2, 5, 6, 8, 9)).Build();
        var paths = WmfParser.TryParse(file)!.Commands.OfType<MetafilePathCommand>().ToArray();
        paths[0].Figures.Single().IsClosed.Should().BeTrue();
        paths[0].Fill.Should().NotBeNull();
        paths[1].Figures.Single().IsClosed.Should().BeFalse();
        paths[1].Fill.Should().BeNull();
    }

    [Fact]
    public void TryParse_FlattensRoundedRectanglesAndArcs()
    {
        var file = new Wmf().Record(0x061C, Words(10, 10, 40, 50, 0, 0))
            .Record(0x0817, Words(0, 25, 20, 50, 40, 50, 0, 0))
            .Record(0x081A, Words(0, 25, 20, 50, 40, 50, 0, 0)).Build();
        var paths = WmfParser.TryParse(file)!.Commands.OfType<MetafilePathCommand>().ToArray();
        paths.Should().HaveCount(3);
        paths[0].Figures.Single().IsClosed.Should().BeTrue();
        paths[0].Figures.Single().Points.Should().HaveCountGreaterThan(4);
        paths[1].Figures.Single().IsClosed.Should().BeFalse();
        paths[1].Fill.Should().BeNull();
        paths[2].Figures.Single().IsClosed.Should().BeTrue();
        paths[2].Figures.Single().Points[^1].Should().Be(new MetafilePoint(25, 20));
    }

    [Fact]
    public void TryParse_DecodesFullSourceCopyDib()
    {
        var dib = new byte[44];
        BinaryPrimitives.WriteUInt32LittleEndian(dib, 40);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14), 24);
        dib[42] = 255; // red in BGR
        var payload = new byte[] { 0x20, 0, 0xCC, 0, 0, 0 }
            .Concat(Words(1, 1, 0, 0, 20, 30, 5, 6)).Concat(dib).ToArray();
        var image = WmfParser.TryParse(new Wmf().Record(0x0F43, payload).Build())!
            .Commands.OfType<MetafileImageCommand>().Single();
        image.Destination.Should().Be(new MetafileRect(6, 5, 30, 20));
        image.Pixels.Should().Equal(0, 0, 255, 255);
    }

    [Theory]
    [InlineData(0x0415)] // clipping
    [InlineData(0x061D)] // unsupported raster operation
    [InlineData(0x02FF)] // unknown
    public void TryParse_RejectsUnsupportedRecordsInsteadOfReturningPartialDrawing(int function)
    {
        var file = new Wmf().Record(0x041B, Words(20, 20, 0, 0)).Record((ushort)function).Build();
        WmfParser.TryParse(file).Should().BeNull();
    }

    [Fact]
    public void TryParse_RejectsInvalidObjectAndOversizedBitmap()
    {
        WmfParser.TryParse(new Wmf().Record(0x012D, Words(7)).Build()).Should().BeNull();
        var dib = new byte[40];
        BinaryPrimitives.WriteUInt32LittleEndian(dib, 40);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), 10000);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), 10000);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14), 24);
        var payload = new byte[] { 0x20, 0, 0xCC, 0, 0, 0 }
            .Concat(Words(10000, 10000, 0, 0, 20, 30, 5, 6)).Concat(dib).ToArray();
        WmfParser.TryParse(new Wmf().Record(0x0F43, payload).Build()).Should().BeNull();
    }

    private static byte[] Words(params short[] words)
    {
        var bytes = new byte[words.Length * 2];
        for (var i = 0; i < words.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), words[i]);
        return bytes;
    }

    private sealed class Wmf
    {
        private readonly List<byte[]> records = [];
        public Wmf Record(ushort function, params byte[] payload)
        {
            var record = new byte[6 + payload.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(record, (uint)(record.Length / 2));
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(4), function);
            payload.CopyTo(record, 6);
            records.Add(record);
            return this;
        }

        public byte[] Build()
        {
            var size = 22 + 18 + records.Sum(r => r.Length) + 6;
            var bytes = new byte[size];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, 0x9AC6CDD7);
            Words(0, 0, 100, 100, 100).CopyTo(bytes, 6);
            ushort checksum = 0;
            for (var i = 0; i < 20; i += 2)
                checksum ^= BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i));
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(20), checksum);
            Words(1, 9, 0x300).CopyTo(bytes, 22);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(28), (uint)((size - 22) / 2));
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(32), 8);
            var offset = 40;
            foreach (var record in records)
            {
                record.CopyTo(bytes, offset);
                offset += record.Length;
            }
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), 3); // EOF
            return bytes;
        }
    }
}
