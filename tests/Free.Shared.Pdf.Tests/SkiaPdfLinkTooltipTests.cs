using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Free.Shared.Pdf.Skia;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Annotations;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Tokens;

namespace Free.Shared.Pdf.Tests;

public sealed class SkiaPdfLinkTooltipTests
{
    private const string Uri = "https://example.invalid/a(b)?q=one%20two";
    private const string AuthoredTooltip = "Open (details) \\ next\nΔοκιμή 漢字 🎼\r\ttab";

    [Fact]
    public void ThePinnedSkiaStringAnnotationOverloadUsesItsExistingAsciiTransport()
    {
        const string authored = "https://example.invalid/Δοκιμή/漢字?q=🎼";
        using var bitmap = new SkiaSharp.SKBitmap(1, 1);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        using var data = canvas.DrawUrlAnnotation(new SkiaSharp.SKRect(0, 0, 1, 1), authored);
        var expected = Encoding.ASCII.GetBytes(authored);
        data.ToArray().Take(expected.Length).Should().Equal(expected);
    }

    [Theory]
    [InlineData("vector")]
    [InlineData("rasterized")]
    [InlineData("legacy-raster")]
    public void PublicExternalAnnotationRetainsUnicodeEscapesTargetAndClippedBounds(string backend)
    {
        var link = new PdfLinkOverlay(-4, 9, 24, 13, Uri, AuthoredTooltip);
        var bytes = Export(backend, new PdfContentDocument([new PdfContentPage(100, 80, [], [link])]));
        using var pdf = PdfDocument.Open(bytes);
        var hyperlink = pdf.GetPage(1).GetHyperlinks().Should().ContainSingle().Which;
        hyperlink.Uri.Should().Be(Uri); Bounds(hyperlink.Annotation, 0, 58, 20, 13);
        hyperlink.Annotation.Content.Should().Be(AuthoredTooltip);
    }

