using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class DirectParagraphOutlineRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";

    [Theory]
    [InlineData(null)] [InlineData(0)] [InlineData(8)] [InlineData(9)]
    public void DocxPreservesDirectDefaultStyleAndRevisionValuesWithOneStyleOutlineNode(int? direct)
    {
        var d = new TextDocument { DefaultParagraph = ParagraphFormatting.Default with { OutlineLevel = 9 } };
        d.Styles.Add("Custom", new DocumentStyle { Id = "Custom", Name = "Custom", OutlineLevel = 9,
            Paragraph = ParagraphFormatting.Default with { OutlineLevel = 9 } });
        var source = new Paragraph("source") { StyleId = "Custom", Formatting = ParagraphFormatting.Default with { OutlineLevel = direct },
            ParagraphFormatRevision = new ParagraphFormatRevision(ParagraphFormatting.Default with { OutlineLevel = 0 }, "", null) };
        d.Blocks.Add(source);
        for (var pass = 0; pass < 2; pass++)
        {
            var bytes = SaveDocx(d); var main = Xml(bytes, "word/document.xml");
            var pPr = main.Descendants(W + "p").Single().Element(W + "pPr")!;
            pPr.Elements(W + "outlineLvl").Should().HaveCount(direct.HasValue ? 1 : 0);
            ((string?)pPr.Element(W + "outlineLvl")?.Attribute(W + "val")).Should().Be(direct?.ToString());
            ((string?)pPr.Element(W + "pPrChange")!.Element(W + "pPr")!.Element(W + "outlineLvl")!.Attribute(W + "val")).Should().Be("0");
            var styles = Xml(bytes, "word/styles.xml");
            styles.Root!.Element(W + "docDefaults")!.Element(W + "pPrDefault")!.Element(W + "pPr")!.Element(W + "outlineLvl")!
                .Attribute(W + "val")!.Value.Should().Be("9");
            var style = styles.Descendants(W + "style").Single(e => (string?)e.Attribute(W + "styleId") == "Custom");
            style.Element(W + "pPr")!.Elements(W + "outlineLvl").Should().ContainSingle();
            style.Element(W + "pPr")!.Element(W + "outlineLvl")!.Attribute(W + "val")!.Value.Should().Be("9");
            d = ReadDocx(bytes); var actual = d.Blocks.OfType<Paragraph>().Single();
            actual.Formatting.OutlineLevel.Should().Be(direct); actual.StyleId.Should().Be("Custom");
            actual.ParagraphFormatRevision!.PreviousParagraphFormatting.OutlineLevel.Should().Be(0);
            d.DefaultParagraph.OutlineLevel.Should().Be(9); d.Styles["Custom"].OutlineLevel.Should().Be(9);
            d.Styles["Custom"].Paragraph.OutlineLevel.Should().Be(9);
        }
        source.Formatting.OutlineLevel.Should().Be(direct);
    }

    [Theory]
    [InlineData("docx")] [InlineData("odt")]
    public void ConflictingStyleSpellingsRequireAnExplicitChoiceInsteadOfDuplicatingOrDroppingNativeData(string format)
    {
        var d = new TextDocument(); var style = new DocumentStyle { Id = "Custom", Name = "Custom", OutlineLevel = 1,
            Paragraph = ParagraphFormatting.Default with { OutlineLevel = 3 } }; d.Styles.Add(style.Id, style);
        d.Blocks.Add(new Paragraph("source") { StyleId = style.Id });
        Action save = () => { using var output = new MemoryStream(); if (format == "docx") DocxWriter.Write(d, output); else new OdtFileAdapter().Save(d, output); };
        save.Should().Throw<InvalidOperationException>().WithMessage("*conflicting*outline*");
        style.OutlineLevel.Should().Be(1); style.Paragraph.OutlineLevel.Should().Be(3);
    }

    [Theory]
    [InlineData(4)] [InlineData(9)]
    public void UnstyledOdtHeadingRetainsItsActualLevelInsteadOfClampingToThree(int level)
    {
        var d = ReadOdt(NativeOdt($"<text:h text:outline-level=\"{level}\">heading</text:h>"));
        var p = d.Blocks.OfType<Paragraph>().Single(); p.Formatting.OutlineLevel.Should().Be(level - 1);
        p.StyleId.Should().Be("Heading" + level);
        var output = SaveOdt(d); var h = Xml(output, "content.xml").Descendants(Text + "h").Single();
        h.Attribute(Text + "outline-level")!.Value.Should().Be(level.ToString());
        ReadOdt(output).Blocks.OfType<Paragraph>().Single().Formatting.OutlineLevel.Should().Be(level - 1);
    }

    [Fact]
    public void OdtNodeTransportRetainsOrdinaryParagraphEvenWhenWordIgnoresItsRawBodyOverride()
    {
        var d = ReadOdt(NativeOdt("<text:p text:style-name=\"Heading1\">ordinary native node</text:p>",
            "<style:style style:name=\"Heading1\" style:family=\"paragraph\" style:default-outline-level=\"1\"/>"));
        var p = d.Blocks.OfType<Paragraph>().Single(); p.Formatting.OutlineLevel.Should().Be(9);
        ParagraphOutlineResolver.ResolveLevel(p, d).Should().Be(1, "Word's Heading1 exception is semantic, not permission to discard raw transport data");
        Xml(SaveOdt(d), "content.xml").Descendants(Text + "p").Should().ContainSingle(p => p.Value == "ordinary native node");
    }

    [Fact]
    public void UnsupportedOdtHeadingLevelHasARepresentabilityDiagnosticInsteadOfSilentClamp()
    {
        Action read = () => ReadOdt(NativeOdt("<text:h text:outline-level=\"10\">unsupported heading</text:h>"));
        read.Should().Throw<InvalidDataException>().WithMessage("*outside 1..9*represented*");
    }

    [Fact]
    public void HeaderFooterNotesCommentsAndCellUseTheSharedDocxOutlinePath()
    {
        var d = new TextDocument(); var body = new Paragraph("body");
        body.Runs.Add(Run.FootnoteReference(47)); body.Runs.Add(Run.EndnoteReference(49)); body.Runs.Add(Run.CommentReference(51)); d.Blocks.Add(body);
        d.Header = new HeaderFooter("header"); d.Footer = new HeaderFooter("footer");
        d.Footnotes[47] = new Footnote(47, "footnote"); d.Endnotes[49] = new Endnote(49, "endnote"); d.Comments[51] = new Comment(51, "comment");
        var table = Table.Create(1, 1); d.Blocks.Add(table);
        foreach (var p in Stories(d)) p.Formatting = p.Formatting with { OutlineLevel = 9 };
        var read = ReadDocx(SaveDocx(d));
        foreach (var p in Stories(read)) p.Formatting.OutlineLevel.Should().Be(9);
        body.Formatting.OutlineLevel.Should().BeNull();
    }
    private static IEnumerable<Paragraph> Stories(TextDocument d) => d.Header!.Paragraphs.Concat(d.Footer!.Paragraphs)
        .Concat(d.Footnotes.Values.SelectMany(n => n.Content)).Concat(d.Endnotes.Values.SelectMany(n => n.Content))
        .Concat(d.Comments.Values.SelectMany(n => n.Content)).Concat(d.Blocks.OfType<Table>().SelectMany(t => t.Rows).SelectMany(r => r.Cells).SelectMany(c => c.Paragraphs));
    private static byte[] SaveDocx(TextDocument d) { using var s = new MemoryStream(); DocxWriter.Write(d, s); return s.ToArray(); }
    private static TextDocument ReadDocx(byte[] bytes) { using var s = new MemoryStream(bytes); return DocxReader.Read(s); }
    private static byte[] SaveOdt(TextDocument d) { using var s = new MemoryStream(); new OdtFileAdapter().Save(d, s); return s.ToArray(); }
    private static TextDocument ReadOdt(byte[] bytes) { using var s = new MemoryStream(bytes); return new OdtFileAdapter().Load(s); }
    private static XDocument Xml(byte[] bytes, string name)
    { using var z = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read); using var s = z.GetEntry(name)!.Open(); return XDocument.Load(s); }
    private static byte[] NativeOdt(string body, string common = "")
    {
        using var buffer = new MemoryStream();
        using (var z = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            Put(z, "mimetype", "application/vnd.oasis.opendocument.text");
            const string declarations = "xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" office:version=\"1.3\"";
            Put(z, "content.xml", $"<office:document-content {declarations}><office:automatic-styles/><office:body><office:text>{body}</office:text></office:body></office:document-content>");
            Put(z, "styles.xml", $"<office:document-styles {declarations}><office:styles>{common}</office:styles></office:document-styles>");
            Put(z, "META-INF/manifest.xml", """
                <manifest:manifest xmlns:manifest="urn:oasis:names:tc:opendocument:xmlns:manifest:1.0" manifest:version="1.3">
                  <manifest:file-entry manifest:full-path="/" manifest:media-type="application/vnd.oasis.opendocument.text" manifest:version="1.3"/>
                  <manifest:file-entry manifest:full-path="styles.xml" manifest:media-type="text/xml"/>
                  <manifest:file-entry manifest:full-path="content.xml" manifest:media-type="text/xml"/>
                </manifest:manifest>
                """);
        }
        return buffer.ToArray();
    }
    private static void Put(ZipArchive z, string name, string text)
    { using var s = z.CreateEntry(name, CompressionLevel.NoCompression).Open(); using var w = new StreamWriter(s); w.Write(text); }
}
