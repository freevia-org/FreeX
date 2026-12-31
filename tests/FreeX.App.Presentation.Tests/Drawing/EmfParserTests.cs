using System.Text;
using FluentAssertions;
using FreeX.App.Presentation.Drawing;
using Free.Shared.Metafiles;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Drawing;

public sealed class EmfParserTests
{
    [Fact]
    public void TryParse_RejectsNonEmfData()
    {
        EmfParser.TryParse(null).Should().BeNull();
        EmfParser.TryParse([1, 2, 3]).Should().BeNull();
        EmfParser.TryParse(new byte[200]).Should().BeNull();
    }

    [Fact]
    public void SupportedRecords_RejectsUnknownStateAndMalformedEnvelopes()
    {
        var supported = new EmfBuilder(100, 100);
        supported.Rectangle(0, 0, 50, 50);
        var valid = supported.Build();
        EmfParser.TryParseSupportedRecords(valid).Should().NotBeNull();

        var clipped = new EmfBuilder(100, 100);
        clipped.Rectangle(0, 0, 50, 50);
        clipped.Record(67, new byte[4]); // SELECTCLIPPATH is not rendered.
        var unsupported = clipped.Build();
        EmfParser.TryParse(unsupported).Should().NotBeNull(); // Existing best-effort behavior.
        EmfParser.TryParseSupportedRecords(unsupported).Should().BeNull();

        var truncated = valid[..^4];
        EmfParser.TryParseSupportedRecords(truncated).Should().BeNull();
        var invalidSize = (byte[])valid.Clone();
        BitConverter.GetBytes(4).CopyTo(invalidSize, 92);
        EmfParser.TryParseSupportedRecords(invalidSize).Should().BeNull();
        var wrongCount = (byte[])valid.Clone();
        BitConverter.GetBytes(1).CopyTo(wrongCount, 52);
        EmfParser.TryParseSupportedRecords(wrongCount).Should().BeNull();
    }

    [Fact]
    public void SupportedRecords_AcceptsHandledTextPathsAndDibs()
    {
        var emf = new EmfBuilder(100, 100);
        emf.CreateFont(1, -12, 400, "Arial");
        emf.Select(1);
        emf.TextOut(10, 20, "Hello");
        emf.Record(59);
        emf.MoveTo(0, 0);
        emf.LineTo(20, 20);
        emf.Record(60);
        emf.Record(64, new byte[16]);
        emf.StretchDiBits(0, 0, 10, 10, Dib24(1, 1, [(255, 0, 0)]), 0x00CC0020);
        var drawing = EmfParser.TryParseSupportedRecords(emf.Build());
        drawing.Should().NotBeNull();
        drawing!.Commands.OfType<MetafileTextCommand>().Should().ContainSingle();
        drawing.Commands.OfType<MetafilePathCommand>().Should().ContainSingle();
        drawing.Commands.OfType<MetafileImageCommand>().Should().ContainSingle();
    }

    [Theory]
    [InlineData(32)] // xSrc
    [InlineData(36)] // ySrc
    [InlineData(40)] // cxSrc
    [InlineData(44)] // cySrc
    [InlineData(64)] // DIB_PAL_COLORS
    public void SupportedRecords_RejectsPartialOrUnsupportedDibSource(int fieldOffset)
    {
        var emf = new EmfBuilder(100, 100);
        emf.StretchDiBits(0, 0, 10, 10, Dib24(2, 1, [(255, 0, 0), (0, 0, 255)]), 0x00CC0020);
        var bytes = emf.Build();
        BitConverter.GetBytes(fieldOffset == 44 ? 2 : 1).CopyTo(bytes, 88 + fieldOffset);
        EmfParser.TryParseSupportedRecords(bytes).Should().BeNull();
    }

