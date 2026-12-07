using FluentAssertions;
using Free.Shared.Pdf.Skia;
using UglyToad.PdfPig;

namespace Free.Shared.Pdf.Tests;

public sealed class PdfExternalUriTransportTests
{
    private static readonly string[] Backends = ["vector", "rasterized", "legacy-raster", "portable"];

    public static IEnumerable<object[]> InternationalTargets()
    {
        (string Source, string Wire)[] cases = [
            ("https://example.invalid/Δ/漢?q=🎼#é", "https://example.invalid/%CE%94/%E6%BC%A2?q=%F0%9F%8E%BC#%C3%A9"),
            ("https://bücher.invalid/straße?x=%2f#", "https://xn--bcher-kva.invalid/stra%C3%9Fe?x=%2f#"),
            ("https://u:p@bücher.invalid:9443/a", "https://u:p@xn--bcher-kva.invalid:9443/a"),
            ("https://[::1]:9443/Δ", "https://[::1]:9443/%CE%94"),
            ("../Δ one?q=%25&n=1#β", "../%CE%94%20one?q=%25&n=1#%CE%B2"),
            ("mailto:test+tag@example.invalid?subject=Δ", "mailto:test+tag@example.invalid?subject=%CE%94"),
            ("https://example.invalid/a b\\c?x=<\"{}|^`>\r\nz", "https://example.invalid/a%20b%5Cc?x=%3C%22%7B%7D%7C%5E%60%3E%0D%0Az"),
            ("https://example.invalid/a%Q2%?literal=100%25", "https://example.invalid/a%25Q2%25?literal=100%25"),
            ("https://example.invalid/\ufffd?q=?", "https://example.invalid/%EF%BF%BD?q=?")];
        foreach (var backend in Backends)
        foreach (var item in cases)
            yield return [backend, item.Source, item.Wire];
    }

    [Theory]
    [MemberData(nameof(InternationalTargets))]
    public void PublicUriActionsPreserveInternationalTargetsAsExactAsciiUriReferences(string backend, string source, string wire)
    {
        var overlay = new PdfLinkOverlay(-4, 9, 24, 13, source, "Open target");
        var document = new PdfContentDocument([new PdfContentPage(100, 80, [], [overlay])]);
        using var output = new ObservedOutput("readable");
        Write(backend, document, output);
        using var pdf = PdfDocument.Open(output.Bytes);

        var link = pdf.GetPage(1).GetHyperlinks().Should().ContainSingle().Which;
        link.Uri.Should().Be(wire, "URI actions need encoded target bytes, not substituted question marks or Unicode text strings");
        link.Uri!.All(character => character <= 0x7f).Should().BeTrue();
        link.Annotation.Content.Should().Be("Open target");
        Convert.ToDouble(link.Annotation.Rectangle.Left).Should().BeApproximately(0, 0.001);
        Convert.ToDouble(link.Annotation.Rectangle.Bottom).Should().BeApproximately(58, 0.001);
        Convert.ToDouble(link.Annotation.Rectangle.Right).Should().BeApproximately(20, 0.001);
        overlay.Uri.Should().Be(source, "transport encoding does not rewrite the authored model or tooltip fallback");
    }

    public static IEnumerable<object[]> ExistingAsciiTargets()
    {
        string[] targets = [
            "HTTPS://User:p%40ss@EXAMPLE.invalid:8443/a/../b%2fC?x=%e2%82%ac&v=%2F#",
            "//EXAMPLE.invalid/a%2Fz?x=1#part",
            "urn:example:a:b?x=%00&y=%7e",
            "./literal%252F+value?x=%2f#"];
        foreach (var backend in Backends)
        foreach (var target in targets) yield return [backend, target];
    }

    [Theory]
    [MemberData(nameof(ExistingAsciiTargets))]
    public void ExistingEscapesDelimitersCaseAndRelativeSpellingRemainExact(string backend, string target)
    {
        using var output = new ObservedOutput("readable");
        Write(backend, new PdfContentDocument([new PdfContentPage(100, 80, [],
            [new PdfLinkOverlay(10, 10, 20, 10, target, "ASCII")])]), output);
        using var pdf = PdfDocument.Open(output.Bytes);
        pdf.GetPage(1).GetHyperlinks().Should().ContainSingle().Which.Uri.Should().Be(target);
    }

    public static IEnumerable<object[]> InvalidTargetCases()
    {
        foreach (var backend in Backends)
        foreach (var stream in new[] { "readable", "write-only", "non-seekable" })
        foreach (var invalid in new[] { "nul", "high-surrogate", "low-surrogate" })
            yield return [backend, stream, invalid];
    }

    [Theory]
    [MemberData(nameof(InvalidTargetCases))]
    public void InvalidEmittedTargetOnTheLastPageCannotMutateAnyOutputStream(string backend, string streamKind, string invalidKind)
    {
        // Construct invalid UTF16 here: theory-data serialization replaces raw surrogates.
        var suffix = invalidKind switch {
            "nul" => "\0tail",
            "high-surrogate" => new string((char)0xd800, 1),
            "low-surrogate" => new string((char)0xdc00, 1),
            _ => throw new ArgumentOutOfRangeException(nameof(invalidKind)) };
        suffix[0].Should().Be(invalidKind == "nul" ? '\0' : invalidKind == "high-surrogate" ? (char)0xd800 : (char)0xdc00);
        var document = new PdfContentDocument([
            new PdfContentPage(100, 80, []),
            new PdfContentPage(100, 80, [], [new PdfLinkOverlay(10, 10, 20, 10,
                "https://example.invalid/path" + suffix, "Invalid")])]);
        using var output = new ObservedOutput(streamKind);
        byte[] original = [0x31, 0x32, 0x33]; output.Write(original);
        var writes = output.WriteCalls; var lengths = output.SetLengthCalls; var positions = output.PositionSetCalls;

        Action export = () => Write(backend, document, output);

        export.Should().Throw<ArgumentException>();
        output.Bytes.Should().Equal(original); output.WriteCalls.Should().Be(writes);
        output.SetLengthCalls.Should().Be(lengths); output.PositionSetCalls.Should().Be(positions);
    }

