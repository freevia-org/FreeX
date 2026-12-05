using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class DocxRefusedVmlNoteTextFallbackTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace V = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=");

    [Theory]
    [InlineData(false, "absolute")]
    [InlineData(true, "absolute")]
    [InlineData(false, "image")]
    [InlineData(true, "image")]
    [InlineData(false, "zeroExtent")]
    [InlineData(true, "zeroExtent")]
    [InlineData(false, "wordArt")]
    [InlineData(true, "wordArt")]
    public void VmlContentNotAdmittedAsATextboxKeepsItsNoteTextFallbackThroughSave(bool endnote, string kind)
    {
        var source = Author(endnote, kind); var original = source.ToArray();
        using (var zip = new ZipArchive(new MemoryStream(source), ZipArchiveMode.Read))
        {
            var note = Part(zip, NotePart(endnote));
            note.Descendants(V + "textbox").Should().ContainSingle();
            note.Descendants(W + "txbxContent").Single().Descendants(W + "t").Single().Value.Should().Be("INNER_NOTE_TEXT");
        }
        using var input = new MemoryStream(source);
        var document = DocxReader.Read(input);
        AssertTextFallback(document, endnote);
        var roots = endnote ? document.Endnotes[47].Content : document.Footnotes[47].Content;
        roots.SelectMany(paragraph => paragraph.Runs).Should().NotContain(run => run.Shape != null,
            "these four source forms do not produce a modeled textbox in the existing VML decoder");
        if (kind == "image") roots.SelectMany(paragraph => paragraph.Runs).Should().Contain(run => run.Image != null);
        if (kind == "wordArt") roots.SelectMany(paragraph => paragraph.Runs).Should().Contain(run => run.WordArt != null);
        var before = Snapshot(document);
        using var saved = new MemoryStream(); DocxWriter.Write(document, saved);
        Snapshot(document).Should().Be(before); source.Should().Equal(original);
        saved.Position = 0; var reopened = DocxReader.Read(saved);
        AssertTextFallback(reopened, endnote);
    }

    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(document,
        new JsonSerializerOptions { Converters = { new XmlSnapshotConverter() } });

    // Preserved document defaults contain XElement parent/sibling links. Snapshot the
    // complete XML value, rather than asking JSON to traverse its cyclic DOM navigation.
    private sealed class XmlSnapshotConverter : System.Text.Json.Serialization.JsonConverter<XElement>
    {
        public override XElement Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, XElement value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString(SaveOptions.DisableFormatting));
    }

    private static void AssertTextFallback(TextDocument document, bool endnote)
    {
        var paragraphs = endnote ? document.Endnotes[47].Content : document.Footnotes[47].Content;
        var text = paragraphs.Select(paragraph => paragraph.PlainText).ToArray();
        text.Should().ContainSingle(value => value == "INNER_NOTE_TEXT",
            "an unmodeled textbox must not make its previously retained literal text disappear");
        text.Should().ContainSingle(value => value == "AFTER_NOTE_TEXT");
        Array.IndexOf(text, "INNER_NOTE_TEXT").Should().BeLessThan(Array.IndexOf(text, "AFTER_NOTE_TEXT"));
        // The real note-reference run contributes its display token to PlainText. Assert
        // the two authored body runs and ownership instead of treating that token as lost text.
        var body = document.Blocks.OfType<Paragraph>().Single();
        body.Runs.Should().HaveCount(2);
        body.Runs[0].Text.Should().Be("BODY_OWNER");
        if (endnote) body.Runs[1].EndnoteId.Should().Be(47);
        else body.Runs[1].FootnoteId.Should().Be(47);
    }

    private static byte[] Author(bool endnote, string kind)
    {
        var shape = new XElement(V + "shape", new XAttribute("id", "NoteBox"),
            new XAttribute("style", kind switch
            {
                "absolute" => "position:absolute;width:150pt;height:90pt",
                "zeroExtent" => "width:0pt;height:90pt",
                _ => "width:150pt;height:90pt",
            }));
        if (kind == "image") shape.Add(new XElement(V + "imagedata", new XAttribute(R + "id", "rIdImage")));
        if (kind == "wordArt") shape.Add(new XElement(V + "textpath", new XAttribute("string", "ART_LABEL"),
            new XAttribute("style", "font-family:Calibri")));
        shape.Add(new XElement(V + "textbox", new XElement(W + "txbxContent", Paragraph("INNER_NOTE_TEXT"))));
        var noteName = endnote ? "endnote" : "footnote";
        var contentTypes = new XElement(Types + "Types",
            new XElement(Types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(Types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
            new XElement(Types + "Override", new XAttribute("PartName", "/word/document.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")),
            new XElement(Types + "Override", new XAttribute("PartName", "/" + NotePart(endnote)), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml." + noteName + "s+xml")));
        if (kind == "image") contentTypes.Add(new XElement(Types + "Default", new XAttribute("Extension", "png"), new XAttribute("ContentType", "image/png")));
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", contentTypes);
            Add(zip, "_rels/.rels", new XElement(Rel + "Relationships", Relationship("rIdDocument", "officeDocument", "word/document.xml")));
            Add(zip, "word/document.xml", new XElement(W + "document", new XElement(W + "body",
                new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "BODY_OWNER")),
                    new XElement(W + "r", new XElement(W + (noteName + "Reference"), new XAttribute(W + "id", 47)))))));
            Add(zip, "word/_rels/document.xml.rels", new XElement(Rel + "Relationships", Relationship("rIdNote", noteName + "s", noteName + "s.xml")));
            Add(zip, NotePart(endnote), new XElement(W + (noteName + "s"), new XElement(W + noteName, new XAttribute(W + "id", 47),
                new XElement(W + "p", new XElement(W + "r", new XElement(W + "pict", shape))), Paragraph("AFTER_NOTE_TEXT"))));
            if (kind == "image")
            {
                Add(zip, "word/_rels/" + noteName + "s.xml.rels", new XElement(Rel + "Relationships", Relationship("rIdImage", "image", "media/shape.png")));
                using var image = zip.CreateEntry("word/media/shape.png").Open(); image.Write(Png);
            }
        }
        return output.ToArray();
    }

    private static XElement Paragraph(string text) => new(W + "p", new XElement(W + "r", new XElement(W + "t", text)));
    private static string NotePart(bool endnote) => "word/" + (endnote ? "endnotes" : "footnotes") + ".xml";
    private static XElement Relationship(string id, string kind, string target) => new(Rel + "Relationship",
        new XAttribute("Id", id), new XAttribute("Type", OfficeRel + kind), new XAttribute("Target", target));
    private static XDocument Part(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name); entry.Should().NotBeNull();
        using var input = entry!.Open(); return XDocument.Load(input);
    }
    private static void Add(ZipArchive zip, string name, XElement root)
    {
        using var stream = zip.CreateEntry(name).Open(); new XDocument(root).Save(stream);
    }
}
