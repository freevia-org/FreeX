using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

public sealed class DocumentCompareUniqueTrailingRowDocxTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Author = "Review";
    private const string Date = "2026-01-01T00:00:00Z";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UniqueTrailingCompareChangeWritesANativeRowRevisionThatFreshReviewCanResolve(bool append)
    {
        var kind = append ? RevisionKind.Inserted : RevisionKind.Deleted;
        // Independent, native OOXML controls establish that the existing row model/codec/review
        // can represent this structural role before any Compare capability assertion is reached.
        var referenceBytes = AuthorPackage(twoRows: true, kind); AssertSchema(referenceBytes);
        AssertMarker(DocumentXml(referenceBytes), kind);
        var reference = Read(referenceBytes); AssertPending(reference, kind);
        var referenceSaved = Write(reference); AssertSchema(referenceSaved); AssertMarker(DocumentXml(referenceSaved), kind);
        AssertPending(Read(referenceSaved), kind);
        AssertBothReviewRoles(referenceSaved, append);

        var originalBytes = AuthorPackage(twoRows: !append); var revisedBytes = AuthorPackage(twoRows: append);
        AssertSchema(originalBytes); AssertSchema(revisedBytes);
        var original = Read(originalBytes); var revised = Read(revisedBytes);
        RowText(original).Should().Equal(append ? ["KEEP_ALPHA"] : ["KEEP_ALPHA", "ADDED_BRAVO"]);
        RowText(revised).Should().Equal(append ? ["KEEP_ALPHA", "ADDED_BRAVO"] : ["KEEP_ALPHA"]);
        var originalTable = original.Blocks.OfType<Table>().Single(); var originalRows = originalTable.Rows.ToArray();
        var revisedTable = revised.Blocks.OfType<Table>().Single(); var revisedRows = revisedTable.Rows.ToArray();
        var originalXml = DocumentXml(Write(original)); var revisedXml = DocumentXml(Write(revised));
        var compared = DocumentCompare.Compare(original, revised, Author, Date);
        AssertInputs();
        var output = Write(compared); AssertSchema(output);
        // This is a separate wire gate: an unmarked revised clone is not accepted merely because
        // its visible table already equals the accepted document.
        AssertMarker(DocumentXml(output), kind);
        var fresh = Read(output); AssertPending(fresh, kind);
        AssertBothReviewRoles(output, append);
        AssertInputs();

        void AssertInputs()
        {
            original.Blocks.OfType<Table>().Single().Should().BeSameAs(originalTable); originalTable.Rows.Should().Equal(originalRows);
            revised.Blocks.OfType<Table>().Single().Should().BeSameAs(revisedTable); revisedTable.Rows.Should().Equal(revisedRows);
            XNode.DeepEquals(originalXml, DocumentXml(Write(original))).Should().BeTrue();
            XNode.DeepEquals(revisedXml, DocumentXml(Write(revised))).Should().BeTrue();
            originalRows.Concat(revisedRows).Should().OnlyContain(row => row.RowRevision == RevisionKind.None);
        }
    }

    private static void AssertBothReviewRoles(byte[] pending, bool append)
    {
        var accepted = Read(pending); var acceptBus = new DocumentCommandBus(new Context(accepted));
        RevisionResolutionCoordinator.AcceptAll(acceptBus, accepted).Should().BeTrue();
        RowText(accepted).Should().Equal(append ? ["KEEP_ALPHA", "ADDED_BRAVO"] : ["KEEP_ALPHA"]);
        TrackChanges.HasRevisions(accepted).Should().BeFalse();
        var acceptedBytes = Write(accepted); AssertSchema(acceptedBytes);
        RowText(Read(acceptedBytes)).Should().Equal(RowText(accepted)); AssertNoRowMarkers(DocumentXml(acceptedBytes));
        var rejected = Read(pending); var rejectBus = new DocumentCommandBus(new Context(rejected));
        RevisionResolutionCoordinator.RejectAll(rejectBus, rejected).Should().BeTrue();
        RowText(rejected).Should().Equal(append ? ["KEEP_ALPHA"] : ["KEEP_ALPHA", "ADDED_BRAVO"]);
        TrackChanges.HasRevisions(rejected).Should().BeFalse();
        var rejectedBytes = Write(rejected); AssertSchema(rejectedBytes);
        RowText(Read(rejectedBytes)).Should().Equal(RowText(rejected)); AssertNoRowMarkers(DocumentXml(rejectedBytes));
    }
    private static void AssertPending(TextDocument document, RevisionKind kind)
    {
        var rows = document.Blocks.OfType<Table>().Single().Rows;
        rows.Select(row => row.Cells.Single().Paragraphs.Single().PlainText).Should().Equal("KEEP_ALPHA", "ADDED_BRAVO");
        rows[0].RowRevision.Should().Be(RevisionKind.None); rows[1].RowRevision.Should().Be(kind);
        rows[1].RowRevisionAuthor.Should().Be(Author); rows[1].RowRevisionDateXml.Should().Be(Date);
        TrackChanges.HasRevisions(document).Should().BeTrue();
    }
    private static void AssertMarker(XDocument document, RevisionKind kind)
    {
        var rows = document.Descendants(W + "tr").ToArray(); rows.Should().HaveCount(2);
        var firstProperties = rows[0].Element(W + "trPr");
        (firstProperties?.Element(W + "ins")).Should().BeNull(); (firstProperties?.Element(W + "del")).Should().BeNull();
        var name = kind == RevisionKind.Inserted ? "ins" : "del";
        var marker = rows[1].Element(W + "trPr")?.Element(W + name);
        marker.Should().NotBeNull("the actual changed row must have native trPr revision metadata");
        marker!.Attribute(W + "author")!.Value.Should().Be(Author); marker.Attribute(W + "date")!.Value.Should().Be(Date);
        marker.Attribute(W + "id").Should().NotBeNull();
        (rows[1].Element(W + "trPr")?.Element(W + (kind == RevisionKind.Inserted ? "del" : "ins"))).Should().BeNull();
        string.Concat(rows[1].Descendants(W + "t").Select(t => t.Value)).Should().Be("ADDED_BRAVO");
    }
    private static void AssertNoRowMarkers(XDocument document) => document.Descendants(W + "trPr")
        .SelectMany(p => p.Elements()).Should().NotContain(p => p.Name == W + "ins" || p.Name == W + "del");
    private static string[] RowText(TextDocument document) => document.Blocks.OfType<Table>().Single().Rows
        .Select(row => row.Cells.Single().Paragraphs.Single().PlainText).ToArray();
    private static TextDocument Read(byte[] bytes) { using var stream = new MemoryStream(bytes); return DocxReader.Read(stream); }
    private static byte[] Write(TextDocument document) { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static XDocument DocumentXml(byte[] bytes)
    { using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read); using var stream = zip.GetEntry("word/document.xml")!.Open(); return XDocument.Load(stream); }
    private static void AssertSchema(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes); using var package = WordprocessingDocument.Open(stream, false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(e => e.Description).Should().BeEmpty();
    }
    private static byte[] AuthorPackage(bool twoRows, RevisionKind kind = RevisionKind.None)
    {
        XElement Row(string text, bool changed) => new(W + "tr",
            changed && kind != RevisionKind.None ? new XElement(W + "trPr", new XElement(W + (kind == RevisionKind.Inserted ? "ins" : "del"),
                new XAttribute(W + "id", "10"), new XAttribute(W + "author", Author), new XAttribute(W + "date", Date))) : null,
            new XElement(W + "tc", new XElement(W + "tcPr", new XElement(W + "tcW", new XAttribute(W + "w", "2400"), new XAttribute(W + "type", "dxa"))),
                new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", text)))));
        var xml = new XDocument(new XElement(W + "document", new XAttribute(XNamespace.Xmlns + "w", W), new XElement(W + "body",
            new XElement(W + "tbl", new XElement(W + "tblPr", new XElement(W + "tblW", new XAttribute(W + "w", "2400"), new XAttribute(W + "type", "dxa"))),
                new XElement(W + "tblGrid", new XElement(W + "gridCol", new XAttribute(W + "w", "2400"))),
                Row("KEEP_ALPHA", false), twoRows ? Row("ADDED_BRAVO", true) : null))));
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            void Part(string name, string text) { using var writer = new StreamWriter(zip.CreateEntry(name).Open()); writer.Write(text); }
            Part("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>
                """);
            Part("_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="main" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>
                """);
            Part("word/document.xml", xml.ToString(SaveOptions.DisableFormatting));
        }
        return output.ToArray();
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
