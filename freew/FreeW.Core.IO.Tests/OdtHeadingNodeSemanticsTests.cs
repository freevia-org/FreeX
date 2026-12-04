using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

/// <summary>Node heading semantics belong to each paragraph, independently of its common style identity.</summary>
public sealed class OdtHeadingNodeSemanticsTests
{
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Custom = "CustomHeading";
    private static readonly string[] Markers = ["BODY_P", "HEADING_TWO", "HEADING_FOUR"];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadAndSave_PreservesMixedNodeKindsAndExplicitLevelsOnOneCommonStyle(bool copyFirst)
    {
        var source = LoadOdt(NativeOdt()); AssertNamedIdentity(source);
        var before = Snapshot(source); var output = copyFirst ? Copy(source) : source;
        AssertNamedIdentity(output);
        AssertNativeOdt(SaveOdt(output));
        Snapshot(source).Should().Be(before, "serializing/copying one node must not rewrite the shared style or another node");
    }

    [Fact]
    public void OdtThroughDocx_PreservesPerNodeOutlineOverridesAndNamedStyleRatherThanRenamingHeadings()
    {
        var source = LoadOdt(NativeOdt()); AssertNamedIdentity(source); var before = Snapshot(source);
        var bytes = SaveDocx(Copy(source));
        AssertDocxOverrides(bytes);
        var read = LoadDocx(bytes); AssertNamedIdentity(read);
        AssertNativeOdt(SaveOdt(read));
        Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void ReadNativeDocxOutlineOverrides_CopyAndExportOdtRetainsMixedHeadingNodes()
    {
        // Construct a genuine DOCX package through the writer, then author only standard direct
        // w:outlineLvl values. This fixture does not depend on a new model property compiling first.
        var document = new TextDocument();
        document.Styles.Add(Custom, new DocumentStyle { Id = Custom, Name = "Custom heading", OutlineLevel = 1 });
        foreach (var marker in Markers) document.Blocks.Add(new Paragraph(marker) { StyleId = Custom });
        var bytes = WithDocxOverrides(SaveDocx(document)); AssertDocxOverrides(bytes);
        var read = LoadDocx(bytes); AssertNamedIdentity(read); var before = Snapshot(read);
        AssertNativeOdt(SaveOdt(Copy(read)));
        Snapshot(read).Should().Be(before);
    }

    private static void AssertNamedIdentity(TextDocument document)
    {
        var paragraphs = document.Blocks.OfType<Paragraph>().ToArray();
        paragraphs.Select(p => p.PlainText).Should().Equal(Markers);
        paragraphs.Select(p => p.StyleId).Should().OnlyContain(id => id == Custom);
        document.Styles.Should().ContainKey(Custom);
        document.Styles[Custom].Name.Should().Be("Custom heading");
        document.Styles[Custom].OutlineLevel.Should().Be(1,
            "the common default heading hint is not changed to match either individual heading or body node");
    }

    private static void AssertNativeOdt(byte[] bytes)
    {
        var styles = Xml(bytes, "styles.xml");
        var named = styles.Descendants(Style + "style").Single(s => (string?)s.Attribute(Style + "name") == Custom);
        ((string?)named.Attribute(Style + "default-outline-level")).Should().Be("2");
        var content = Xml(bytes, "content.xml"); var body = content.Root!.Element(Office + "body")!.Element(Office + "text")!;
        foreach (var (marker, level) in new[] { ("BODY_P", 0), ("HEADING_TWO", 2), ("HEADING_FOUR", 4) })
        {
            var node = body.Elements().Single(e => e.Value == marker);
            node.Name.Should().Be(level == 0 ? Text + "p" : Text + "h", "node kind must survive independently of the shared style ID");
            ((string?)node.Attribute(Text + "outline-level")).Should().Be(level == 0 ? null : level.ToString());
            var name = (string?)node.Attribute(Text + "style-name");
            if (name != Custom)
            {
                var automatic = content.Root!.Element(Office + "automatic-styles")!.Elements(Style + "style")
                    .Single(s => (string?)s.Attribute(Style + "name") == name);
                ((string?)automatic.Attribute(Style + "parent-style-name")).Should().Be(Custom);
            }
        }
        AssertNamedIdentity(LoadOdt(bytes));
    }

    private static void AssertDocxOverrides(byte[] bytes)
    {
        var document = Xml(bytes, "word/document.xml");
        foreach (var (marker, level) in new[] { ("BODY_P", "9"), ("HEADING_TWO", "1"), ("HEADING_FOUR", "3") })
        {
            var p = document.Descendants(W + "p").Single(p => string.Concat(p.Descendants(W + "t").Select(t => t.Value)) == marker);
            ((string?)p.Element(W + "pPr")?.Element(W + "pStyle")?.Attribute(W + "val")).Should().Be(Custom);
            ((string?)p.Element(W + "pPr")?.Element(W + "outlineLvl")?.Attribute(W + "val")).Should().Be(level,
                "9 explicitly keeps the ordinary paragraph body text despite its named style, while headings retain their own levels");
        }
        var styles = Xml(bytes, "word/styles.xml");
        var named = styles.Descendants(W + "style").Single(s => (string?)s.Attribute(W + "styleId") == Custom);
        ((string?)named.Element(W + "pPr")?.Element(W + "outlineLvl")?.Attribute(W + "val")).Should().Be("1");
    }

    private static TextDocument Copy(TextDocument source)
    {
        var copy = new TextDocument { DefaultParagraph = source.DefaultParagraph, DefaultRun = source.DefaultRun };
        foreach (var (id, style) in source.Styles) copy.Styles[id] = new DocumentStyle(style);
        copy.Blocks.AddRange(DocumentModelCloner.CloneBlocks(source, RevisionClonePolicy.Preserve));
        return copy;
    }
    private static byte[] WithDocxOverrides(byte[] source)
    {
        using var buffer = new MemoryStream(); buffer.Write(source); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/document.xml")!; XDocument xml;
            using (var stream = entry.Open()) xml = XDocument.Load(stream);
            foreach (var (marker, level) in new[] { ("BODY_P", "9"), ("HEADING_TWO", "1"), ("HEADING_FOUR", "3") })
            {
                var p = xml.Descendants(W + "p").Single(p => string.Concat(p.Descendants(W + "t").Select(t => t.Value)) == marker);
                var pPr = p.Element(W + "pPr");
                if (pPr is null) { pPr = new XElement(W + "pPr"); p.AddFirst(pPr); }
                pPr.Elements(W + "outlineLvl").Remove();
                pPr.Add(new XElement(W + "outlineLvl", new XAttribute(W + "val", level)));
            }
            entry.Delete(); using var output = zip.CreateEntry("word/document.xml").Open(); xml.Save(output);
        }
        return buffer.ToArray();
    }
    private static byte[] SaveOdt(TextDocument document)
    { using var stream = new MemoryStream(); new OdtFileAdapter().Save(document, stream); return stream.ToArray(); }
    private static TextDocument LoadOdt(byte[] bytes)
    { using var stream = new MemoryStream(bytes); return new OdtFileAdapter().Load(stream); }
    private static byte[] SaveDocx(TextDocument document)
    { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static TextDocument LoadDocx(byte[] bytes)
    { using var stream = new MemoryStream(bytes); return DocxReader.Read(stream); }
    private static XDocument Xml(byte[] bytes, string part)
    { using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read); using var stream = zip.GetEntry(part)!.Open(); return XDocument.Load(stream); }
    private static string Snapshot(TextDocument d) => JsonSerializer.Serialize(new
        { Blocks = d.Blocks.Cast<object>().ToArray(), d.DefaultRun, d.DefaultParagraph, d.Styles });