    [Theory]
    [InlineData(80, 68)] // start scan
    [InlineData(80, 72)] // scan count
    [InlineData(77, 44)] // xSrc
    [InlineData(77, 52)] // source transform
    [InlineData(114, 100)] // source width
    public void SupportedRecords_RejectsPartialScansAndTransformedSources(int type, int field)
    {
        var dib = Dib24(2, 1, [(255, 0, 0), (0, 0, 255)]);
        var fixedSize = type == 80 ? 76 : 108;
        var record = new byte[fixedSize + dib.Header.Length + dib.Bits.Length];
        void Put(int offset, int value) => BitConverter.GetBytes(value).CopyTo(record, offset);
        if (type == 80)
        {
            Put(40, 2); Put(44, 1);
            Put(48, fixedSize); Put(52, dib.Header.Length);
            Put(56, fixedSize + dib.Header.Length); Put(60, dib.Bits.Length);
            Put(72, 1);
        }
        else
        {
            Put(32, 2); Put(36, 1);
            Put(40, type == 77 ? unchecked((int)0x00CC0020) : 0);
            Put(52, BitConverter.SingleToInt32Bits(1));
            Put(64, BitConverter.SingleToInt32Bits(1));
            Put(84, fixedSize); Put(88, dib.Header.Length);
            Put(92, fixedSize + dib.Header.Length); Put(96, dib.Bits.Length);
            Put(100, 2); Put(104, 1);
        }
        dib.Header.CopyTo(record, fixedSize);
        dib.Bits.CopyTo(record, fixedSize + dib.Header.Length);
        var valid = new EmfBuilder(100, 100);
        valid.Record((uint)type, record[8..]);
        EmfParser.TryParseSupportedRecords(valid.Build()).Should().NotBeNull();
        Put(field, field == 72 ? 0 : 1);
        var invalid = new EmfBuilder(100, 100);
        invalid.Record((uint)type, record[8..]);
        EmfParser.TryParseSupportedRecords(invalid.Build()).Should().BeNull();
    }

    [Fact]
    public void SupportedRecords_RejectsAggregateBitmapAllocationBeforeDecoding()
    {
        // Two 4096x4096 1-bit DIBs fit in ~4 MiB of input but would allocate
        // 128 MiB of decoded BGRA pixels. Strict parsing allows 16 Mi pixels total.
        var header = new byte[48]; // BITMAPINFOHEADER plus two palette entries
        BitConverter.GetBytes(40).CopyTo(header, 0);
        BitConverter.GetBytes(4096).CopyTo(header, 4);
        BitConverter.GetBytes(4096).CopyTo(header, 8);
        BitConverter.GetBytes((short)1).CopyTo(header, 12);
        BitConverter.GetBytes((short)1).CopyTo(header, 14);
        var bits = new byte[4096 * 4096 / 8];
        var emf = new EmfBuilder(100, 100);
        emf.StretchDiBits(0, 0, 10, 10, (header, bits), 0x00CC0020);
        emf.StretchDiBits(0, 0, 10, 10, (header, bits), 0x00CC0020);
        EmfParser.TryParseSupportedRecords(emf.Build()).Should().BeNull();
    }

    [Fact]
    public void SupportedRecords_RejectsTruncatedDibPixels()
    {
        var emf = new EmfBuilder(100, 100);
        var dib = Dib24(2, 1, [(255, 0, 0), (0, 0, 255)]);
        emf.StretchDiBits(0, 0, 10, 10, (dib.Header, dib.Bits[..1]), 0x00CC0020);
        EmfParser.TryParseSupportedRecords(emf.Build()).Should().BeNull();
    }

    [Theory]
    [InlineData(0x04)] // ETO_CLIPPED
    [InlineData(0x10)] // ETO_GLYPH_INDEX
    [InlineData(0x2000)] // ETO_PDY
    public void SupportedRecords_RejectsUnplayedTextOptions(int flags)
    {
        var emf = new EmfBuilder(100, 100);
        emf.TextOut(10, 20, "Hello");
        var bytes = emf.Build();
        BitConverter.GetBytes(flags).CopyTo(bytes, 88 + 52);
        EmfParser.TryParse(bytes).Should().NotBeNull();
        EmfParser.TryParseSupportedRecords(bytes).Should().BeNull();
    }

    [Fact]
    public void SupportedRecords_RejectsPatternBrushAndDestinationDependentRasterOp()
    {
        var brush = new EmfBuilder(100, 100);
        brush.CreateBrush(1, 10, 20, 30);
        brush.Select(1);
        brush.Rectangle(0, 0, 50, 50);
        var patterned = brush.Build();
        BitConverter.GetBytes(2).CopyTo(patterned, 88 + 12); // BS_HATCHED
        EmfParser.TryParse(patterned).Should().NotBeNull();
        EmfParser.TryParseSupportedRecords(patterned).Should().BeNull();

        var blit = new EmfBuilder(100, 100);
        blit.StretchDiBits(0, 0, 10, 10, Dib24(1, 1, [(255, 0, 0)]), 0x00660046); // SRCINVERT
        var xor = blit.Build();
        EmfParser.TryParse(xor).Should().NotBeNull();
        EmfParser.TryParseSupportedRecords(xor).Should().BeNull();
    }