    [Theory]
    [InlineData("vector")]
    [InlineData("rasterized")]
    [InlineData("legacy-raster")]
    public void AddingContentsDoesNotReencodeTheNativeNonAsciiUri(string backend)
    {
        const string iri = "https://example.invalid/Δοκιμή/漢字?q=🎼";
        var document = new PdfContentDocument([new PdfContentPage(100, 80, [], [new PdfLinkOverlay(10, 10, 20, 10, iri, AuthoredTooltip)])]);
        var bytes = Export(backend, document);
        using var native = PdfDocument.Open(OriginalRevision(bytes)); using var updated = PdfDocument.Open(bytes);
        var original = native.GetPage(1).GetHyperlinks().Should().ContainSingle().Which;
        var current = updated.GetPage(1).GetHyperlinks().Should().ContainSingle().Which;
        // Preserve the native target representation; this is not a new URI-normalization policy.
        current.Uri.Should().Be(original.Uri); current.Bounds.Should().Be(original.Bounds);
        current.Annotation.Content.Should().Be(AuthoredTooltip);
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
    public void NullUsesTheTargetButAuthoredEmptyOrWhitespaceTooltipsRemainVerbatim(string backend, string? tooltip)
    {
        var document = new PdfContentDocument([new PdfContentPage(100, 80, [], [new PdfLinkOverlay(10, 10, 20, 10, Uri, tooltip)])]);
        using var pdf = PdfDocument.Open(Export(backend, document));
        var link = pdf.GetPage(1).GetHyperlinks().Should().ContainSingle().Which;
        link.Uri.Should().Be(Uri); link.Annotation.Content.Should().Be(tooltip ?? Uri);
    }

    [Theory]
    [InlineData("vector", null)]
    [InlineData("vector", "")]
    [InlineData("vector", "  ")]
    [InlineData("rasterized", null)]
    [InlineData("rasterized", "")]
    [InlineData("rasterized", "  ")]
    public void InternalLinksRetainTheirNamedTargetAndExactNullOrEmptyFallback(string backend, string? tooltip)
    {
        var document = new PdfContentDocument([
            new PdfContentPage(100, 80, [], [new PdfLinkOverlay(10, 9, 20, 13, null, tooltip, "Target1")]),
            new PdfContentPage(120, 90, [], NamedDestinations: [new PdfNamedDestination("Target1", 12, 20)])]);
        using var pdf = PdfDocument.Open(Export(backend, document));
        pdf.NumberOfPages.Should().Be(2);
        var annotation = Links(pdf, 1).Should().ContainSingle().Which;
        Bounds(annotation, 10, 58, 20, 13); NamedTarget(annotation).Should().Be("Target1");
        annotation.Content.Should().Be(tooltip ?? "Target1");
    }

    [Theory]
    [InlineData("vector")]
    [InlineData("rasterized")]
    public void AnExplicitEmptyUriOnAnInternalLinkKeepsThePortableEmptyFallback(string backend)
    {
        var document = new PdfContentDocument([
            new PdfContentPage(100, 80, [], [new PdfLinkOverlay(10, 9, 20, 13, "", null, "Target1")]),
            new PdfContentPage(120, 90, [], NamedDestinations: [new PdfNamedDestination("Target1", 12, 20)])]);
        using var pdf = PdfDocument.Open(Export(backend, document));
        var annotation = Links(pdf, 1).Should().ContainSingle().Which;
        NamedTarget(annotation).Should().Be("Target1"); annotation.Content.Should().BeEmpty();
        using var portable = PdfDocument.Open(PortablePdfWriter.WriteToBytes(document));
        Links(portable, 1).Should().ContainSingle().Which.Content.Should().BeEmpty();
    }

    [Theory]
    [InlineData("vector", "A")]
    [InlineData("vector", "/A")]
    [InlineData("vector", "A\n/A")]
    [InlineData("rasterized", "A")]
    [InlineData("rasterized", "/A")]
    [InlineData("rasterized", "A\n/A")]
    public void NamedDestinationAIsAValueRatherThanAnActionDictionaryKey(string backend, string target)
    {
        var document = new PdfContentDocument([
            new PdfContentPage(100, 80, [], [new PdfLinkOverlay(10, 9, 20, 13, null, AuthoredTooltip, target)]),
            new PdfContentPage(120, 90, [], NamedDestinations: [new PdfNamedDestination(target, 12, 20)])]);
        using var pdf = PdfDocument.Open(Export(backend, document));
        var annotation = Links(pdf, 1).Should().ContainSingle().Which;
        NamedTarget(annotation).Should().Be(target); annotation.Content.Should().Be(AuthoredTooltip);
    }

    [Theory]
    [InlineData("vector")]
    [InlineData("rasterized")]
    [InlineData("legacy-raster")]
    public void PdfLookingUriSubstringsAreNeverTreatedAsAnnotationFields(string backend)
    {
        const string authored = "https://example.invalid/path?x=/Contents <41>\n/A 2 0 R /Dest /A";
        var document = new PdfContentDocument([new PdfContentPage(100, 80, [], [new PdfLinkOverlay(10, 10, 20, 10, authored, AuthoredTooltip)])]);
        var bytes = Export(backend, document);
        using var native = PdfDocument.Open(OriginalRevision(bytes)); using var updated = PdfDocument.Open(bytes);
        var before = native.GetPage(1).GetHyperlinks().Should().ContainSingle().Which;
        var after = updated.GetPage(1).GetHyperlinks().Should().ContainSingle().Which;
        after.Uri.Should().Be(before.Uri); after.Bounds.Should().Be(before.Bounds);
        after.Annotation.Content.Should().Be(AuthoredTooltip);
    }

    [Theory]
    [InlineData("vector")]
    [InlineData("rasterized")]
    public void MixedInternalExternalAndRepeatedTargetsKeepTheirOwnPageAndOccurrenceTooltips(string backend)
    {
        var pages = Enumerable.Range(0, 12).Select(_ => new PdfContentPage(100, 80, [])).ToArray();
        pages[0] = pages[0] with { LinkOverlays = [
            new PdfLinkOverlay(40, 10, 20, 10, null, "Internal " + AuthoredTooltip, "Target1"),
            new PdfLinkOverlay(10, 10, 20, 10, Uri, "first"),
            new PdfLinkOverlay(10, 10, 20, 10, Uri, "second"),
            new PdfLinkOverlay(10, 35, 20, 10, Uri, "third")] };
        pages[1] = pages[1] with { LinkOverlays = [new PdfLinkOverlay(10, 10, 20, 10, Uri, "fourth")] };
        pages[11] = pages[11] with { NamedDestinations = [new PdfNamedDestination("Target1", 12, 20)] };
        using var pdf = PdfDocument.Open(Export(backend, new PdfContentDocument(pages)));
        pdf.NumberOfPages.Should().Be(12);
        var first = Links(pdf, 1); first.Should().HaveCount(4); Links(pdf, 2).Should().ContainSingle();
        for (var page = 3; page <= 12; page++) Links(pdf, page).Should().BeEmpty();
        var internalLink = first.Single(a => Convert.ToDouble(a.Rectangle.Left) > 30);
        NamedTarget(internalLink).Should().Be("Target1"); internalLink.Content.Should().Be("Internal " + AuthoredTooltip);
        first.Where(a => Convert.ToDouble(a.Rectangle.Left) < 30).Select(a => a.Content).Should().Equal("first", "second", "third");
        Links(pdf, 2).Single().Content.Should().Be("fourth");
        pdf.GetPage(1).GetHyperlinks().Should().HaveCount(3).And.OnlyContain(link => link.Uri == Uri);
    }

    [Theory]
    [InlineData("vector", "readable")]
    [InlineData("vector", "write-only")]
    [InlineData("vector", "non-seekable")]
    [InlineData("rasterized", "readable")]
    [InlineData("rasterized", "write-only")]
    [InlineData("rasterized", "non-seekable")]
    public void TooltipRevisionCoexistsWithCatalogFractionalGeometryAndUntouchedContentAndFontStreams(string backend, string streamKind)
    {
        var pages = new[] {
            new PdfContentPage(100.3, 80.7, [new PdfText(10, 60, 10, PdfFontFace.Regular, PdfColor.Black, "office", "Fixture")],
                [new PdfLinkOverlay(10, 9, 20, 13, Uri, AuthoredTooltip), new PdfLinkOverlay(40, 10, 20, 10, null, "Jump", "Target1")]),
            new PdfContentPage(120, 90, [], NamedDestinations: [new PdfNamedDestination("Target1", 12, 20)]) };
        var document = new PdfContentDocument(pages, new PdfDocumentProperties(Title: "Tooltip catalog")
        { Language = "en-GB", ViewerSettings = new(PdfViewerPageLayout.TwoColumnLeft, PdfViewerOpenMode.Normal), Outlines = [new PdfOutlineEntry("Destination", 1)] });
        using var output = new OutputStream(streamKind);
        var bytes = Export(backend, document, output);
        using var pdf = PdfDocument.Open(bytes);
        Convert.ToDouble(pdf.GetPage(1).Width).Should().BeApproximately(100.3, 0.0001);
        Convert.ToDouble(pdf.GetPage(1).Height).Should().BeApproximately(80.7, 0.0001);
        var external = pdf.GetPage(1).GetHyperlinks().Should().ContainSingle().Which;
        external.Uri.Should().Be(Uri); Bounds(external.Annotation, 10, 58.7, 20, 13);
        external.Annotation.Content.Should().Be(AuthoredTooltip);
        var text = Encoding.Latin1.GetString(bytes);
        Regex.Matches(text, @"\ntrailer\n").Should().HaveCount(2, "catalog, geometry and tooltips share one incremental revision");
        text.Should().Contain("/PageLayout /TwoColumnLeft").And.Contain("/Lang <FEFF0065006E002D00470042>");
        AssertOriginalStreamsUnchanged(bytes);
    }

    [Fact]
    public void LegacyRasterKeepsItsExistingUnsupportedInternalLinkPolicyAlongsideExternalTooltips()
    {
        var document = new PdfContentDocument([new PdfContentPage(100, 80, [], [
            new PdfLinkOverlay(10, 10, 20, 10, null, "Unsupported", "Target1"),
            new PdfLinkOverlay(40, 10, 20, 10, Uri, AuthoredTooltip)])]);
        using var pdf = PdfDocument.Open(Export("legacy-raster", document));
        Links(pdf, 1).Should().ContainSingle().Which.Content.Should().Be(AuthoredTooltip);
        pdf.GetPage(1).GetHyperlinks().Should().ContainSingle().Which.Uri.Should().Be(Uri);
    }

    private static Annotation[] Links(PdfDocument pdf, int page) =>
        pdf.GetPage(page).ExperimentalAccess.GetAnnotations().Where(a => a.Type == AnnotationType.Link).ToArray();

    private static string NamedTarget(Annotation annotation)
    {
        annotation.AnnotationDictionary.TryGet(NameToken.Create("Dest"), out IToken token).Should().BeTrue();
        return token.Should().BeOfType<NameToken>().Which.Data;
    }

    private static void Bounds(Annotation annotation, double x, double y, double width, double height)
    {
        Convert.ToDouble(annotation.Rectangle.Left).Should().BeApproximately(x, 0.002);
        Convert.ToDouble(annotation.Rectangle.Bottom).Should().BeApproximately(y, 0.002);
        Convert.ToDouble(annotation.Rectangle.Width).Should().BeApproximately(width, 0.002);
        Convert.ToDouble(annotation.Rectangle.Height).Should().BeApproximately(height, 0.002);
    }

    private static byte[] Export(string backend, PdfContentDocument document, OutputStream? target = null)
    {
        using var owned = target is null ? new OutputStream("readable") : null;
        var output = target ?? owned!;
        if (backend == "legacy-raster")
        {
            var pages = document.Pages.Select(page => new PdfRasterPage(page.WidthPoints, page.HeightPoints, Png(), LinkOverlays: page.LinkOverlays)).ToArray();
            SkiaRasterPdfWriter.Write(new PdfRasterDocument(pages, document.Properties), output).Should().Be(pages.Length);
        }
        else if (backend == "rasterized")
            SkiaPdfWriter.WriteRasterized(document, output, 72, includeSelectableText: true, imageDiagnostics: null, fontSource: Font).Should().Be(document.Pages.Count);
        else
            SkiaPdfWriter.Write(document, output, imageDiagnostics: null, fontSource: Font).Should().Be(document.Pages.Count);
        return output.Bytes;
    }

    private static Stream Font(string? _, PdfFontFace face) =>
        File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fonts", "Carlito-Regular.ttf"));

    private static byte[] Png() => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAACklEQVR4nGMAAQAABQABDQottAAAAABJRU5ErkJggg==");

    private static void AssertOriginalStreamsUnchanged(byte[] bytes)
    {
        var text = Encoding.Latin1.GetString(bytes);
        var first = Regex.Match(text, @"\nstartxref\n(?<offset>\d+)\n%%EOF\n"); first.Success.Should().BeTrue();
        var originalBytes = bytes[..(first.Index + first.Length)];
        using var original = PdfDocument.Open(originalBytes); using var updated = PdfDocument.Open(bytes);
        var xref = int.Parse(first.Groups["offset"].Value, CultureInfo.InvariantCulture);
        var lines = text[xref..].Split('\n'); lines[0].Should().Be("xref");
        var count = int.Parse(lines[1].Split(' ')[1], CultureInfo.InvariantCulture); var streams = 0;
        for (var number = 1; number < count; number++)
        {
            if (!lines[number + 2].EndsWith(" n ", StringComparison.Ordinal)) continue;
            var reference = new IndirectReference(number, 0);
            if (original.Structure.GetObject(reference).Data is not StreamToken before) continue;
            var after = updated.Structure.GetObject(reference).Data.Should().BeOfType<StreamToken>().Which;
            after.Data.ToArray().Should().Equal(before.Data.ToArray(), "annotation updates must not rewrite content, fonts or images"); streams++;
        }
        streams.Should().BeGreaterThan(2); Encoding.Latin1.GetString(originalBytes).Should().Contain("/FontFile2");
    }

    private static byte[] OriginalRevision(byte[] bytes)
    {
        var end = Regex.Match(Encoding.Latin1.GetString(bytes), @"\nstartxref\n\d+\n%%EOF\n");
        end.Success.Should().BeTrue(); return bytes[..(end.Index + end.Length)];
    }

    private sealed class OutputStream(string kind) : Stream
    {
        private readonly MemoryStream _inner = new();
        public byte[] Bytes => _inner.ToArray();
        public override bool CanRead => kind == "readable";
        public override bool CanSeek => kind != "non-seekable";
        public override bool CanWrite => true;
        public override long Length => CanSeek ? _inner.Length : throw new NotSupportedException();
        public override long Position { get => CanSeek ? _inner.Position : throw new NotSupportedException(); set { if (!CanSeek) throw new NotSupportedException(); _inner.Position = value; } }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => CanRead ? _inner.Read(buffer, offset, count) : throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => CanSeek ? _inner.Seek(offset, origin) : throw new NotSupportedException();
        public override void SetLength(long value) { if (!CanSeek) throw new NotSupportedException(); _inner.SetLength(value); }
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => _inner.Write(buffer);
        protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
    }
}
