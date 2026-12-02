using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

/// <summary>
/// Public DOCX read/write/read coverage for the distinction between an imported explicit zero
/// threshold and an omitted threshold. This tests FreeW's model layering, not Word's rendering
/// interpretation of w:kern="0".
/// </summary>
public sealed class ExplicitZeroKerningRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const double InheritedThresholdPt = 12;
    private const string ParagraphStyleId = "KerningParagraph";
    private const string CharacterStyleId = "KerningCharacter";

    public enum KerningSource { DocumentDefaults, ParagraphStyle, CharacterStyle }

    [Theory]
    [InlineData(KerningSource.DocumentDefaults)]
    [InlineData(KerningSource.ParagraphStyle)]
    [InlineData(KerningSource.CharacterStyle)]
    public void ImportedDirectZero_RemainsAnOverrideOfThePositiveInheritedThreshold(KerningSource source)
    {
        var imported = Read(CreatePackage(source, directThresholdPt: 0));
        AssertInheritanceSource(imported, source);
        OnlyRun(imported).Formatting.KerningMinSizePt.Should().Be(0);

        var saved = Write(imported);
        var reopened = Read(saved);

        OnlyRun(reopened).Formatting.KerningMinSizePt.Should().Be(0,
            "saving must not turn an explicit run value into null and expose the positive inherited threshold");
        AssertInheritanceSource(reopened, source);
        SavedRunKerning(saved).Should().Be("0");
    }

    [Theory]
    [InlineData(KerningSource.DocumentDefaults)]
    [InlineData(KerningSource.ParagraphStyle)]
    [InlineData(KerningSource.CharacterStyle)]
    public void OmittedDirectThreshold_RemainsUnsetAndKeepsItsPositiveInheritanceSource(KerningSource source)
    {
        var imported = Read(CreatePackage(source, directThresholdPt: null));
        OnlyRun(imported).Formatting.KerningMinSizePt.Should().BeNull();
        AssertInheritanceSource(imported, source);

        var saved = Write(imported);
        var reopened = Read(saved);

        OnlyRun(reopened).Formatting.KerningMinSizePt.Should().BeNull(
            "an omitted override must not become an explicit zero or a baked-in inherited value");
        AssertInheritanceSource(reopened, source);
        SavedRunKerning(saved).Should().BeNull();
    }

    [Theory]
    [InlineData(KerningSource.DocumentDefaults)]
    [InlineData(KerningSource.ParagraphStyle)]
    [InlineData(KerningSource.CharacterStyle)]
    public void PositiveDirectThreshold_RemainsDistinctFromThePositiveInheritedThreshold(KerningSource source)
    {
        var imported = Read(CreatePackage(source, directThresholdPt: 8));
        OnlyRun(imported).Formatting.KerningMinSizePt.Should().Be(8);
        AssertInheritanceSource(imported, source);

        var saved = Write(imported);
        var reopened = Read(saved);

        OnlyRun(reopened).Formatting.KerningMinSizePt.Should().Be(8);
        AssertInheritanceSource(reopened, source);
        SavedRunKerning(saved).Should().Be("16", "DOCX thresholds use half-points");
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(null)]
    [InlineData(12d)]
    public void ImportedDocumentDefault_PreservesZeroVersusOmittedVersusPositive(double? thresholdPt)
    {
        var imported = Read(CreatePackage(KerningSource.DocumentDefaults,
            directThresholdPt: null, inheritedThresholdPt: thresholdPt));
        imported.DefaultRun.KerningMinSizePt.Should().Be(thresholdPt);
        OnlyRun(imported).Formatting.KerningMinSizePt.Should().BeNull();

        var saved = Write(imported);
        var reopened = Read(saved);

        reopened.DefaultRun.KerningMinSizePt.Should().Be(thresholdPt,
            "the public model distinguishes an explicit document default from an omitted one");
        OnlyRun(reopened).Formatting.KerningMinSizePt.Should().BeNull();
        var defaultKerning = Part(saved, "word/styles.xml").Root!
            .Element(W + "docDefaults")?.Element(W + "rPrDefault")?
            .Element(W + "rPr")?.Element(W + "kern")?.Attribute(W + "val")?.Value;
        defaultKerning.Should().Be(HalfPoints(thresholdPt));
        SavedRunKerning(saved).Should().BeNull();
    }

    private static void AssertInheritanceSource(TextDocument document, KerningSource source)
    {
        var paragraph = document.Blocks.OfType<Paragraph>().Single();
        var run = paragraph.Runs.Single();
        paragraph.StyleId.Should().Be(source == KerningSource.ParagraphStyle ? ParagraphStyleId : null);
        run.StyleId.Should().Be(source == KerningSource.CharacterStyle ? CharacterStyleId : null);
        var threshold = source switch
        {
            KerningSource.DocumentDefaults => document.DefaultRun.KerningMinSizePt,
            KerningSource.ParagraphStyle => document.Styles[ParagraphStyleId].Run.KerningMinSizePt,
            KerningSource.CharacterStyle => document.Styles[CharacterStyleId].Run.KerningMinSizePt,
            _ => throw new ArgumentOutOfRangeException(nameof(source)),
        };
        threshold.Should().Be(InheritedThresholdPt);
    }

    private static Run OnlyRun(TextDocument document) => document.Blocks.OfType<Paragraph>().Single().Runs.Single();

    private static TextDocument Read(byte[] package)
    {
        using var stream = new MemoryStream(package, writable: false);
        return DocxReader.Read(stream);
    }

    private static byte[] Write(TextDocument document)
    {
        using var stream = new MemoryStream();
        DocxWriter.Write(document, stream);
        return stream.ToArray();
    }

    private static string? SavedRunKerning(byte[] package) => Part(package, "word/document.xml")
        .Root!.Element(W + "body")!.Elements(W + "p").Single()
        .Elements(W + "r").Single().Element(W + "rPr")?.Element(W + "kern")?.Attribute(W + "val")?.Value;

    private static XDocument Part(byte[] package, string path)
    {
        using var stream = new MemoryStream(package, writable: false);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        using var entry = zip.GetEntry(path)!.Open();
        return XDocument.Load(entry);
    }

    private static string? HalfPoints(double? points) => points is { } value
        ? (value * 2).ToString("0", CultureInfo.InvariantCulture) : null;

    private static XElement? Kerning(double? points) => HalfPoints(points) is { } value
        ? new XElement(W + "kern", new XAttribute(W + "val", value)) : null;

    private static byte[] CreatePackage(KerningSource source, double? directThresholdPt,
        double? inheritedThresholdPt = InheritedThresholdPt)
    {
        // Generated entirely in memory. There are no author/company/custom properties, paths,
        // external relationships, document-embedded fonts or persisted binary fixtures.
        var styles = new XDocument(new XElement(W + "styles",
            new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            new XElement(W + "docDefaults", new XElement(W + "rPrDefault", new XElement(W + "rPr",
                source == KerningSource.DocumentDefaults ? Kerning(inheritedThresholdPt) : null))),
            new XElement(W + "style", new XAttribute(W + "type", "paragraph"),
                new XAttribute(W + "default", "1"), new XAttribute(W + "styleId", "Normal"),
                new XElement(W + "name", new XAttribute(W + "val", "Normal"))),
            source == KerningSource.ParagraphStyle
                ? new XElement(W + "style", new XAttribute(W + "type", "paragraph"),
                    new XAttribute(W + "styleId", ParagraphStyleId),
                    new XElement(W + "name", new XAttribute(W + "val", "Kerning Paragraph")),
                    new XElement(W + "basedOn", new XAttribute(W + "val", "Normal")),
                    new XElement(W + "rPr", Kerning(inheritedThresholdPt))) : null,
            source == KerningSource.CharacterStyle
                ? new XElement(W + "style", new XAttribute(W + "type", "character"),
                    new XAttribute(W + "styleId", CharacterStyleId),
                    new XElement(W + "name", new XAttribute(W + "val", "Kerning Character")),
                    new XElement(W + "rPr", Kerning(inheritedThresholdPt))) : null));
        var document = new XDocument(new XElement(W + "document",
            new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            new XElement(W + "body", new XElement(W + "p",
                source == KerningSource.ParagraphStyle
                    ? new XElement(W + "pPr", new XElement(W + "pStyle", new XAttribute(W + "val", ParagraphStyleId))) : null,
                new XElement(W + "r", new XElement(W + "rPr",
                    source == KerningSource.CharacterStyle
                        ? new XElement(W + "rStyle", new XAttribute(W + "val", CharacterStyleId)) : null,
                    Kerning(directThresholdPt)), new XElement(W + "t", "kerning probe"))))));
        XNamespace contentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
        XNamespace relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
        const string officeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddPart(zip, "[Content_Types].xml", new XDocument(new XElement(contentTypes + "Types",
                new XElement(contentTypes + "Default", new XAttribute("Extension", "rels"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(contentTypes + "Default", new XAttribute("Extension", "xml"),
                    new XAttribute("ContentType", "application/xml")),
                new XElement(contentTypes + "Override", new XAttribute("PartName", "/word/document.xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")),
                new XElement(contentTypes + "Override", new XAttribute("PartName", "/word/styles.xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml")))));
            AddPart(zip, "_rels/.rels", new XDocument(new XElement(relationships + "Relationships",
                new XElement(relationships + "Relationship", new XAttribute("Id", "rIdDocument"),
                    new XAttribute("Type", officeRelationships + "officeDocument"), new XAttribute("Target", "word/document.xml")))));
            AddPart(zip, "word/_rels/document.xml.rels", new XDocument(new XElement(relationships + "Relationships",
                new XElement(relationships + "Relationship", new XAttribute("Id", "rIdStyles"),
                    new XAttribute("Type", officeRelationships + "styles"), new XAttribute("Target", "styles.xml")))));
            AddPart(zip, "word/document.xml", document);
            AddPart(zip, "word/styles.xml", styles);
        }
        return stream.ToArray();
    }

    private static void AddPart(ZipArchive zip, string path, XDocument xml)
    {
        using var entry = zip.CreateEntry(path).Open();
        xml.Save(entry);
    }
}