    [Fact]
    public void TryParse_MapsFrameToBoundsAndDrawsFilledRectangleWithSelectedPenAndBrush()
    {
        var emf = new EmfBuilder(frameWidthPixels: 100, frameHeightPixels: 50);
        emf.CreateBrush(1, r: 10, g: 20, b: 30);
        emf.CreatePen(2, width: 0, r: 200, g: 0, b: 0);
        emf.Select(1);
        emf.Select(2);
        emf.Rectangle(10, 5, 60, 25);

        var drawing = EmfParser.TryParse(emf.Build())!;

        drawing.Bounds.Width.Should().BeApproximately(100, 1);
        drawing.Bounds.Height.Should().BeApproximately(50, 1);
        var path = drawing.Commands.Should().ContainSingle().Which.Should().BeOfType<MetafilePathCommand>().Subject;
        path.Fill.Should().Be(new MetafileColor(10, 20, 30));
        path.Stroke.Should().Be(new MetafileColor(200, 0, 0));
        path.Figures.Should().ContainSingle().Which.Points.Should().Equal(
            new MetafilePoint(10, 5), new MetafilePoint(60, 5), new MetafilePoint(60, 25), new MetafilePoint(10, 25));
    }

    [Fact]
    public void TryParse_AppliesWindowAndViewportMapping()
    {
        var emf = new EmfBuilder(100, 100);
        emf.SetMapMode(8); // MM_ANISOTROPIC
        emf.SetWindowExt(1000, 1000);
        emf.SetViewportExt(100, 100);
        emf.SetWindowOrg(500, 0);
        emf.Rectangle(500, 0, 1500, 500);

        var drawing = EmfParser.TryParse(emf.Build())!;

        var points = drawing.Commands.OfType<MetafilePathCommand>().Single().Figures[0].Points;
        points[0].Should().Be(new MetafilePoint(0, 0));
        points[2].Should().Be(new MetafilePoint(100, 50));
    }

    [Fact]
    public void TryParse_ReadsTextWithFontColorAndAlignment()
    {
        var emf = new EmfBuilder(200, 100);
        emf.CreateFont(3, height: -20, weight: 700, face: "Calibri");
        emf.Select(3);
        emf.SetTextColor(0, 0, 255);
        emf.SetTextAlign(6 | 24); // TA_CENTER | TA_BASELINE
        emf.TextOut(100, 50, "Hello");

        var drawing = EmfParser.TryParse(emf.Build())!;

        var text = drawing.Commands.OfType<MetafileTextCommand>().Single();
        text.Text.Should().Be("Hello");
        text.X.Should().Be(100);
        text.Y.Should().Be(50);
        text.EmHeight.Should().Be(20);
        text.FontFamily.Should().Be("Calibri");
        text.FontWeight.Should().Be(700);
        text.Color.Should().Be(new MetafileColor(0, 0, 255));
        text.Anchor.Should().Be(MetafileTextAnchor.Center);
        text.Baseline.Should().Be(MetafileTextBaseline.Baseline);
    }

    [Fact]
    public void TryParse_ComposesIconMaskAndColorBlitsIntoOneTransparentBitmap()
    {
        var emf = new EmfBuilder(32, 32);
        // 2x1 mask: left pixel black (opaque), right pixel white (transparent).
        emf.StretchDiBits(0, 0, 32, 32, Dib24(2, 1, [(0, 0, 0), (255, 255, 255)]), rop: 0x008800C6);
        emf.StretchDiBits(0, 0, 32, 32, Dib24(2, 1, [(255, 0, 0), (0, 0, 0)]), rop: 0x00660046);

        var drawing = EmfParser.TryParse(emf.Build())!;

        var image = drawing.Commands.Should().ContainSingle().Which.Should().BeOfType<MetafileImageCommand>().Subject;
        image.PixelWidth.Should().Be(2);
        image.Destination.Should().Be(new MetafileRect(0, 0, 32, 32));
        image.Pixels.Should().Equal(0, 0, 255, 255, 0, 0, 0, 0);
    }

    [Fact]
    public void TryParse_CollectsPathBracketIntoOneFilledFigure()
    {
        var emf = new EmfBuilder(100, 100);
        emf.CreateBrush(1, 0, 128, 0);
        emf.Select(1);
        emf.Select(0x80000008); // NULL_PEN
        emf.Record(59); // BEGINPATH
        emf.MoveTo(0, 0);
        emf.LineTo(50, 0);
        emf.LineTo(50, 50);
        emf.Record(61); // CLOSEFIGURE
        emf.Record(60); // ENDPATH
        emf.Record(62, new byte[16]); // FILLPATH

        var drawing = EmfParser.TryParse(emf.Build())!;

        var path = drawing.Commands.OfType<MetafilePathCommand>().Single();
        path.Fill.Should().Be(new MetafileColor(0, 128, 0));
        path.Stroke.Should().BeNull();
        path.Figures.Should().ContainSingle().Which.Points.Should().HaveCount(3);
    }

