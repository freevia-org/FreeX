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

public sealed class SkiaPdfUnicodeDestinationTests
{
    private const string Tooltip = "Jump (details) \\ Δοκιμή 漢字 🎼";
    private const string ExternalUri = "https://example.invalid/a%2Fb?q=one%20two#part";

    [Theory]
    [InlineData("vector", "readable")]
    [InlineData("vector", "write-only")]
    [InlineData("vector", "non-seekable")]
    [InlineData("rasterized", "readable")]
    [InlineData("rasterized", "write-only")]
    [InlineData("rasterized", "non-seekable")]
    public void GreekNamesAndLiteralQuestionMarkResolveToDistinctPagesAndCoordinates(string backend, string streamKind)
    {
        string[] names = ["α", "β", "?"];
        int[] occurrences = [0, 1, 0, 2, 1];
        var document = NavigationDocument(names, occurrences);
        using var output = new OutputStream(streamKind);
        var bytes = Export(backend, document, output);
        using var pdf = PdfDocument.Open(bytes);

        AssertDestinations(pdf, names.Length, occurrences);
        AssertAuthoredNameBytes(bytes, names, occurrences);
        AssertCatalogAndStreams(bytes, pdf);
        var external = pdf.GetPage(1).GetHyperlinks().Should().ContainSingle().Which;
        external.Uri.Should().Be(ExternalUri, "external URI transport is outside this repair");
        external.Annotation.Content.Should().Be("External");
    }

    [Theory]
    [InlineData("vector")]
    [InlineData("rasterized")]
    public void UnicodeAsciiAndEscapedNamesKeepOrdinalIdentityAcrossRepeatedSourceOccurrences(string backend)
    {
        // NFC, URI escaping and case folding would conflate some of these authored names.
        string[] names = ["漢字", "🎼", "é", "e\u0301", "A", "a", "/A", "#41", "A B", "A%20B", "A\n/A"];
        int[] occurrences = [0, 10, 1, 2, 3, 4, 5, 6, 7, 8, 9, 0, 3];
        using var output = new OutputStream("readable");
        var bytes = Export(backend, NavigationDocument(names, occurrences), output);
        using var pdf = PdfDocument.Open(bytes);

        AssertDestinations(pdf, names.Length, occurrences);
        AssertAuthoredNameBytes(bytes, names, occurrences);
    }

    [Theory]
    [InlineData("vector")]
    [InlineData("rasterized")]
    public void LegitimateUnicodeReplacementCharacterIsAcceptedAndDistinctFromQuestionMark(string backend)
    {
        string[] names = ["\ufffd", "?"];
        int[] occurrences = [0, 1, 0];
        using var output = new OutputStream("readable");
        var bytes = Export(backend, NavigationDocument(names, occurrences), output);
        using var pdf = PdfDocument.Open(bytes);

        AssertDestinations(pdf, names.Length, occurrences);
        AssertAuthoredNameBytes(bytes, names, occurrences);
    }

    public static IEnumerable<object[]> InvalidEmittedNames()
    {
        foreach (var backend in new[] { "vector", "rasterized" })
        foreach (var streamKind in new[] { "readable", "write-only", "non-seekable" })
        foreach (var targetKind in new[] { "definition", "link" })
        foreach (var invalidKind in new[] { "nul", "unpaired-high", "unpaired-low" })
            yield return [backend, streamKind, targetKind, invalidKind];
    }

