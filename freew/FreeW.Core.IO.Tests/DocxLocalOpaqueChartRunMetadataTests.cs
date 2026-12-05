using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class DocxLocalOpaqueChartRunMetadataTests
{
    private static readonly XNamespace W = DocxNoteChartTestPackage.W;
    private static readonly XNamespace R = DocxNoteChartTestPackage.R;
    private static readonly XNamespace A = DocxNoteChartTestPackage.A;
    private static readonly XNamespace Rel = DocxNoteChartTestPackage.Rel;
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Cx = "http://schemas.microsoft.com/office/drawing/2014/chartex";
    private const string ChartExRelationship = "http://schemas.microsoft.com/office/2014/relationships/chartEx";
    private const string ChartExContentType = "application/vnd.ms-office.chartex+xml";

    [Theory]
    [InlineData("header")]
    [InlineData("footer")]
    [InlineData("comment")]
    public void UnsupportedPartLocalChartRemainsOpaqueAndRetainsItsDeclaredRunMetadata(string story)
    {
        var source = Author(story); var unchangedSource = source.ToArray();
        using (var archive = new ZipArchive(new MemoryStream(source), ZipArchiveMode.Read))
        {
            var part = DocxNoteChartTestPackage.Part(archive, PartName(story));
            var drawing = part.Descendants(Cx + "chart").Should().ContainSingle().Which;
            drawing.Attribute(R + "id")!.Value.Should().Be("rIdShared");
            var run = drawing.Ancestors(W + "r").Single();
            run.Element(W + "rPr")!.Element(W + "rPrChange").Should().NotBeNull();
            run.Ancestors(W + "sdt").Should().ContainSingle();
            var body = DocxNoteChartTestPackage.Part(archive, "word/document.xml");
            body.Descendants(DocxNoteChartTestPackage.C + "chart").Single().Attribute(R + "id")!.Value.Should().Be("rIdShared");
        }

        var document = DocxNoteChartTestPackage.Read(source);
        var selected = AssertMetadata(document, story);
        document.Paragraphs.SelectMany(paragraph => paragraph.Runs).Should().ContainSingle(run => run.Chart != null)
            .Which.Chart!.Title.Should().Be("BODY_CHART", "the identical relationship ID has a different body target");
        document.Preserved.Parts.Should().ContainSingle(part => part.PartName == "/word/charts/note.xml")
            .Which.Bytes.Should().Equal(Entry(source, "word/charts/note.xml"));
        source.Should().Equal(unchangedSource);

        // An unchanged story already has a supported preservation path. Saving it must not
        // adopt a body chart or discard the metadata newly retained by the opaque run reader.
        var before = JsonSerializer.Serialize(selected);
        var saved = DocxNoteChartTestPackage.Save(document);
        JsonSerializer.Serialize(selected).Should().Be(before);
        source.Should().Equal(unchangedSource);
        Entry(saved, "word/charts/note.xml").Should().Equal(Entry(source, "word/charts/note.xml"));
        AssertMetadata(DocxNoteChartTestPackage.Read(saved), story);
        using var rewritten = new ZipArchive(new MemoryStream(saved), ZipArchiveMode.Read);
        DocxNoteChartTestPackage.Part(rewritten, "word/_rels/document.xml.rels").Root!.Elements(Rel + "Relationship")
            .Should().NotContain(item => (string?)item.Attribute("Type") == ChartExRelationship);
    }

    private static Run AssertMetadata(TextDocument document, string story)
    {
        IEnumerable<Paragraph> paragraphs = story switch
        {
            "header" => document.FinalSectionHeadersFooters.Header!.Paragraphs,
            "footer" => document.FinalSectionHeadersFooters.Footer!.Paragraphs,
            _ => document.Comments[47].Content,
        };
        var run = paragraphs.SelectMany(paragraph => paragraph.Runs).Should().ContainSingle(item => item.PreservedDrawing != null).Which;
        run.Chart.Should().BeNull("unsupported ChartEx must retain its opaque representation in these stories");
        run.PreservedDrawing!.References.Should().ContainSingle().Which.PreservedPartName.Should().Be("/word/charts/note.xml");
        run.Formatting.Bold.Should().BeTrue(); run.Formatting.FontSizePt.Should().Be(13);
        run.Formatting.ColorHex.Should().Be("#462A7E"); run.StyleId.Should().Be("ChartCharacter");
        run.Control.Should().NotBeNull(); run.Control!.Kind.Should().Be(ContentControlKind.RichText);
        run.Control.Tag.Should().Be("ChartControl");
        run.FormatRevision.Should().NotBeNull(); run.FormatRevision!.PreviousFormatting.Bold.Should().BeFalse();
        run.FormatRevision.PreviousFormatting.FontSizePt.Should().Be(11);
        run.FormatRevision.Author.Should().Be("Reviewer"); run.FormatRevision.DateXml.Should().Be(DocxNoteChartTestPackage.Stamp);
        run.Revision.Should().Be(RevisionKind.Inserted); run.RevisionAuthor.Should().Be("Reviewer");
        run.RevisionDateXml.Should().Be(DocxNoteChartTestPackage.Stamp);
        return run;
    }

    private static byte[] Author(string story)
    {
        // Reuse only independently authored OPC input, not a writer-generated source oracle.
        var parts = ReadParts(DocxNoteChartTestPackage.Author("footnote", metadata: true));
        var old = XDocument.Load(new MemoryStream(parts["word/footnotes.xml"]));
        var paragraph = new XElement(old.Descendants(W + "footnote").Single().Element(W + "p")!);
        var reference = paragraph.Descendants(DocxNoteChartTestPackage.C + "chart").Single();
        reference.Attributes().Where(attribute => attribute.IsNamespaceDeclaration).Remove();
        reference.Name = Cx + "chart";
        paragraph.Descendants(A + "graphicData").Single().SetAttributeValue("uri", Cx.NamespaceName);
        var root = story switch
        {
            "header" => new XElement(W + "hdr", paragraph),
            "footer" => new XElement(W + "ftr", paragraph),
            _ => new XElement(W + "comments", new XElement(W + "comment", new XAttribute(W + "id", 47),
                new XAttribute(W + "author", string.Empty), new XAttribute(W + "initials", string.Empty), paragraph)),
        };
        parts[PartName(story)] = Bytes(new XDocument(root));
        var local = XDocument.Load(new MemoryStream(parts["word/_rels/footnotes.xml.rels"]));
        local.Root!.Elements().Single().SetAttributeValue("Type", ChartExRelationship);
        parts["word/_rels/" + Path.GetFileName(PartName(story)) + ".rels"] = Bytes(local);
        parts.Remove("word/footnotes.xml"); parts.Remove("word/_rels/footnotes.xml.rels");

        var body = XDocument.Load(new MemoryStream(parts["word/document.xml"]));
        body.Descendants(W + "footnoteReference").Single().Ancestors(W + "p").Single().Remove();
        if (story == "comment")
            body.Root!.Element(W + "body")!.AddFirst(new XElement(W + "p", new XElement(W + "commentRangeStart", new XAttribute(W + "id", 47)),
                new XElement(W + "r", new XElement(W + "t", "COMMENT_OWNER")), new XElement(W + "commentRangeEnd", new XAttribute(W + "id", 47)),
                new XElement(W + "r", new XElement(W + "commentReference", new XAttribute(W + "id", 47)))));
        else
            body.Descendants(W + "sectPr").Single().Add(new XElement(W + (story == "header" ? "headerReference" : "footerReference"),
                new XAttribute(W + "type", "default"), new XAttribute(R + "id", "rIdStory")));
        parts["word/document.xml"] = Bytes(body);
        var bodyRelations = XDocument.Load(new MemoryStream(parts["word/_rels/document.xml.rels"]));
        bodyRelations.Root!.Elements().Single(item => (string?)item.Attribute("Type") == DocxNoteChartTestPackage.OfficeRel + "footnotes").Remove();
        bodyRelations.Root.Add(new XElement(Rel + "Relationship", new XAttribute("Id", "rIdStory"),
            new XAttribute("Type", DocxNoteChartTestPackage.OfficeRel + (story == "comment" ? "comments" : story)),
            new XAttribute("Target", Path.GetFileName(PartName(story)))));
        parts["word/_rels/document.xml.rels"] = Bytes(bodyRelations);
        var types = XDocument.Load(new MemoryStream(parts["[Content_Types].xml"]));
        types.Root!.Elements().Single(item => (string?)item.Attribute("PartName") == "/word/footnotes.xml").Remove();
        types.Root.Add(new XElement(Types + "Override", new XAttribute("PartName", "/" + PartName(story)),
            new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml." + (story == "comment" ? "comments" : story) + "+xml")));
        types.Root.Elements().Single(item => (string?)item.Attribute("PartName") == "/word/charts/note.xml").SetAttributeValue("ContentType", ChartExContentType);
        parts["[Content_Types].xml"] = Bytes(types);
        parts["word/charts/note.xml"] = Bytes(new XDocument(new XElement(Cx + "chartSpace",
            new XElement(Cx + "chartData", new XElement(Cx + "data", new XAttribute("id", 0))),
            new XElement(Cx + "chart", new XElement(Cx + "plotArea", new XElement(Cx + "plotAreaRegion",
                new XElement(Cx + "series", new XAttribute("layoutId", "waterfall"))))))));
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var pair in parts) { using var stream = archive.CreateEntry(pair.Key).Open(); stream.Write(pair.Value); }
        return output.ToArray();
    }
    private static string PartName(string story) => "word/" + (story == "comment" ? "comments.xml" : story + "Opaque.xml");
    private static Dictionary<string, byte[]> ReadParts(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(entry => entry.FullName, entry => { using var input = entry.Open(); using var output = new MemoryStream(); input.CopyTo(output); return output.ToArray(); });
    }
    private static byte[] Entry(byte[] bytes, string name) => ReadParts(bytes)[name];
    private static byte[] Bytes(XDocument document) { using var stream = new MemoryStream(); document.Save(stream); return stream.ToArray(); }
}
