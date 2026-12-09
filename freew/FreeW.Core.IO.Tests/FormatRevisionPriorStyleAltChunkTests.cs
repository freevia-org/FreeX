using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class FormatRevisionPriorStyleAltChunkTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace OfficeR = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";

    [Fact]
    public void NestedDocxRemapsBothCurrentAndPriorOnlyCharacterStyleCollisions()
    {
        var host = Document("HOST", "Host"); var nested = Document("NESTED", "Nested");
        nested.Paragraphs.Single().Runs.Single().FormatRevision = new(RunFormatting.Default with { Italic = true },
            "Reviewer", "2026-01-02T03:04:05Z") { PreviousStyleId = "PriorStyle" };
        var nestedBytes = Write(nested);
        using (var zip = new ZipArchive(new MemoryStream(nestedBytes), ZipArchiveMode.Read))
        {
            var properties = Xml(zip, "word/document.xml").Descendants(W + "r").Single().Element(W + "rPr")!;
            ((string?)properties.Element(W + "rStyle")?.Attribute(W + "val")).Should().Be("CurrentStyle");
            ((string?)properties.Element(W + "rPrChange")!.Element(W + "rPr")!.Element(W + "rStyle")?.Attribute(W + "val"))
                .Should().Be("PriorStyle");
        }
        using var buffer = new MemoryStream(); buffer.Write(Write(host)); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            var xml = Xml(zip, "word/document.xml"); var body = xml.Root!.Element(W + "body")!;
            var chunk = new XElement(W + "altChunk", new XAttribute(OfficeR + "id", "rIdPriorStyleChunk"));
            if (body.Element(W + "sectPr") is { } section) section.AddBeforeSelf(chunk); else body.Add(chunk);
            Replace(zip, "word/document.xml", xml);
            var rels = Xml(zip, "word/_rels/document.xml.rels");
            rels.Root!.Add(new XElement(R + "Relationship", new XAttribute("Id", "rIdPriorStyleChunk"),
                new XAttribute("Type", Ooxml.AltChunkRelType), new XAttribute("Target", "nested.docx")));
            Replace(zip, "word/_rels/document.xml.rels", rels);
            var types = Xml(zip, "[Content_Types].xml");
            types.Root!.Add(new XElement(Ct + "Override", new XAttribute("PartName", "/word/nested.docx"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")));
            Replace(zip, "[Content_Types].xml", types);
            using var stream = zip.CreateEntry("word/nested.docx").Open(); stream.Write(nestedBytes);
        }
        buffer.Position = 0; var imported = DocxReader.Read(buffer);
        imported.Blocks.Should().NotContain(block => block is AltChunkBlock);
        var target = imported.Paragraphs.Single(paragraph => paragraph.PlainText == "NESTED").Runs.Single();
        var currentId = target.StyleId; var priorId = target.FormatRevision!.PreviousStyleId;
        currentId.Should().NotBeNull(); priorId.Should().NotBeNull();
        currentId.Should().NotBe("CurrentStyle"); priorId.Should().NotBe("PriorStyle"); currentId.Should().NotBe(priorId);
        imported.Styles[currentId!].Name.Should().Be("Nested Current"); imported.Styles[priorId!].Name.Should().Be("Nested Prior");
        imported.Styles["CurrentStyle"].Name.Should().Be("Host Current"); imported.Styles["PriorStyle"].Name.Should().Be("Host Prior");
        imported.Paragraphs.Single(paragraph => paragraph.PlainText == "HOST").Runs.Single().StyleId.Should().Be("CurrentStyle");
        TrackChanges.RejectAll(imported); target.StyleId.Should().Be(priorId); target.Formatting.Italic.Should().BeTrue();
        nested.Paragraphs.Single().Runs.Single().FormatRevision!.PreviousStyleId.Should().Be("PriorStyle");
    }

    private static TextDocument Document(string text, string label)
    {
        var document = new TextDocument(); document.Properties.Clear();
        document.Styles["CurrentStyle"] = new DocumentStyle { Id = "CurrentStyle", Name = label + " Current", Type = StyleType.Character };
        document.Styles["PriorStyle"] = new DocumentStyle { Id = "PriorStyle", Name = label + " Prior", Type = StyleType.Character };
        document.Blocks.Add(new Paragraph { Runs = { new Run(text) { StyleId = "CurrentStyle" } } }); return document;
    }
    private static byte[] Write(TextDocument document)
    { using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); return bytes.ToArray(); }
    private static XDocument Xml(ZipArchive zip, string name)
    { using var stream = zip.GetEntry(name)!.Open(); return XDocument.Load(stream); }
    private static void Replace(ZipArchive zip, string name, XDocument xml)
    { zip.GetEntry(name)!.Delete(); using var stream = zip.CreateEntry(name).Open(); xml.Save(stream); }
}