    [Fact]
    public void DibDecoder_DecodesBottomUpPaletteBitmap()
    {
        // 1-bit 2x2, palette black/white, rows stored bottom-up.
        var header = new byte[40 + 8];
        BitConverter.GetBytes(40).CopyTo(header, 0);
        BitConverter.GetBytes(2).CopyTo(header, 4);
        BitConverter.GetBytes(2).CopyTo(header, 8);
        BitConverter.GetBytes((short)1).CopyTo(header, 12);
        BitConverter.GetBytes((short)1).CopyTo(header, 14);
        header[44] = header[45] = header[46] = 255; // palette[1] = white
        byte[] bits = [0b1000_0000, 0, 0, 0, 0b0100_0000, 0, 0, 0]; // bottom row: W B; top row: B W

        DibDecoder.TryDecode(header, bits, 1000, out var w, out var h, out var pixels, out _).Should().BeTrue();

        w.Should().Be(2);
        h.Should().Be(2);
        pixels!.Where((_, i) => i % 4 == 0).Should().Equal(0, 255, 255, 0);
    }

    [Fact]
    public void Planner_ChoosesMetafileRasterOrPlaceholder()
    {
        var emf = new EmfBuilder(10, 10);
        emf.Rectangle(0, 0, 5, 5);
        OleObjectPreviewPlanner.GetPlan(new OleObjectModel { PreviewImageBytes = emf.Build() })
            .Kind.Should().Be(OleObjectPreviewKind.Metafile);
        OleObjectPreviewPlanner.GetPlan(new OleObjectModel { PreviewImageBytes = [0x89, (byte)'P', (byte)'N', (byte)'G'] })
            .Kind.Should().Be(OleObjectPreviewKind.Raster);
        var placeholder = OleObjectPreviewPlanner.GetPlan(new OleObjectModel { ProgId = "Word.Document.12" });
        placeholder.Kind.Should().Be(OleObjectPreviewKind.Placeholder);
        placeholder.Label.Should().Be("Microsoft Word Document");
    }

    [Fact]
    public void Planner_RejectsEmptyAnchors()
    {
        var empty = new DrawingAnchorRange(new DrawingAnchorPoint(2, 0, 3, 0), new DrawingAnchorPoint(2, 0, 3, 0));
        OleObjectPreviewPlanner.TryCreateAnchorRange(new OleObjectModel { Anchor = empty }, out _).Should().BeFalse();
        var real = new DrawingAnchorRange(new DrawingAnchorPoint(2, 0, 3, 0), new DrawingAnchorPoint(4, 0, 6, 0));
        OleObjectPreviewPlanner.TryCreateAnchorRange(new OleObjectModel { Anchor = real }, out var anchor).Should().BeTrue();
        anchor.Should().Be(real);
    }

