using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed partial class OrderedHeaderFooterDocxTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Fact]
    public void OrderedWriter_PreservesTableAndAuthoredStyledRunlessParagraph()
    {
        var table = Table.Create(1, 1);
        table.Rows[0].Cells[0] = new TableCell("cell");
        var empty = new Paragraph { StyleId = "Header" };
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { table, empty });
        var document = new TextDocument { Header = story };
        document.Blocks.Add(new Paragraph("body"));
        using var output = new MemoryStream();

        DocxWriter.Write(document, output);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        using var part = zip.GetEntry("word/header1.xml")!.Open();
        var header = XDocument.Load(part).Root!;
        header.Elements().Select(element => element.Name.LocalName).Should().Equal("tbl", "p");
        header.Elements(W + "p").Single().Element(W + "pPr")!.Element(W + "pStyle")!.Attribute(W + "val")!.Value.Should().Be("Header");
        story.Paragraphs.Should().Equal(table.Rows[0].Cells[0].Paragraphs[0], empty);
    }

    [Fact]
    public void PoisonedOrderedGraph_DoesNotOverwriteItsExistingSourcePath()
    {
        var story = HeaderFooter.FromOrderedBlocks(new Block[] { new Paragraph("header") });
        var document = new TextDocument { Header = story };
        document.Blocks.Add(new Paragraph("body"));
        var directory = Path.Combine(Path.GetTempPath(), "freew-ordered-docx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "source.docx");
            DocxWriter.Write(document, path);
            var original = File.ReadAllBytes(path);
            story.Paragraphs.Clear();

            Action save = () => DocxWriter.Write(document, path);
            save.Should().Throw<HeaderFooterIntegrityException>();
            SHA256.HashData(File.ReadAllBytes(path)).Should().Equal(SHA256.HashData(original));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void PublicReader_RemainsLegacyForGeneratedTableAndTrailingParagraphSource()
    {
        using var input = SourcePackage("<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"1000\"/></w:tblGrid><w:tr><w:tc><w:p><w:r><w:t>cell</w:t></w:r></w:p></w:tc></w:tr></w:tbl><w:p><w:pPr><w:pStyle w:val=\"Header\"/></w:pPr></w:p>");
        var document = DocxReader.Read(input);
        document.Header!.HasOrderedBlocks.Should().BeFalse();
        document.Header.Table.Should().NotBeNull();
        document.Header.Paragraphs.Should().ContainSingle();
    }

    private static string P(string text, string? style = null) => new XElement(W + "p",
        style is null ? null : new XElement(W + "pPr", new XElement(W + "pStyle", new XAttribute(W + "val", style))),
        text.Length == 0 ? null : new XElement(W + "r", new XElement(W + "t", text))).ToString(SaveOptions.DisableFormatting);

    private static string T(string cellContent) => "<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"1000\"/></w:tblGrid><w:tr><w:tc>" + cellContent + "</w:tc></w:tr></w:tbl>";

    private static TextDocument ReadOrdered(Stream input) => DocxReader.Read(input, new DocxReadOptions(true));

    private static TextDocument OrderedRoundTrip(TextDocument document)
    {
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        return ReadOrdered(stream);
    }

    private static MemoryStream SourcePackage(string headerContent,
        IReadOnlyDictionary<string, byte[]>? extraParts = null, string? bodyContent = null, bool strict = false)
    {
        var parts = new Dictionary<string, byte[]>();
        void Add(string name, string xml) => parts[name] = Encoding.UTF8.GetBytes(xml);
        Add("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/><Override PartName=\"/word/header1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml\"/></Types>");
        Add("_rels/.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"doc\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
        Add("word/document.xml", "<w:document xmlns:w=\"" + W + "\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><w:body>" + (bodyContent ?? P("body")) + "<w:sectPr><w:headerReference w:type=\"default\" r:id=\"header\"/></w:sectPr></w:body></w:document>");
        Add("word/_rels/document.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"header\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/header\" Target=\"header1.xml\"/></Relationships>");
        Add("word/header1.xml", "<w:hdr xmlns:w=\"" + W + "\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" + headerContent + "</w:hdr>");
        if (extraParts is not null) foreach (var pair in extraParts) parts[pair.Key] = pair.Value;
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        XNamespace pr = "http://schemas.openxmlformats.org/package/2006/relationships";
        var types = XDocument.Parse(Encoding.UTF8.GetString(parts["[Content_Types].xml"]));
        var relationships = XDocument.Parse(Encoding.UTF8.GetString(parts["word/_rels/document.xml.rels"]));
        foreach (var kind in new[] { "styles", "numbering" })
            if (parts.ContainsKey("word/" + kind + ".xml"))
            {
                types.Root!.Add(new XElement(ct + "Override", new XAttribute("PartName", "/word/" + kind + ".xml"),
                    new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml." + kind + "+xml")));
                relationships.Root!.Add(new XElement(pr + "Relationship", new XAttribute("Id", kind),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/" + kind), new XAttribute("Target", kind + ".xml")));
            }
        parts["[Content_Types].xml"] = Encoding.UTF8.GetBytes(types.ToString());
        parts["word/_rels/document.xml.rels"] = Encoding.UTF8.GetBytes(relationships.ToString());
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var pair in parts)
            {
                var bytes = pair.Value;
                if (strict && (pair.Key.EndsWith(".xml", StringComparison.Ordinal) || pair.Key.EndsWith(".rels", StringComparison.Ordinal)))
                    bytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes)
                        .Replace(W.NamespaceName, "http://purl.oclc.org/ooxml/wordprocessingml/main", StringComparison.Ordinal)
                        .Replace("http://schemas.openxmlformats.org/officeDocument/2006/relationships", "http://purl.oclc.org/ooxml/officeDocument/relationships", StringComparison.Ordinal));
                using var target = zip.CreateEntry(pair.Key, CompressionLevel.NoCompression).Open(); target.Write(bytes);
            }
        stream.Position = 0; return stream;
    }
}