    [Theory]
    [MemberData(nameof(InvalidEmittedNames))]
    public void EveryPlannedInternalNameIsValidatedBeforeAnyOutputMutation(string backend, string streamKind, string targetKind, string invalidKind)
    {
        // Theory-data serialization uses UTF8 and replaces unpaired surrogates. Construct the
        // deliberately invalid UTF16 inside the invocation rather than serializing that fixture.
        var invalid = invalidKind switch {
            "nul" => "target\0suffix",
            "unpaired-high" => "target" + new string((char)0xd800, 1),
            "unpaired-low" => new string((char)0xdc00, 1) + "target",
            _ => throw new ArgumentOutOfRangeException(nameof(invalidKind)) };
        if (invalidKind == "unpaired-high") invalid[^1].Should().Be((char)0xd800);
        else if (invalidKind == "unpaired-low") invalid[0].Should().Be((char)0xdc00);
        else invalid[6].Should().Be('\0');

        // Put the invalid name on the final page. Earlier pages must not be written first.
        var last = targetKind == "definition"
            ? new PdfContentPage(100, 80, [], NamedDestinations: [new PdfNamedDestination(invalid, 10, 20)])
            : new PdfContentPage(100, 80, [], [new PdfLinkOverlay(10, 10, 20, 10, null, "Internal", invalid)]);
        var document = new PdfContentDocument([new PdfContentPage(100, 80, []), last]);
        using var output = new OutputStream(streamKind);
        byte[] original = [0x31, 0x32, 0x33];
        output.Write(original);
        var calls = output.WriteCalls;
        var lengthChanges = output.SetLengthCalls;
        var positionChanges = output.PositionSetCalls;

        Action export = () => Export(backend, document, output);

        export.Should().Throw<ArgumentException>("an invalid emitted name must not alias a prefix or replacement character");
        output.Bytes.Should().Equal(original);
        output.WriteCalls.Should().Be(calls);
        output.SetLengthCalls.Should().Be(lengthChanges);
        output.PositionSetCalls.Should().Be(positionChanges);
    }

    [Theory]
    [InlineData("vector")]
    [InlineData("rasterized")]
    public void PreflightRetainsExistingPlanFilteringAndIgnoresUnusedExternalDestinationNames(string backend)
    {
        var invalid = "unused\0" + new string((char)0xd800, 1);
        var document = new PdfContentDocument([new PdfContentPage(100, 80, [], [
            new PdfLinkOverlay(10, 10, 20, 10, ExternalUri, "External", invalid),
            new PdfLinkOverlay(0, 0, 0, 10, null, "Discarded", invalid)],
            [new PdfNamedDestination(invalid, double.NaN, 20)])]);
        using var output = new OutputStream("readable");
        using var pdf = PdfDocument.Open(Export(backend, document, output));

        pdf.NumberOfPages.Should().Be(1);
        Links(pdf, 1).Should().ContainSingle().Which.Content.Should().Be("External");
        pdf.GetPage(1).GetHyperlinks().Should().ContainSingle().Which.Uri.Should().Be(ExternalUri);
    }

    [Theory]
    [InlineData("vector", null)]
    [InlineData("vector", "")]
    [InlineData("vector", "  ")]
    [InlineData("rasterized", null)]
    [InlineData("rasterized", "")]
    [InlineData("rasterized", "  ")]
    public void UnicodeTargetIsTheNullTooltipFallbackButAuthoredEmptyAndWhitespaceRemainExact(string backend, string? tooltip)
    {
        var document = new PdfContentDocument([
            new PdfContentPage(100, 80, [], [new PdfLinkOverlay(10, 10, 20, 10, null, tooltip, "α")]),
            new PdfContentPage(100, 80, [], NamedDestinations: [new PdfNamedDestination("α", 12, 20)])]);
        using var output = new OutputStream("readable");
        using var pdf = PdfDocument.Open(Export(backend, document, output));
        var annotation = Links(pdf, 1).Should().ContainSingle().Which;

        annotation.Content.Should().Be(tooltip ?? "α");
        AssertResolvedTarget(pdf, annotation, 2, 12, 60);
    }

    private static PdfContentDocument NavigationDocument(IReadOnlyList<string> names, IReadOnlyList<int> occurrences)
    {
        var links = occurrences.Select((target, index) =>
            new PdfLinkOverlay(5 + index * 12, 9, 10, 13, null, Tooltip + index, names[target])).ToList();
        links.Add(new PdfLinkOverlay(5, 40, 20, 10, ExternalUri, "External"));
        var pages = new List<PdfContentPage> {
            new(240.3, 80.7, [new PdfText(10, 60, 10, PdfFontFace.Regular, PdfColor.Black, "office", "Fixture")], links) };
        for (var index = 0; index < names.Count; index++)
            pages.Add(new PdfContentPage(120.3 + index, 90.7 + index, [],
                NamedDestinations: [new PdfNamedDestination(names[index], 13.125 + index, 18.25 + index)]));
        return new(pages, new PdfDocumentProperties(Title: "Unicode destinations") {
            Language = "en-GB", ViewerSettings = new(PdfViewerPageLayout.TwoColumnLeft, PdfViewerOpenMode.Normal),
            Outlines = [new PdfOutlineEntry("Destination", 1)] });
    }