    private static (byte[] Header, byte[] Bits) Dib24(int width, int height, (byte R, byte G, byte B)[] pixels)
    {
        var header = new byte[40];
        BitConverter.GetBytes(40).CopyTo(header, 0);
        BitConverter.GetBytes(width).CopyTo(header, 4);
        BitConverter.GetBytes(-height).CopyTo(header, 8); // top-down
        BitConverter.GetBytes((short)1).CopyTo(header, 12);
        BitConverter.GetBytes((short)24).CopyTo(header, 14);
        var stride = (width * 3 + 3) & ~3;
        var bits = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var p = pixels[y * width + x];
                bits[y * stride + x * 3] = p.B;
                bits[y * stride + x * 3 + 1] = p.G;
                bits[y * stride + x * 3 + 2] = p.R;
            }
        }

        return (header, bits);
    }

    /// <summary>Writes a minimal EMF: a header (1 device pixel = 0.25 mm) plus the given records.</summary>
    private sealed class EmfBuilder(int frameWidthPixels, int frameHeightPixels)
    {
        private readonly List<byte[]> _records = [];

        public void Record(uint type, params byte[] payload)
        {
            var size = 8 + payload.Length;
            var record = new byte[(size + 3) & ~3];
            BitConverter.GetBytes(type).CopyTo(record, 0);
            BitConverter.GetBytes(record.Length).CopyTo(record, 4);
            payload.CopyTo(record, 8);
            _records.Add(record);
        }

        private static byte[] Ints(params int[] values) => values.SelectMany(BitConverter.GetBytes).ToArray();

        public void CreateBrush(uint handle, byte r, byte g, byte b) =>
            Record(39, [.. Ints((int)handle, 0), r, g, b, 0, .. Ints(0)]);

        public void CreatePen(uint handle, int width, byte r, byte g, byte b) =>
            Record(38, [.. Ints((int)handle, 0, width, 0), r, g, b, 0]);

        public void Select(uint handle) => Record(37, Ints((int)handle));

        public void Rectangle(int l, int t, int r, int b) => Record(43, Ints(l, t, r, b));

        public void SetMapMode(int mode) => Record(17, Ints(mode));

        public void SetWindowExt(int x, int y) => Record(9, Ints(x, y));

        public void SetViewportExt(int x, int y) => Record(11, Ints(x, y));

        public void SetWindowOrg(int x, int y) => Record(10, Ints(x, y));

        public void SetTextColor(byte r, byte g, byte b) => Record(24, r, g, b, 0);

        public void SetTextAlign(int align) => Record(22, Ints(align));

        public void MoveTo(int x, int y) => Record(27, Ints(x, y));

        public void LineTo(int x, int y) => Record(54, Ints(x, y));

        public void CreateFont(uint handle, int height, int weight, string face)
        {
            var logFont = new byte[92];
            BitConverter.GetBytes(height).CopyTo(logFont, 0);
            BitConverter.GetBytes(weight).CopyTo(logFont, 16);
            Encoding.Unicode.GetBytes(face).CopyTo(logFont, 28);
            Record(82, [.. Ints((int)handle), .. logFont]);
        }

        public void TextOut(int x, int y, string text)
        {
            // Payload after the 8-byte record header: bounds(16) graphicsMode(4) scales(8) then EMRTEXT.
            var textBytes = Encoding.Unicode.GetBytes(text);
            const int fixedPart = 16 + 4 + 8 + 40; // up to and including offDx
            var offString = 8 + fixedPart;
            var payload = new List<byte>();
            payload.AddRange(Ints(0, 0, 0, 0, 1));
            payload.AddRange(BitConverter.GetBytes(1f));
            payload.AddRange(BitConverter.GetBytes(1f));
            payload.AddRange(Ints(x, y, text.Length, offString, 0, 0, 0, 0, 0, 0));
            payload.AddRange(textBytes);
            Record(84, [.. payload]);
        }

        public void StretchDiBits(int x, int y, int cx, int cy, (byte[] Header, byte[] Bits) dib, uint rop)
        {
            const int fixedPart = 80; // record bytes before the bitmap header
            var offBmi = fixedPart;
            var offBits = offBmi + dib.Header.Length;
            var payload = new List<byte>();
            payload.AddRange(Ints(0, 0, 0, 0));                       // bounds
            payload.AddRange(Ints(x, y, 0, 0));                       // xDest yDest xSrc ySrc
            payload.AddRange(Ints(BitConverter.ToInt32(dib.Header, 4),
                Math.Abs(BitConverter.ToInt32(dib.Header, 8))));       // full source bitmap
            payload.AddRange(Ints(offBmi, dib.Header.Length, offBits, dib.Bits.Length, 0, (int)rop));
            payload.AddRange(Ints(cx, cy));                           // cxDest cyDest
            payload.AddRange(dib.Header);
            payload.AddRange(dib.Bits);
            Record(81, [.. payload]);
        }

        public byte[] Build()
        {
            var header = new byte[88];
            BitConverter.GetBytes(1).CopyTo(header, 0);
            BitConverter.GetBytes(88).CopyTo(header, 4);
            Ints(0, 0, frameWidthPixels - 1, frameHeightPixels - 1).CopyTo(header, 8);      // bounds
            Ints(0, 0, frameWidthPixels * 25 - 1, frameHeightPixels * 25 - 1).CopyTo(header, 24); // frame, 0.01 mm
            BitConverter.GetBytes(0x464D4520u).CopyTo(header, 40);
            Ints(1000, 1000, 250, 250).CopyTo(header, 72); // 1000 px over 250 mm
            Record(14, new byte[12]);
            var all = new List<byte>(header);
            foreach (var record in _records)
                all.AddRange(record);
            var bytes = all.ToArray();
            BitConverter.GetBytes(bytes.Length).CopyTo(bytes, 48);
            BitConverter.GetBytes(_records.Count + 1).CopyTo(bytes, 52);
            return bytes;
        }
    }
}
