using System.IO;
using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class AltChunkParagraphDecorationCopyTests
{
    private static readonly XNamespace W = Ooxml.W;
    private static readonly XNamespace Extension = "urn:freew:test:paragraph-decoration";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TableStyleCatalogCopyKeepsInheritedNativeSourcesAndExplicitOffEdges(bool clear)
    {
        var inherited = Inherited();
        var direct = new ParagraphFormatting
        {
            Shading = clear ? ParagraphShading.Nil with { SourceXml = Source("shd", "nil-shading") } : null,
            BorderDefinition = clear
                ? ParagraphBorder.Cleared with { SourceXml = Source("pBdr", "nil-border") }
                : ParagraphBorder.FromNative(new(Top: ParagraphBorderStroke.Nil,
                    Bottom: new() { StyleToken = "dotted", WidthPt = 1.25, SpacePt = 4,
                        Color = WordParagraphColor.FromTheme(new("accent2", "0A0B0C", "33")), SourceXml = Source("bottom", "direct-bottom") }),
                    Source("pBdr", "direct-border")),
        };
        var nested = Nested(inherited, direct);

        var imported = Materialize(nested);
        var raw = imported.Styles["childTable"].Paragraph;
        imported.Blocks.OfType<Table>().Single().TableStyleId.Should().Be("childTable");
        imported.Styles["childTable"].Type.Should().Be(StyleType.Table);
        if (clear)
        {
            raw.Shading!.IsNil.Should().BeTrue(); raw.Shading.Background.Should().BeNull(); raw.Shading.Foreground.Should().BeNull();
            raw.Border.Should().BeNull();
            raw.BorderDefinition!.Edges.Values.Should().HaveCount(6).And.OnlyContain(edge => edge.StyleToken == "nil");
            Payload(raw.Shading.SourceXml).Should().Be("nil-shading");
            Payload(raw.BorderDefinition.SourceXml).Should().Be("nil-border");
        }
        else
        {
            AssertInheritedShading(raw.Shading!);
            raw.BorderDefinition!.Edges.Top!.StyleToken.Should().Be("nil");
            raw.BorderDefinition.Edges.Left!.Color!.Theme.Should().Be(inherited.BorderDefinition!.Edges.Left!.Color!.Theme);
            Payload(raw.BorderDefinition.Edges.Left.SourceXml).Should().Be("inherited-left");
            raw.BorderDefinition.Edges.Bottom!.Color!.Theme.Should().Be(direct.BorderDefinition!.Edges.Bottom!.Color!.Theme);
            raw.BorderDefinition.Edges.Bottom.WidthPt.Should().Be(1.25); raw.BorderDefinition.Edges.Bottom.SpacePt.Should().Be(4);
            Payload(raw.BorderDefinition.Edges.Bottom.SourceXml).Should().Be("direct-bottom");
            Payload(raw.BorderDefinition.SourceXml).Should().Be("direct-border");
        }
        // The imported non-paragraph catalog legitimately flattens its paragraph context, while the
        // source values and ordinary paragraph-style ancestry remain untouched by that copy.
        nested.Styles["baseTable"].Paragraph.Should().BeSameAs(inherited);
        nested.Styles["childTable"].Paragraph.Should().BeSameAs(direct);
        inherited.Shading!.Background!.Theme.Should().NotBeNull();
        raw.BorderDefinition.Should().NotBeNull();
    }

    [Fact]
    public void ADirectTableStyleShadingKeepsBothColorAuthoritiesAndOpaquePatternInsteadOfCachedRgb()
    {
        var inherited = Inherited();
        var directShading = new ParagraphShading
        {
            PatternToken = "pct20", Foreground = WordParagraphColor.FromTheme(new("accent4", "040506", "77")),
            Background = WordParagraphColor.FromTheme(new("accent5", "010203", ShadeHex: "22")),
            SourceXml = Source("shd", "direct-shading"),
        };
        var direct = new ParagraphFormatting { Shading = directShading };
        var nested = Nested(inherited, direct);

        var raw = Materialize(nested).Styles["childTable"].Paragraph;

        raw.Shading!.PatternToken.Should().Be("pct20");
        raw.Shading.Foreground!.Theme.Should().Be(directShading.Foreground!.Theme);
        raw.Shading.Background!.Theme.Should().Be(directShading.Background!.Theme);
        raw.Shading.Foreground.LiteralToken.Should().BeNull(); raw.Shading.Background.LiteralToken.Should().BeNull();
        Payload(raw.Shading.SourceXml).Should().Be("direct-shading");
        raw.BorderDefinition!.Edges.Left!.Color!.Theme.Should().Be(inherited.BorderDefinition!.Edges.Left!.Color!.Theme);
        direct.Shading.Should().BeSameAs(directShading);
    }

    private static void AssertInheritedShading(ParagraphShading shading)
    {
        shading.PatternToken.Should().Be("pct20");
        shading.Background!.Theme.Should().Be(new WordThemeColor("accent1", "010203", "99", "BF"));
        shading.Foreground!.Theme.Should().Be(new WordThemeColor("accent2", "040506", "66"));
        shading.Background.LiteralToken.Should().BeNull(); shading.Foreground.LiteralToken.Should().BeNull();
        Payload(shading.SourceXml).Should().Be("inherited-shading");
    }

    private static ParagraphFormatting Inherited() => new()
    {
        Shading = new() { PatternToken = "pct20",
            Background = WordParagraphColor.FromTheme(new("accent1", "010203", "99", "BF")),
            Foreground = WordParagraphColor.FromTheme(new("accent2", "040506", "66")), SourceXml = Source("shd", "inherited-shading") },
        BorderDefinition = ParagraphBorder.FromNative(new(
            Top: new() { StyleToken = "single", WidthPt = 1, Color = WordParagraphColor.Literal("112233") },
            Left: new() { StyleToken = "double", WidthPt = 2, SpacePt = 3,
                Color = WordParagraphColor.FromTheme(new("accent3", "070809", ShadeHex: "22")), SourceXml = Source("left", "inherited-left") })),
    };
    private static TextDocument Nested(ParagraphFormatting inherited, ParagraphFormatting direct)
    {
        var document = new TextDocument();
        document.Styles["baseTable"] = new DocumentStyle { Id = "baseTable", Name = "Base table", Type = StyleType.Table, Paragraph = inherited };
        document.Styles["childTable"] = new DocumentStyle { Id = "childTable", Name = "Child table", Type = StyleType.Table, BasedOnStyleId = "baseTable", Paragraph = direct };
        var table = new Table { TableStyleId = "childTable" }; var row = new TableRow(); var cell = new TableCell();
        cell.Paragraphs.Add(new Paragraph("TABLE_CONTENT")); row.Cells.Add(cell); table.Rows.Add(row); document.Blocks.Add(table);
        return document;
    }
    private static string Source(string localName, string payload) => new XElement(W + localName,
        new XAttribute(Extension + "keep", payload)).ToString(SaveOptions.DisableFormatting);
    private static string? Payload(string? xml) => xml is null ? null : (string?)XElement.Parse(xml).Attribute(Extension + "keep");
    private static byte[] Write(TextDocument document)
    { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static XDocument Xml(ZipArchive zip, string name)
    { using var input = zip.GetEntry(name)!.Open(); return XDocument.Load(input); }
    private static void ReplaceXml(ZipArchive zip, string name, XDocument xml)
    { zip.GetEntry(name)!.Delete(); using var output = zip.CreateEntry(name).Open(); xml.Save(output); }
    private static TextDocument Materialize(TextDocument nested)
    {
        var host = new TextDocument(); host.Blocks.Add(new Paragraph("HOST"));
        using var stream = new MemoryStream(); stream.Write(Write(host)); stream.Position = 0;
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var document = Xml(zip, "word/document.xml"); var body = document.Root!.Element(W + "body")!;
            var chunk = new XElement(W + "altChunk", new XAttribute(r + "id", "rIdDecorationChunk"));
            if (body.Element(W + "sectPr") is { } section) section.AddBeforeSelf(chunk); else body.Add(chunk);
            ReplaceXml(zip, "word/document.xml", document);
            var relationships = Xml(zip, "word/_rels/document.xml.rels");
            relationships.Root!.Add(new XElement(rel + "Relationship", new XAttribute("Id", "rIdDecorationChunk"),
                new XAttribute("Type", Ooxml.AltChunkRelType), new XAttribute("Target", "decoration.docx")));
            ReplaceXml(zip, "word/_rels/document.xml.rels", relationships);
            var types = Xml(zip, "[Content_Types].xml");
            types.Root!.Add(new XElement(ct + "Override", new XAttribute("PartName", "/word/decoration.docx"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml")));
            ReplaceXml(zip, "[Content_Types].xml", types);
            using var payload = zip.CreateEntry("word/decoration.docx").Open(); payload.Write(Write(nested));
        }
        stream.Position = 0; return DocxReader.Read(stream);
    }
}