    private static void AssertDestinations(PdfDocument pdf, int destinationCount, IReadOnlyList<int> occurrences)
    {
        var definitions = Resolve(pdf, Entry(pdf.Structure.Catalog.CatalogDictionary, "Dests"))
            .Should().BeOfType<DictionaryToken>().Which;
        definitions.Data.Should().HaveCount(destinationCount, "distinct ordinal names cannot collapse in the catalog");
        var links = Links(pdf, 1);
        links.Should().HaveCount(occurrences.Count + 1);
        for (var index = 0; index < occurrences.Count; index++)
        {
            var target = occurrences[index];
            var annotation = links[index];
            annotation.Content.Should().Be(Tooltip + index);
            Convert.ToDouble(annotation.Rectangle.Left).Should().BeApproximately(5 + index * 12, 0.002);
            Convert.ToDouble(annotation.Rectangle.Bottom).Should().BeApproximately(58.7, 0.002);
            AssertResolvedTarget(pdf, annotation, target + 2, 13.125 + target, 72.45);
        }
    }

    private static void AssertResolvedTarget(PdfDocument pdf, Annotation annotation, int expectedPage, double x, double top)
    {
        // Use the reader's current xref/catalog and actual page tree. Checking /Dest spelling alone
        // misses ASCII collisions and a source link that points at the wrong physical page.
        var name = Entry(annotation.AnnotationDictionary, "Dest").Should().BeOfType<NameToken>().Which;
        var definitions = Resolve(pdf, Entry(pdf.Structure.Catalog.CatalogDictionary, "Dests"))
            .Should().BeOfType<DictionaryToken>().Which;
        definitions.TryGet(name, out IToken destination).Should().BeTrue();
        var array = Resolve(pdf, destination).Should().BeOfType<ArrayToken>().Which;
        var actualPage = array.Data[0].Should().BeOfType<IndirectReferenceToken>().Which.Data;
        var pages = new List<IndirectReference>();
        ReadPageReferences(pdf, Entry(pdf.Structure.Catalog.CatalogDictionary, "Pages"), pages);
        actualPage.Should().Be(pages[expectedPage - 1]);
        array.Data[1].Should().BeOfType<NameToken>().Which.Data.Should().Be("XYZ");
        array.Data[2].Should().BeOfType<NumericToken>().Which.Double.Should().BeApproximately(x, 0.002);
        array.Data[3].Should().BeOfType<NumericToken>().Which.Double.Should().BeApproximately(top, 0.002);
    }

    private static void AssertAuthoredNameBytes(byte[] bytes, IReadOnlyList<string> names, IReadOnlyList<int> occurrences)
    {
        // The public reader above proves target resolution. Independently pin actual UTF8 identity
        // so a consistent but garbled encoding at both ends cannot satisfy that roundtrip alone.
        var text = Encoding.Latin1.GetString(bytes);
        var first = Regex.Match(text, @"\nstartxref\n\d+\n%%EOF\n");
        first.Success.Should().BeTrue();
        var original = text[..(first.Index + first.Length)];
        var targets = Regex.Matches(original, @"(?m)^/Dest\s*/(?<name>(?:#[0-9A-Fa-f]{2}|[^()<>{}\[\]/%\s#])+)")
            .Select(match => DecodeNameBytes(match.Groups["name"].Value)).ToArray();
        targets.Should().HaveCount(occurrences.Count);
        for (var index = 0; index < occurrences.Count; index++)
            targets[index].Should().Equal(Encoding.UTF8.GetBytes(names[occurrences[index]]));
    }

    private static byte[] DecodeNameBytes(string token)
    {
        var bytes = new List<byte>();
        for (var index = 0; index < token.Length; index++)
            if (token[index] == '#') { bytes.Add(Convert.ToByte(token.Substring(index + 1, 2), 16)); index += 2; }
            else bytes.Add((byte)token[index]);
        return bytes.ToArray();
    }