    [Theory]
    [InlineData("vector")]
    [InlineData("rasterized")]
    [InlineData("legacy-raster")]
    [InlineData("portable")]
    public void InvalidTargetsOnDiscardedGeometryAreNotInventedEmittedLinks(string backend)
    {
        var discarded = "bad\0" + new string((char)0xd800, 1);
        using var output = new ObservedOutput("readable");
        Write(backend, new PdfContentDocument([new PdfContentPage(100, 80, [], [
            new PdfLinkOverlay(10, 10, 20, 10, "https://example.invalid/ok", "Valid"),
            new PdfLinkOverlay(0, 0, 0, 10, discarded, "Discarded")])]), output);
        using var pdf = PdfDocument.Open(output.Bytes);
        pdf.GetPage(1).GetHyperlinks().Should().ContainSingle().Which.Uri.Should().Be("https://example.invalid/ok");
    }

    [Theory]
    [InlineData("vector", null)]
    [InlineData("vector", "")]
    [InlineData("vector", "  ")]
    [InlineData("rasterized", null)]
    [InlineData("rasterized", "")]
    [InlineData("rasterized", "  ")]
    [InlineData("legacy-raster", null)]
    [InlineData("legacy-raster", "")]
    [InlineData("legacy-raster", "  ")]
    [InlineData("portable", null)]
    [InlineData("portable", "")]
    [InlineData("portable", "  ")]
    public void TooltipFallbackKeepsAuthoredIriRatherThanTheWireEncoding(string backend, string? tooltip)
    {
        const string authored = "https://example.invalid/Δ";
        using var output = new ObservedOutput("readable");
        Write(backend, new PdfContentDocument([new PdfContentPage(100, 80, [],
            [new PdfLinkOverlay(10, 10, 20, 10, authored, tooltip)])]), output);
        using var pdf = PdfDocument.Open(output.Bytes);
        var link = pdf.GetPage(1).GetHyperlinks().Should().ContainSingle().Which;
        link.Uri.Should().Be("https://example.invalid/%CE%94");
        link.Annotation.Content.Should().Be(tooltip ?? authored);
    }

    [Theory]
    [InlineData("€\nΔ\t🎼")]
    [InlineData("\r\n")]
    public void PortableAnnotationTextIsUnicodeMetadataRatherThanWinAnsiPageText(string tooltip)
    {
        using var output = new ObservedOutput("readable");
        Write("portable", new PdfContentDocument([new PdfContentPage(100, 80, [],
            [new PdfLinkOverlay(10, 10, 20, 10, "https://example.invalid/ok", tooltip)])]), output);
        using var pdf = PdfDocument.Open(output.Bytes);
        pdf.GetPage(1).GetHyperlinks().Should().ContainSingle().Which.Annotation.Content.Should().Be(tooltip);
    }

    private static void Write(string backend, PdfContentDocument document, Stream output)
    {
        switch (backend)
        {
            case "vector": SkiaPdfWriter.Write(document, output); break;
            case "rasterized": SkiaPdfWriter.WriteRasterized(document, output, 72, includeSelectableText: true); break;
            case "legacy-raster":
                var pages = document.Pages.Select(page => new PdfRasterPage(page.WidthPoints, page.HeightPoints,
                    Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAACklEQVR4nGMAAQAABQABDQottAAAAABJRU5ErkJggg=="),
                    LinkOverlays: page.LinkOverlays)).ToArray();
                SkiaRasterPdfWriter.Write(new PdfRasterDocument(pages), output); break;
            case "portable": PortablePdfWriter.Write(document, output); break;
            default: throw new ArgumentOutOfRangeException(nameof(backend));
        }
    }

    private sealed class ObservedOutput(string kind) : Stream
    {
        private readonly MemoryStream _inner = new();
        public byte[] Bytes => _inner.ToArray();
        public int WriteCalls { get; private set; }
        public int SetLengthCalls { get; private set; }
        public int PositionSetCalls { get; private set; }
        public override bool CanRead => kind == "readable";
        public override bool CanSeek => kind != "non-seekable";
        public override bool CanWrite => true;
        public override long Length => CanSeek ? _inner.Length : throw new NotSupportedException();
        public override long Position
        {
            get => CanSeek ? _inner.Position : throw new NotSupportedException();
            set { if (!CanSeek) throw new NotSupportedException(); PositionSetCalls++; _inner.Position = value; }
        }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => CanRead ? _inner.Read(buffer, offset, count) : throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => CanSeek ? _inner.Seek(offset, origin) : throw new NotSupportedException();
        public override void SetLength(long value) { SetLengthCalls++; _inner.SetLength(value); }
        public override void Write(byte[] buffer, int offset, int count) { WriteCalls++; _inner.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { WriteCalls++; _inner.Write(buffer); }
        protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
    }
}
