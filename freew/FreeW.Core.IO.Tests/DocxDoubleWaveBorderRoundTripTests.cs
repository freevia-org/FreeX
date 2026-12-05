using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class DocxDoubleWaveBorderRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Extension = "urn:border-control";
    private const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";

    [Theory]
    [InlineData("top", "doubleWave")]
    [InlineData("left", "doubleWave")]
    [InlineData("bottom", "doubleWave")]
    [InlineData("right", "doubleWave")]
    [InlineData("top", "wave")]
    public void AuthoredCellEdgeTokenSurvivesAnUnrelatedEditAndTwoSaves(string edge, string token)
    {
        var source = Author("cell", edge, token, "body");
        AssertNative(source, "cell", edge, token, "body");
        var document = Read(source);
        AssertCell(document, edge, token);
        Cell(document).Paragraphs[0].Runs.Add(new Run(" EDIT"));
        var before = Snapshot(document, "cell", "body");
        var first = Write(document); Snapshot(document, "cell", "body").Should().Be(before);
        AssertNative(first, "cell", edge, token, "body");
        var reopened = Read(first); AssertCell(reopened, edge, token);
        AssertNative(Write(reopened), "cell", edge, token, "body");
    }

    [Theory]
    [InlineData("top")]
    [InlineData("insideV")]
    public void AuthoredTableEdgeDoubleWaveTokenSurvivesTwoSaves(string edge)
    {
        var source = Author("table", edge, "doubleWave", "body");
        AssertNative(source, "table", edge, "doubleWave", "body");
        var document = Read(source); AssertTable(document, edge);
        Cell(document).Paragraphs[0].Runs.Add(new Run(" EDIT"));
        var before = Snapshot(document, "table", "body");
        var first = Write(document); Snapshot(document, "table", "body").Should().Be(before);
        AssertNative(first, "table", edge, "doubleWave", "body");
        var reopened = Read(first); AssertTable(reopened, edge);
        AssertNative(Write(reopened), "table", edge, "doubleWave", "body");
    }

    [Theory]
    [InlineData("body", "doubleWave")]
    [InlineData("header", "doubleWave")]
    [InlineData("footer", "doubleWave")]
    [InlineData("footnote", "doubleWave")]
    [InlineData("endnote", "doubleWave")]
    [InlineData("body", "futureBorderControl")]
    [InlineData("body", "wave")]
    public void ParagraphRawStyleAndUnmodeledMetadataSurviveAcrossStories(string story, string token)
    {
        var source = Author("paragraph", "bottom", token, story);
        AssertNative(source, "paragraph", "bottom", token, story);
        var document = Read(source); AssertParagraph(document, story, token);
        DecoratedParagraph(document, story).Runs.Add(new Run(" EDIT"));
        var before = Snapshot(document, "paragraph", story);
        var first = Write(document); Snapshot(document, "paragraph", story).Should().Be(before);
        AssertNative(first, "paragraph", "bottom", token, story);
        var reopened = Read(first); AssertParagraph(reopened, story, token);
        AssertNative(Write(reopened), "paragraph", "bottom", token, story);
    }

    private static void AssertCell(TextDocument document, string name, string token)
    {
        var borders = Cell(document).Borders; borders.Should().NotBeNull();
        var edge = name switch { "top" => borders!.Top, "left" => borders!.Left,
            "bottom" => borders!.Bottom, "right" => borders!.Right, _ => null };
        edge.Should().NotBeNull(); BorderLineStyles.ToToken(edge!.Style).Should().Be(token);
        edge.WidthPt.Should().Be(1.5); edge.ColorHex.Should().Be("#2468AC");
    }
    private static void AssertTable(TextDocument document, string name)
    {
        var borders = document.Blocks.OfType<Table>().Single().Borders; borders.Should().NotBeNull();
        var edge = name == "top" ? borders!.Top : borders!.InsideVertical;
        edge.Should().NotBeNull(); BorderLineStyles.ToToken(edge!.Style).Should().Be("doubleWave");
        edge.WidthPt.Should().Be(1.5); edge.ColorToken.Should().Be("2468AC");
    }
    private static void AssertParagraph(TextDocument document, string story, string token)
    {
        var border = DecoratedParagraph(document, story).Formatting.BorderDefinition; border.Should().NotBeNull();
        var edge = border!.Edges.Bottom; edge.Should().NotBeNull(); edge!.StyleToken.Should().Be(token);
        edge.WidthPt.Should().Be(1.5); edge.SpacePt.Should().Be(3); edge.Color!.ColorHex.Should().Be("#2468AC");
        edge.Shadow.Should().BeTrue(); edge.Frame.Should().BeFalse();
        XElement.Parse(edge.SourceXml!).Attribute(Extension + "edge").Should().NotBeNull();
    }
    private static TableCell Cell(TextDocument document) => document.Blocks.OfType<Table>().Single().Rows.Single().Cells.Single();
    private static Paragraph DecoratedParagraph(TextDocument document, string story) => story switch
    {
        "body" => document.Blocks.OfType<Paragraph>().Single(paragraph => paragraph.PlainText.StartsWith("PAYLOAD", StringComparison.Ordinal)),
        "header" => document.Header!.Paragraphs.Single(), "footer" => document.Footer!.Paragraphs.Single(),
        "footnote" => document.Footnotes[47].Content.Single(), "endnote" => document.Endnotes[47].Content.Single(),
        _ => throw new ArgumentOutOfRangeException(nameof(story)),
    };
    private static string Snapshot(TextDocument document, string kind, string story) => kind == "paragraph"
        ? JsonSerializer.Serialize(new { DecoratedParagraph(document, story).Formatting, Text = DecoratedParagraph(document, story).PlainText })
        : JsonSerializer.Serialize(new { Cell = Cell(document).Borders, Table = document.Blocks.OfType<Table>().Single().Borders, Text = Cell(document).Paragraphs[0].PlainText });
    private static void AssertNative(byte[] bytes, string kind, string edgeName, string token, string story)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var input = zip.GetEntry(Part(story))!.Open(); var xml = XDocument.Load(input);
        var borders = xml.Descendants(W + (kind == "cell" ? "tcBorders" : kind == "table" ? "tblBorders" : "pBdr")).Single();
        var edge = borders.Element(W + edgeName); edge.Should().NotBeNull();
        edge!.Attribute(W + "val")!.Value.Should().Be(token); edge.Attribute(W + "sz")!.Value.Should().Be("12");
        edge.Attribute(W + "color")!.Value.Should().Be("2468AC");
        if (kind != "paragraph") return;
        edge.Attribute(W + "space")!.Value.Should().Be("3"); edge.Attribute(W + "shadow")!.Value.Should().Be("1");
        edge.Attribute(W + "frame")!.Value.Should().Be("0"); edge.Attribute(Extension + "edge")!.Value.Should().Be("keep");
        edge.Element(Extension + "edgeNote")!.Value.Should().Be("opaque");
        borders.Attribute(Extension + "container")!.Value.Should().Be("keep");
    }

    private static byte[] Author(string kind, string edgeName, string token, string story)
    {
        var edge = new XElement(W + edgeName, new XAttribute(W + "val", token), new XAttribute(W + "sz", 12), new XAttribute(W + "color", "2468AC"));
        var borders = new XElement(W + (kind == "cell" ? "tcBorders" : kind == "table" ? "tblBorders" : "pBdr"), edge);
        if (kind == "paragraph")
        {
            borders.SetAttributeValue(Extension + "container", "keep");
            edge.Add(new XAttribute(W + "space", 3), new XAttribute(W + "shadow", "1"), new XAttribute(W + "frame", "0"),
                new XAttribute(Extension + "edge", "keep"), new XElement(Extension + "edgeNote", "opaque"));
        }
        var paragraph = Paragraph("PAYLOAD");
        if (kind == "paragraph") paragraph.AddFirst(new XElement(W + "pPr", borders));
        XElement payload = kind == "paragraph" ? paragraph : new XElement(W + "tbl",
            new XElement(W + "tblPr", kind == "table" ? borders : null),
            new XElement(W + "tr", new XElement(W + "tc", new XElement(W + "tcPr", kind == "cell" ? borders : null), paragraph)));
        var body = new XElement(W + "body");
        if (story == "body") body.Add(payload);
        body.Add(Paragraph("BODY_CONTROL"));
        if (story is "footnote" or "endnote") body.Add(new XElement(W + "p", new XElement(W + "r",
            new XElement(W + (story + "Reference"), new XAttribute(W + "id", 47)))));
        if (story is "header" or "footer") body.Add(new XElement(W + "sectPr", new XElement(W + (story + "Reference"),
            new XAttribute(W + "type", "default"), new XAttribute(R + "id", "rIdStory"))));
        var types = new XElement(Types + "Types",
            new XElement(Types + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(Types + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
            new XElement(Types + "Override", new XAttribute("PartName", "/word/document.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")));
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "_rels/.rels", new XElement(Rel + "Relationships", Relationship("rIdDocument", "officeDocument", "word/document.xml")));
            Add(zip, "word/document.xml", new XElement(W + "document", body));
            if (story != "body")
            {
                var plural = story is "footnote" or "endnote" ? story + "s" : story;
                var root = new XElement(W + (story == "header" ? "hdr" : story == "footer" ? "ftr" : plural));
                root.Add(story is "footnote" or "endnote" ? new XElement(W + story, new XAttribute(W + "id", 47), payload) : payload);
                Add(zip, Part(story), root);
                Add(zip, "word/_rels/document.xml.rels", new XElement(Rel + "Relationships", Relationship("rIdStory", plural, Part(story)[5..])));
                types.Add(new XElement(Types + "Override", new XAttribute("PartName", "/" + Part(story)),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml." + plural + "+xml")));
            }
            Add(zip, "[Content_Types].xml", types);
        }
        return output.ToArray();
    }
    private static XElement Paragraph(string text) => new(W + "p", new XElement(W + "r", new XElement(W + "t", text)));
    private static string Part(string story) => story == "body" ? "word/document.xml" : "word/" + (story is "footnote" or "endnote" ? story + "s" : story + "1") + ".xml";
    private static XElement Relationship(string id, string kind, string target) => new(Rel + "Relationship", new XAttribute("Id", id), new XAttribute("Type", OfficeRel + kind), new XAttribute("Target", target));
    private static void Add(ZipArchive zip, string name, XElement root) { using var stream = zip.CreateEntry(name).Open(); new XDocument(root).Save(stream); }
    private static TextDocument Read(byte[] bytes) { using var input = new MemoryStream(bytes); return DocxReader.Read(input); }
    private static byte[] Write(TextDocument document) { using var output = new MemoryStream(); DocxWriter.Write(document, output); return output.ToArray(); }
}