    private static void ReadPageReferences(PdfDocument pdf, IToken node, List<IndirectReference> pages)
    {
        var reference = node.Should().BeOfType<IndirectReferenceToken>().Which.Data;
        var dictionary = Resolve(pdf, node).Should().BeOfType<DictionaryToken>().Which;
        if (Entry(dictionary, "Type").Should().BeOfType<NameToken>().Which.Data == "Page")
        { pages.Add(reference); return; }
        foreach (var child in Entry(dictionary, "Kids").Should().BeOfType<ArrayToken>().Which.Data)
            ReadPageReferences(pdf, child, pages);
    }

    private static IToken Resolve(PdfDocument pdf, IToken token) => token is IndirectReferenceToken reference
        ? pdf.Structure.GetObject(reference.Data).Data : token;

    private static IToken Entry(DictionaryToken dictionary, string name)
    {
        dictionary.TryGet(NameToken.Create(name), out IToken token).Should().BeTrue();
        return token;
    }

    private static Annotation[] Links(PdfDocument pdf, int page) =>
        pdf.GetPage(page).ExperimentalAccess.GetAnnotations().Where(a => a.Type == AnnotationType.Link).ToArray();

    private static void AssertCatalogAndStreams(byte[] bytes, PdfDocument pdf)
    {
        Convert.ToDouble(pdf.GetPage(1).Width).Should().BeApproximately(240.3, 0.0001);
        Convert.ToDouble(pdf.GetPage(1).Height).Should().BeApproximately(80.7, 0.0001);
        Entry(pdf.Structure.Catalog.CatalogDictionary, "PageLayout").Should().BeOfType<NameToken>().Which.Data.Should().Be("TwoColumnLeft");
        var text = Encoding.Latin1.GetString(bytes);
        text.Should().Contain("/Lang <FEFF0065006E002D00470042>").And.Contain("/Outlines");
        var first = Regex.Match(text, @"\nstartxref\n(?<offset>\d+)\n%%EOF\n");
        first.Success.Should().BeTrue();
        using var original = PdfDocument.Open(bytes[..(first.Index + first.Length)]);
        var xref = int.Parse(first.Groups["offset"].Value, CultureInfo.InvariantCulture);
        var lines = text[xref..].Split('\n');
        var count = int.Parse(lines[1].Split(' ')[1], CultureInfo.InvariantCulture);
        var streams = 0;
        for (var number = 1; number < count; number++)
        {
            if (!lines[number + 2].EndsWith(" n ", StringComparison.Ordinal)) continue;
            var reference = new IndirectReference(number, 0);
            if (original.Structure.GetObject(reference).Data is not StreamToken before) continue;
            var after = pdf.Structure.GetObject(reference).Data.Should().BeOfType<StreamToken>().Which;
            after.Data.ToArray().Should().Equal(before.Data.ToArray());
            streams++;
        }
        streams.Should().BeGreaterThan(2, "annotation updates preserve existing content, font and image streams");
    }

    private static byte[] Export(string backend, PdfContentDocument document, OutputStream output)
    {
        var count = backend == "rasterized"
            ? SkiaPdfWriter.WriteRasterized(document, output, 72, includeSelectableText: true, imageDiagnostics: null, fontSource: Font)
            : SkiaPdfWriter.Write(document, output, imageDiagnostics: null, fontSource: Font);
        count.Should().Be(document.Pages.Count);
        return output.Bytes;
    }

    private static Stream Font(string? _, PdfFontFace face) =>
        File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Fonts", "Carlito-Regular.ttf"));

    private sealed class OutputStream(string kind) : Stream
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
        public override long Position { get => CanSeek ? _inner.Position : throw new NotSupportedException(); set { if (!CanSeek) throw new NotSupportedException(); PositionSetCalls++; _inner.Position = value; } }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => CanRead ? _inner.Read(buffer, offset, count) : throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => CanSeek ? _inner.Seek(offset, origin) : throw new NotSupportedException();
        public override void SetLength(long value) { if (!CanSeek) throw new NotSupportedException(); SetLengthCalls++; _inner.SetLength(value); }
        public override void Write(byte[] buffer, int offset, int count) { WriteCalls++; _inner.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { WriteCalls++; _inner.Write(buffer); }
        protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
    }
}