    private static byte[] NativeOdt()
    {
        const string styles = """
            <office:document-styles xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
              xmlns:style="urn:oasis:names:tc:opendocument:xmlns:style:1.0" office:version="1.3">
              <office:styles><style:style style:name="CustomHeading" style:display-name="Custom heading"
                style:family="paragraph" style:default-outline-level="2"/></office:styles>
            </office:document-styles>
            """;
        const string content = """
            <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
              xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" office:version="1.3">
              <office:automatic-styles/><office:body><office:text>
                <text:p text:style-name="CustomHeading">BODY_P</text:p>
                <text:h text:style-name="CustomHeading" text:outline-level="2">HEADING_TWO</text:h>
                <text:h text:style-name="CustomHeading" text:outline-level="4">HEADING_FOUR</text:h>
              </office:text></office:body>
            </office:document-content>
            """;
        const string manifest = """
            <manifest:manifest xmlns:manifest="urn:oasis:names:tc:opendocument:xmlns:manifest:1.0" manifest:version="1.3">
              <manifest:file-entry manifest:full-path="/" manifest:media-type="application/vnd.oasis.opendocument.text" manifest:version="1.3"/>
              <manifest:file-entry manifest:full-path="styles.xml" manifest:media-type="text/xml"/>
              <manifest:file-entry manifest:full-path="content.xml" manifest:media-type="text/xml"/>
            </manifest:manifest>
            """;
        using var result = new MemoryStream();
        using (var zip = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true))
        {
            Put(zip, "mimetype", "application/vnd.oasis.opendocument.text");
            Put(zip, "styles.xml", styles); Put(zip, "content.xml", content); Put(zip, "META-INF/manifest.xml", manifest);
        }
        return result.ToArray();
    }
    private static void Put(ZipArchive zip, string name, string content)
    { using var stream = zip.CreateEntry(name, CompressionLevel.NoCompression).Open(); using var writer = new StreamWriter(stream, new UTF8Encoding(false)); writer.Write(content); }
}
