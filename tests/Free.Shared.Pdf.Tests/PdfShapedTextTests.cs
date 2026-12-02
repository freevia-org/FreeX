using System.Security.Cryptography;
using System.Buffers.Binary;
using FluentAssertions;
using Free.Shared.Pdf;
using Free.Shared.Xps;
using Free.Shared.Pdf.Skia;
using SkiaSharp;

namespace Free.Shared.Pdf.Tests;

public sealed class PdfShapedTextTests
{
    private static readonly string Identity = new('a', 64);

    [Fact]
    public void ClustersPreserveRepeatedGraphemesAndConvertSurrogateBoundariesToUtf8()
    {
        new PdfShapedText(Identity, [new(1, 0, 0.5), new(2, 0, 0), new(3, 2, 0.5)])
            .GetUtf8Clusters("e\u0301A").Should().Equal(0u, 0u, 3u);
        new PdfShapedText(Identity, [new(1, 0, 1), new(2, 2, 0.5)])
            .GetUtf8Clusters("😀A").Should().Equal(0u, 4u);
    }

    [Theory]
    [InlineData("😀A", 1)]
    [InlineData("AB", -1)]
    [InlineData("AB", 2)]
    public void InvalidScalarOrOutOfRangeClustersAreRejected(string text, int cluster)
    {
        var shaping = new PdfShapedText(Identity, [new(1, 0, 0.5), new(2, cluster, 0.5)]);
        Action action = () => shaping.GetUtf8Clusters(text);
        action.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void OwnedGlyphsAndStructuralEqualitySurviveCallerMutation()
    {
        PdfShapedGlyph[] input = [new(1, 0, 0.5, 0.1, 0.2)];
        var first = new PdfShapedText(Identity, input);
        var second = new PdfShapedText(Identity, input);
        input[0] = new(9, 0, 9);
        first.Glyphs.Single().GlyphId.Should().Be(1);
        first.Should().Be(second);
        first.GetHashCode().Should().Be(second.GetHashCode());
        var text = new PdfText(1, 2, 12, PdfFontFace.Regular, new PdfColor(0, 0, 0), "A") { Shaping = first };
        text.Should().Be(text with { Shaping = second });
        var mapped = PdfContentPagePlacement.MapOps(new(100, 100, [text]), 0, 0, 200, 200, 200)
            .OfType<PdfText>().Single();
        mapped.FontSize.Should().Be(24);
        mapped.Shaping.Should().Be(first);
    }

    [Fact]
    public void UnavailableMismatchedAndWrongFaceSourcesCannotRematchSuppliedGlyphIds()
    {
        var bytes = FontBytes();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        using var data = SKData.CreateCopy(bytes);
        using var typeface = SKTypeface.FromData(data);
        using var font = new SKFont(typeface, 12);
        var glyph = font.GetGlyphs("é").Single();
        var text = new PdfText(10, 30, 12, PdfFontFace.Regular, new(0, 0, 0), "e\u0301", "exact-font")
        { Shaping = new PdfShapedText(hash, [new(glyph, 0, 0.5)]) };
        Action missing = () => SkiaPdfWriter.WriteToBytes(Document(text));
        missing.Should().Throw<InvalidDataException>();
        Action mismatch = () => SkiaPdfWriter.WriteToBytes(Document(text with
        { Shaping = new PdfShapedText(Identity, [new(glyph, 0, 0.5)]) }), null, (_, _) => new MemoryStream(bytes, false));
        mismatch.Should().Throw<InvalidDataException>();
        Action wrongFace = () => SkiaPdfWriter.WriteToBytes(Document(text with { Face = PdfFontFace.Bold }),
            null, (_, _) => new MemoryStream(bytes, false));
        wrongFace.Should().Throw<InvalidDataException>();
        var pdf = SkiaPdfWriter.WriteToBytes(Document(text), null, (_, _) => new MemoryStream(bytes, false));
        pdf.Length.Should().BeGreaterThan(100);
    }

    [Fact]
    public void UnsupportedBackendsRefusePositionedGlyphsRatherThanDiscardingThem()
    {
        var text = new PdfText(1, 2, 12, PdfFontFace.Regular, new(0, 0, 0), "A")
        { Shaping = new PdfShapedText(Identity, [new(1, 0, 0.5)]) };
        var document = Document(new PdfClipGroup(0, 0, 100, 100, [text]));
        using var target = new MemoryStream([7, 8, 9]);
        Action portable = () => PortablePdfWriter.Write(document, target);
        portable.Should().Throw<NotSupportedException>();
        target.ToArray().Should().Equal(7, 8, 9);
        PortableXpsWriter.Analyze(document).Requirements.Should().Contain(requirement => requirement.Contains("Measured PDF glyph"));
        Action xps = () => SkiaXpsWriter.WriteToBytes(document);
        xps.Should().Throw<NotSupportedException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyCacheEntriesCannotBypassShapedFaceOrStaticSourceValidation(bool collection)
    {
        var bytes = FontBytes();
        if (collection) bytes = Collection(bytes);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var face = collection ? PdfFontFace.Regular : PdfFontFace.Bold;
        var legacy = new PdfText(1, 20, 12, face, new(0, 0, 0), "A", "same-source");
        var shaped = legacy with { X = 20, Shaping = new PdfShapedText(hash, [new(1, 0, 0.5)]) };
        PdfFontSourceResolver source = (_, _) => new MemoryStream(bytes, false);
        SkiaPdfWriter.WriteToBytes(Document(legacy), null, source).Should().NotBeEmpty();
        var document = new PdfContentDocument([new(100, 100, [legacy, shaped])]);
        Action action = () => SkiaPdfWriter.WriteToBytes(document, null, source);
        action.Should().Throw<InvalidDataException>();
    }

    [Theory]
    [InlineData(double.NaN, 30)]
    [InlineData(double.MaxValue, 30)]
    [InlineData(10, double.PositiveInfinity)]
    public void ShapedOriginsMustBeFiniteAndRepresentable(double x, double y)
    {
        var bytes = FontBytes();
        var text = new PdfText(x, y, 12, PdfFontFace.Regular, new(0, 0, 0), "A", "exact-font")
        { Shaping = new PdfShapedText(Convert.ToHexStringLower(SHA256.HashData(bytes)), [new(1, 0, 0.5)]) };
        Action action = () => SkiaPdfWriter.WriteToBytes(Document(text), null, (_, _) => new MemoryStream(bytes, false));
        action.Should().Throw<InvalidDataException>();
    }

    [Theory]
    [InlineData("AB", 1, 0)]
    [InlineData("ABC", 0, 2)]
    public void FirstClusterAndGlyphOrderAreValidated(string text, int first, int second)
    {
        var glyphs = first == 0 ? new PdfShapedGlyph[] { new(1, 0, 1), new(2, 2, 1), new(3, 1, 1) }
            : [new(1, first, 1), new(2, second, 1)];
        Action action = () => new PdfShapedText(Identity, glyphs).GetUtf8Clusters(text);
        action.Should().Throw<InvalidDataException>();
    }

    [Theory]
    [InlineData(double.NaN, 0, 0)]
    [InlineData(0.5, double.PositiveInfinity, 0)]
    [InlineData(0.5, 0, double.NegativeInfinity)]
    public void NonfiniteGlyphGeometryIsRejected(double advance, double x, double y)
    {
        Action action = () => new PdfShapedText(Identity, [new(1, 0, advance, x, y)]).GetUtf8Clusters("A");
        action.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void PositionedGlyphsRespectNestedClipsOpacityAndPagePlacement()
    {
        var bytes = FontBytes();
        using var data = SKData.CreateCopy(bytes);
        using var typeface = SKTypeface.FromData(data);
        using var font = new SKFont(typeface, 12);
        var glyph = font.GetGlyphs("é").Single();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var shaped = new PdfText(14, 58, 12, PdfFontFace.Regular, new(0, 0, 0), "e\u0301", "exact-font")
        { Shaping = new PdfShapedText(hash, [new(glyph, 0, 0.5, 0.25, 0.125)]) };
        // Independent legacy oracle has one precomposed source glyph at the specified local
        // offset. The positioned payload intentionally carries different original Unicode.
        var reference = shaped with { X = 17, Y = 59.5, Text = "é", Shaping = null };
        PdfContentDocument Group(PdfText text) => Document(new PdfClipGroup(16, 50, 20, 20,
            [new PdfOpacityGroup(0.5, [new PdfRotationGroup(25, 60, 17, [text])])]));
        PdfFontSourceResolver source = (_, _) => new MemoryStream(bytes, false);
        SkiaPdfWriter.RenderPagesToPng(Group(shaped), 144, source).Single()
            .Should().Equal(SkiaPdfWriter.RenderPagesToPng(Group(reference), 144, source).Single());
        var placed = new PdfContentDocument([new(200, 200,
            PdfContentPagePlacement.MapOps(Group(shaped).Pages.Single(), 0, 0, 200, 200, 200))]);
        var placedReference = new PdfContentDocument([new(200, 200,
            PdfContentPagePlacement.MapOps(Group(reference).Pages.Single(), 0, 0, 200, 200, 200))]);
        SkiaPdfWriter.RenderPagesToPng(placed, 144, source).Single()
            .Should().Equal(SkiaPdfWriter.RenderPagesToPng(placedReference, 144, source).Single());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FiniteOriginsAndLocalOffsetsCannotOverflowTheirAbsolutePosition(bool vertical)
    {
        var bytes = FontBytes();
        var text = new PdfText(vertical ? 10 : 3e38, vertical ? -3e38 : 20, 1,
            PdfFontFace.Regular, new(0, 0, 0), "A", "exact-font")
        { Shaping = new PdfShapedText(Convert.ToHexStringLower(SHA256.HashData(bytes)),
            [new(1, 0, 0, vertical ? 0 : 3e38, vertical ? -3e38 : 0)]) };
        Action action = () => SkiaPdfWriter.WriteToBytes(Document(text), null, (_, _) => new MemoryStream(bytes, false));
        action.Should().Throw<InvalidDataException>();
    }

    [Theory]
    [InlineData("shadow")]
    [InlineData("glow")]
    [InlineData("zero-opacity")]
    [InlineData("zero-clip")]
    public void XpsRejectsMeasuredGlyphsBeforeRasterEffectsOrInvisibleGroupElision(string wrapper)
    {
        var text = new PdfText(1, 2, 12, PdfFontFace.Regular, new(0, 0, 0), "A", "unavailable-font")
        { Shaping = new PdfShapedText(Identity, [new(1, 0, 0.5)]) };
        PdfDrawOp grouped = wrapper switch
        {
            "zero-opacity" => new PdfOpacityGroup(0, [text]),
            "zero-clip" => new PdfClipGroup(0, 0, 0, 0, [text]),
            _ => new PdfEffectGroup(wrapper == "shadow" ? PdfEffectKind.Shadow : PdfEffectKind.Glow,
                0, 0, 100, 100, new(null, 0.5, 2), [text]),
        };
        Action action = () => SkiaXpsWriter.WriteToBytes(Document(grouped));
        action.Should().Throw<NotSupportedException>().WithMessage("Measured PDF glyph*");
    }

    [Fact]
    public void ValidLegacyWarmedSourceCanServeTheSameMeasuredFont()
    {
        var bytes = FontBytes();
        var legacy = new PdfText(1, 20, 12, PdfFontFace.Regular, new(0, 0, 0), "A", "exact-font");
        var shaped = legacy with { X = 20, Shaping = new PdfShapedText(
            Convert.ToHexStringLower(SHA256.HashData(bytes)), [new(1, 0, 0.5)]) };
        var content = new PdfContentDocument([new(100, 100, [legacy, shaped])]);
        SkiaPdfWriter.WriteToBytes(content, null, (_, _) => new MemoryStream(bytes, false)).Should().NotBeEmpty();
    }

    [Fact]
    public void OutOfRangeGlyphsAndPrivateSourceKeysAreNotRematchedOrExposed()
    {
        var bytes = FontBytes();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var key = "fonts:freew-shaped-" + hash + "-Regular";
        var text = new PdfText(10, 30, 12, PdfFontFace.Regular, new(0, 0, 0), "A", key)
        { Shaping = new PdfShapedText(hash, [new(ushort.MaxValue, 0, 0.5)]) };
        Action glyph = () => SkiaPdfWriter.WriteToBytes(Document(text), null, (_, _) => new MemoryStream(bytes, false));
        glyph.Should().Throw<InvalidDataException>();
        Action source = () => SkiaPdfWriter.WriteToBytes(Document(text), null, (_, _) => new MemoryStream([0, 1, 2], false));
        var exception = source.Should().Throw<InvalidDataException>().Which;
        exception.Message.Should().NotContain(key).And.NotContain(hash);
        exception.InnerException.Should().NotBeNull();
    }

    private static byte[] Collection(byte[] font)
    {
        var bytes = new byte[font.Length + 16];
        "ttcf"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(12), 16);
        font.CopyTo(bytes, 16);
        var count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (var index = 0; index < count; index++)
        {
            var tableOffset = bytes.AsSpan(16 + 12 + index * 16 + 8, 4);
            BinaryPrimitives.WriteUInt32BigEndian(tableOffset, BinaryPrimitives.ReadUInt32BigEndian(tableOffset) + 16);
        }
        return bytes;
    }

    private static byte[] FontBytes() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fonts", "Carlito-Regular.ttf"));
    private static PdfContentDocument Document(PdfDrawOp text) => new([new(100, 100, [text])]);
}
