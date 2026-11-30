using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class DocxSnapshotCodecTests
{
    private const string Marker = "freew/snapshot.xml";
    private const string MarkerType = "application/vnd.freew.snapshot+xml";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MixedContracts_AllSixSlotsMultipleSectionsAndLinksSurviveSnapshot(bool strict)
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("first") { SectionBreak = new Section(new PageSettings()) });
        document.Blocks.Add(new Paragraph("middle") { SectionBreak = new Section(new PageSettings()) });
        document.Blocks.Add(new Paragraph("last"));
        document.Preserved.SourceDocxConformance = strict ? OoxmlDocumentConformance.Strict : OoxmlDocumentConformance.Transitional;
        document.Sections[0].Page.DifferentFirstPage = true;
        document.Sections[0].Page.DifferentOddEvenPages = true;
        var first = document.Sections[0].HeadersFooters;
        first.Header = new HeaderFooter("legacy header");
        first.Footer = Ordered("ordered footer");
        first.FirstHeader = Opaque(document, "header-supported", isHeader: true);
        first.FirstFooter = new HeaderFooter("legacy first footer");
        first.EvenHeader = Ordered("ordered even header");
        first.EvenFooter = Opaque(document, "footer-supported", isHeader: false);
        // Middle slots are linked by absence. Final uses a source-owned part also referenced by
        // section one and an inactive ordered slot; names cannot be inferred from slot order.
        document.FirstHeader = first.FirstHeader;
        document.EvenFooter = Ordered("inactive final footer");

        var clone = DocxSnapshotCodec.Clone(document);
        var again = DocxSnapshotCodec.Clone(clone);

        foreach (var read in new[] { clone, again })
        {
            read.Preserved.SourceDocxConformance.Should().Be(document.Preserved.SourceDocxConformance);
            var slots = read.Sections[0].HeadersFooters;
            AssertLegacy(slots.Header, "legacy header");
            AssertOrdered(slots.Footer, "ordered footer");
            AssertOpaque(slots.FirstHeader);
            AssertLegacy(slots.FirstFooter, "legacy first footer");
            AssertOrdered(slots.EvenHeader, "ordered even header");
            AssertOpaque(slots.EvenFooter);
            read.Sections[1].HeadersFooters.IsEmpty.Should().BeTrue();
            read.Sections[1].HeadersFooters.Header.Should().BeNull("linked slots must remain absent");
            AssertOpaque(read.FirstHeader);
            AssertOrdered(read.EvenFooter, "inactive final footer");
            read.Preserved.Parts.Should().NotContain(part => part.PartName.Contains("snapshot", StringComparison.OrdinalIgnoreCase));
            using var userSave = new MemoryStream();
            DocxWriter.Write(read, userSave);
            using var zip = Open(userSave);
            zip.GetEntry(Marker).Should().BeNull();
            ReadXml(zip, "[Content_Types].xml").Descendants().Attributes("ContentType")
                .Should().NotContain(attribute => attribute.Value == MarkerType);
        }
        // Source-only fixtures contain otherwise supported XML, yet must never become editable.
        document.Header.Should().BeNull();
        document.Sections[0].HeadersFooters.Header!.PlainText.Should().Be("legacy header");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AllLegacySnapshotsRemainOrdinaryDocxReadableWithoutPrivateMetadata(bool strict)
    {
        var source = TextDocument.CreateEmpty();
        source.Header = new HeaderFooter("legacy");
        source.Preserved.SourceDocxConformance = strict ? OoxmlDocumentConformance.Strict : null;
        using var snapshot = Snapshot(source);
        using (var zip = Open(snapshot))
        {
            zip.GetEntry(Marker).Should().BeNull();
            ReadXml(zip, "[Content_Types].xml").Descendants().Attributes("ContentType")
                .Should().NotContain(attribute => attribute.Value == MarkerType);
        }
        snapshot.Position = 0;
        var ordinaryRead = DocxReader.Read(snapshot);
        AssertLegacy(ordinaryRead.Header, "legacy");
        ordinaryRead.Preserved.SourceDocxConformance.Should().Be(strict
            ? OoxmlDocumentConformance.Strict : OoxmlDocumentConformance.Transitional);
    }

    [Fact]
    public void MarkerFreeOldSnapshotRetainsLegacyImportAndActualStrictEncoding()
    {
        var source = TextDocument.CreateEmpty();
        source.Header = Ordered("old recovery");
        using var buffer = new MemoryStream();
        DocxFileAdapter.Strict().Save(source, buffer);
        buffer.Position = 0;

        var read = DocxSnapshotCodec.FileAdapter.Load(buffer);

        AssertLegacy(read.Header, "old recovery");
        read.Preserved.SourceDocxConformance.Should().Be(OoxmlDocumentConformance.Strict);
        buffer.Position = 0;
        DocxReader.Read(buffer).Header!.HasOrderedBlocks.Should().BeFalse("ordinary Open remains Legacy");
    }

    [Fact]
    public void SnapshotMarkerIsOnlyConsumedByCodecAndNeverBecomesPreservedContent()
    {
        var source = TextDocument.CreateEmpty();
        source.Header = Ordered("ordered");
        using var snapshot = Snapshot(source);
        var ordinaryOpen = () => DocxReader.Read(snapshot);
        ordinaryOpen.Should().Throw<InvalidDataException>();
        snapshot.Position = 0;

        var read = DocxSnapshotCodec.FileAdapter.Load(snapshot);

        AssertOrdered(read.Header, "ordered");
        read.Preserved.Parts.Should().NotContain(part => part.PartName == "/" + Marker);
        using var output = new MemoryStream();
        new DocxFileAdapter().Save(read, output);
        using var zip = Open(output);
        zip.GetEntry(Marker).Should().BeNull();
    }

    [Fact]
    public void OrdinaryReaderRefusesPrivateContentTypeEvenUnderAForeignPartName()
    {
        using var package = new MemoryStream();
        DocxWriter.Write(TextDocument.CreateEmpty(), package);
        package.Position = 0;
        using (var zip = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
        {
            var types = ReadXml(zip, "[Content_Types].xml");
            types.Root!.Add(new XElement(Ct + "Override", new XAttribute("PartName", "/customXml/foreign.xml"),
                new XAttribute("ContentType", MarkerType)));
            Replace(zip, "[Content_Types].xml", types.ToString());
            Replace(zip, "customXml/foreign.xml", "<foreign/>");
        }
        package.Position = 0;

        var read = () => DocxReader.Read(package);

        read.Should().Throw<InvalidDataException>().WithMessage("*Recover Documents*");
    }

    [Theory]
    [InlineData("version")]
    [InlineData("namespace")]
    [InlineData("unknown-attribute")]
    [InlineData("contract")]
    [InlineData("constraints")]
    [InlineData("part")]
    [InlineData("duplicate-story")]
    [InlineData("package-bytes")]
    [InlineData("missing-story")]
    [InlineData("content-type")]
    [InlineData("duplicate-entry")]
    [InlineData("case-alias")]
    public void MalformedForeignOrInconsistentMetadataIsRefusedWithoutChangingInput(string change)
    {
        var source = TextDocument.CreateEmpty();
        source.Header = Ordered("source");
        using var snapshot = Snapshot(source);
        using (var zip = new ZipArchive(snapshot, ZipArchiveMode.Update, leaveOpen: true))
        {
            var marker = ReadXml(zip, Marker);
            var story = marker.Root!.Elements().Single();
            switch (change)
            {
                case "version": marker.Root.SetAttributeValue("version", "2"); break;
                case "namespace":
                    marker.Root.Attributes().Where(attribute => attribute.IsNamespaceDeclaration).Remove();
                    marker.Root.Name = XName.Get("snapshot", "urn:foreign");
                    break;
                case "unknown-attribute": marker.Root.SetAttributeValue("unknown", "1"); break;
                case "contract": story.SetAttributeValue("contract", "Legacy"); break;
                case "constraints": story.SetAttributeValue("constraints", "256"); break;
                case "part": story.SetAttributeValue("part", "/word/foreign.xml"); break;
                case "duplicate-story": marker.Root.Add(new XElement(story)); break;
                case "package-bytes": Replace(zip, "word/document.xml", "<changed/>"); break;
                case "missing-story": zip.GetEntry("word/header1.xml")!.Delete(); break;
                case "content-type":
                    var types = ReadXml(zip, "[Content_Types].xml");
                    types.Root!.Elements(Ct + "Override").Single(element => (string?)element.Attribute("PartName") == "/" + Marker)
                        .SetAttributeValue("ContentType", "application/foreign+xml");
                    Replace(zip, "[Content_Types].xml", types.ToString());
                    break;
                case "duplicate-entry": using (var target = zip.CreateEntry("word/document.xml").Open()) target.WriteByte(1); break;
                case "case-alias": using (var target = zip.CreateEntry("WORD/document.xml").Open()) target.WriteByte(1); break;
            }
            Replace(zip, Marker, marker.ToString());
        }
        var before = snapshot.ToArray();
        snapshot.Position = 0;

        var read = () => DocxSnapshotCodec.FileAdapter.Load(snapshot);

        if (change is "duplicate-entry" or "case-alias")
            read.Should().Throw<Free.Shared.Opc.WorkbookInvalidException>();
        else
            read.Should().Throw<InvalidDataException>();
        snapshot.ToArray().Should().Equal(before);
        source.Header!.PlainText.Should().Be("source");
    }

    [Theory]
    [InlineData("reserved-name")]
    [InlineData("private-type")]
    public void ReservedMetadataCollisionIsRefusedByBothSnapshotAndUserWriterBeforeTargetMutation(string collision)
    {
        var document = TextDocument.CreateEmpty();
        document.Preserved.Parts.Add(new PreservedPart(collision == "reserved-name" ? "/" + Marker : "/customXml/foreign.xml",
            Encoding.UTF8.GetBytes("<foreign/>"), collision == "private-type" ? MarkerType : "application/xml"));
        foreach (var snapshot in new[] { false, true })
        {
            using var target = new MemoryStream();
            target.Write([1, 2, 3]);
            var save = () => { if (snapshot) DocxSnapshotCodec.FileAdapter.Save(document, target); else DocxWriter.Write(document, target); };
            save.Should().Throw<InvalidDataException>();
            target.Position.Should().Be(3);
            target.ToArray().Should().Equal(1, 2, 3);
        }
    }

    [Fact]
    public void UnsupportedSourceConstraintFlagsCannotProduceAnUnreadableSnapshot()
    {
        var document = TextDocument.CreateEmpty();
        document.Header = Opaque(document, "unsupported-constraint", true, (HeaderFooterSourceConstraints)8);
        using var target = new MemoryStream();
        target.Write([1, 2, 3]);

        var save = () => DocxSnapshotCodec.FileAdapter.Save(document, target);

        save.Should().Throw<NotSupportedException>();
        target.ToArray().Should().Equal(1, 2, 3);
    }

    [Fact]
    public void SourceConformanceCopiesWithoutBecomingUnsupportedContentOrChangingExplicitWriters()
    {
        var source = TextDocument.CreateEmpty();
        source.Preserved.SourceDocxConformance = OoxmlDocumentConformance.Strict;
        source.Preserved.IsEmpty.Should().BeTrue();
        var copied = new TextDocument();
        copied.Preserved.CopyFrom(source.Preserved);
        copied.Preserved.SourceDocxConformance.Should().Be(OoxmlDocumentConformance.Strict);
        var shell = new TextDocument();
        DocumentModelCloner.CopyShellBase(source, shell);
        shell.Preserved.SourceDocxConformance.Should().Be(OoxmlDocumentConformance.Strict);
        using var explicitTransitional = new MemoryStream();
        DocxWriter.Write(source, explicitTransitional);
        using var zip = Open(explicitTransitional);
        ReadXml(zip, "word/document.xml").Root!.Name.Namespace.Should().Be(W);
        source.Preserved.SourceDocxConformance.Should().Be(OoxmlDocumentConformance.Strict);
        TextDocument.CreateEmpty().Preserved.SourceDocxConformance.Should().BeNull();
    }

    private static HeaderFooter Ordered(string text) => HeaderFooter.FromOrderedBlocks([new Paragraph(text)]);
    private static HeaderFooter Opaque(TextDocument document, string name, bool isHeader,
        HeaderFooterSourceConstraints constraints = HeaderFooterSourceConstraints.None)
    {
        var part = new PreservedPart("/word/stories/" + name + ".xml",
            Encoding.UTF8.GetBytes(new XElement(W + (isHeader ? "hdr" : "ftr"),
                new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "supported source-only")))).ToString()),
            "application/vnd.openxmlformats-officedocument.wordprocessingml." + (isHeader ? "header" : "footer") + "+xml");
        document.Preserved.Parts.Add(part);
        return HeaderFooter.FromPreservedSource(new HeaderFooterOriginalSource(part.PartName, "CallerOwnedSource", [part], constraints, isHeader: isHeader));
    }
    private static void AssertLegacy(HeaderFooter? story, string text)
    {
        story.Should().NotBeNull(); story!.HasOrderedBlocks.Should().BeFalse(); story.IsReadOnly.Should().BeFalse();
        story.PlainText.Should().Be(text);
    }
    private static void AssertOrdered(HeaderFooter? story, string text)
    {
        story.Should().NotBeNull(); story!.HasOrderedBlocks.Should().BeTrue(); story.IsReadOnly.Should().BeFalse();
        story.PlainText.Should().Be(text);
    }
    private static void AssertOpaque(HeaderFooter? story)
    {
        story.Should().NotBeNull(); story!.IsReadOnly.Should().BeTrue(); story.HasOrderedBlocks.Should().BeFalse();
        story.Paragraphs.Should().BeEmpty(); story.OriginalSource!.UnsupportedReason.Should().Be("SnapshotSourceOnly");
    }
    private static MemoryStream Snapshot(TextDocument document)
    {
        var stream = new MemoryStream(); DocxSnapshotCodec.FileAdapter.Save(document, stream); stream.Position = 0; return stream;
    }
    private static ZipArchive Open(MemoryStream stream) { stream.Position = 0; return new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true); }
    private static XDocument ReadXml(ZipArchive zip, string name) { using var input = zip.GetEntry(name)!.Open(); return XDocument.Load(input); }
    private static void Replace(ZipArchive zip, string name, string text)
    { zip.GetEntry(name)?.Delete(); using var writer = new StreamWriter(zip.CreateEntry(name).Open()); writer.Write(text); }
}
