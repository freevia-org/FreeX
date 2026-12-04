using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

/// <summary>
/// ODF 1.3, sections 16.2, 16.4 and 19.510: common named styles, family defaults and
/// automatic direct overlays are separate origins. These contracts do not invent an ODF
/// equivalent for OOXML's w:style/@w:default (DocumentStyle.IsDefault), nor assert that
/// a style-less Word paragraph can recover that implicit named-style choice without a mapping policy.
/// </summary>
public sealed class OdtParagraphStyleOriginTests
{
    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    private const string Normal = "FlowNormal";
    private const string Base = "FlowBase";
    private const string Leaf = "FlowLeaf";

    [Fact]
    public void Save_UsesStandardCommonStyleGraphAndSeparateFamilyDefaultRatherThanFlattenedCopies()
    {
        var source = Source(); var before = Snapshot(source);
        var bytes = Save(source);
        var styles = Xml(bytes, "styles.xml"); var content = Xml(bytes, "content.xml");
        var common = styles.Root!.Element(Office + "styles")!;
        var defaults = common.Elements(Style + "default-style")
            .Single(s => (string?)s.Attribute(Style + "family") == "paragraph");
        var defaultPPr = defaults.Element(Style + "paragraph-properties")!;
        ((string?)defaultPPr.Attribute(Fo + "break-before")).Should().Be("page");
        defaultPPr.Attribute(Fo + "keep-with-next").Should().BeNull();
        defaultPPr.Attribute(Fo + "keep-together").Should().BeNull();
        var normal = Named(common, Normal); var parent = Named(common, Base); var leaf = Named(common, Leaf);
        ((string?)normal.Attribute(Style + "display-name")).Should().Be("Flow normal");
        ((string?)parent.Attribute(Style + "display-name")).Should().Be("Flow base");
        ((string?)leaf.Attribute(Style + "display-name")).Should().Be("Flow leaf α");
        ((string?)parent.Attribute(Style + "parent-style-name")).Should().Be(Normal);
        ((string?)leaf.Attribute(Style + "parent-style-name")).Should().Be(Base);
        ((string?)normal.Element(Style + "paragraph-properties")!.Attribute(Fo + "keep-with-next")).Should().Be("always");
        ((string?)parent.Element(Style + "paragraph-properties")!.Attribute(Fo + "keep-together")).Should().Be("always");
        AssertNoFlowAttributes(leaf.Element(Style + "paragraph-properties"));
        ((string?)parent.Element(Style + "text-properties")!.Attribute(Fo + "font-style")).Should().Be("italic");
        foreach (var marker in new[] { "BODY_INHERITED", "NESTED_INHERITED" })
        {
            var paragraph = content.Descendants(Text + "p").Single(p => p.Value.Contains(marker, StringComparison.Ordinal));
            var name = (string?)paragraph.Attribute(Text + "style-name");
            // Directly referring to the common style is valid; an automatic overlay is also valid,
            // provided it only carries raw local properties and remains linked to that common style.
            if (name != Leaf)
            {
                var overlay = content.Root!.Element(Office + "automatic-styles")!.Elements(Style + "style")
                    .Single(s => (string?)s.Attribute(Style + "name") == name);
                ((string?)overlay.Attribute(Style + "parent-style-name")).Should().Be(Leaf);
                AssertNoFlowAttributes(overlay.Element(Style + "paragraph-properties"));
            }
        }
        Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void RoundTrip_PreservesNamedIdsNamesParentsAndRawDefaultsWithoutMutatingSource()
    {
        var source = Source(); var before = Snapshot(source);
        var read = Load(Save(source));
        AssertGraph(read);
        AssertRawOrigins(read);
        Snapshot(source).Should().Be(before);
        var again = Load(Save(read));
        AssertGraph(again); AssertRawOrigins(again);
    }

    [Theory]
    [InlineData("pageBreakBefore")]
    [InlineData("keepNext")]
    [InlineData("keepLines")]
    public void RoundTrip_InheritedBodyAndNestedParagraphsFollowImportedOriginEdits(string field)
    {
        var source = Source(); var before = Snapshot(source);
        foreach (var paragraph in Targets(source))
        {
            IsSet(paragraph.Formatting, field).Should().BeFalse();
            Value(ParagraphStyleCascade.Resolve(source, paragraph), field).Should().BeTrue();
        }
        var read = Load(Save(source)); AssertGraph(read);
        var body = Targets(read).Single(p => p.PlainText == "BODY_INHERITED");
        var nested = Targets(read).Single(p => p.PlainText == "NESTED_INHERITED");
        foreach (var paragraph in new[] { body, nested })
        {
            paragraph.StyleId.Should().Be(Leaf);
            IsSet(paragraph.Formatting, field).Should().BeFalse("an inherited value is not a direct paragraph override");
            Value(ParagraphStyleCascade.Resolve(read, paragraph), field).Should().BeTrue();
        }
        ChangeOrigin(read, field, false);
        foreach (var paragraph in new[] { body, nested })
            Value(ParagraphStyleCascade.Resolve(read, paragraph), field).Should().BeFalse(
                "editing the imported default/base must propagate through the surviving graph");
        Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData("pageBreakBefore")]
    [InlineData("keepNext")]
    [InlineData("keepLines")]
    public void RoundTrip_ExplicitFalseRemainsLocalWhileSiblingAndStyleAreInherited(string field)
    {
        var source = Source(); var direct = Targets(source).Single(p => p.PlainText == "BODY_FALSE");
        direct.Formatting = Set(direct.Formatting, field, false, true);
        Value(ParagraphStyleCascade.Resolve(source, direct), field).Should().BeFalse();
        var before = Snapshot(source); var bytes = Save(source);
        var content = Xml(bytes, "content.xml");
        var element = content.Descendants(Text + "p").Single(p => p.Value.Contains("BODY_FALSE", StringComparison.Ordinal));
        var automatic = content.Root!.Element(Office + "automatic-styles")!.Elements(Style + "style")
            .Single(s => (string?)s.Attribute(Style + "name") == (string?)element.Attribute(Text + "style-name"));
        ((string?)automatic.Attribute(Style + "parent-style-name")).Should().Be(Leaf);
        ((string?)automatic.Element(Style + "paragraph-properties")!.Attribute(Attribute(field))).Should().Be("auto");
        var read = Load(bytes); AssertGraph(read);
        var actual = Targets(read).Single(p => p.PlainText == "BODY_FALSE");
        actual.StyleId.Should().Be(Leaf); Value(actual.Formatting, field).Should().BeFalse();
        IsSet(actual.Formatting, field).Should().BeTrue();
        var sibling = Targets(read).Single(p => p.PlainText == "BODY_INHERITED");
        IsSet(sibling.Formatting, field).Should().BeFalse();
        ChangeOrigin(read, field, false); ChangeOrigin(read, field, true);
        Value(ParagraphStyleCascade.Resolve(read, actual), field).Should().BeFalse();
        Value(ParagraphStyleCascade.Resolve(read, sibling), field).Should().BeTrue();
        Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData("pageBreakBefore")]
    [InlineData("keepNext")]
    [InlineData("keepLines")]
    public void Load_StandardCommonAndAutomaticStylesRecoverGraphAndLocalPresence(string field)
    {
        var read = Load(NativePackage(field));
        AssertGraph(read); AssertRawOrigins(read);
        var inherited = Targets(read).Single(p => p.PlainText == "BODY_INHERITED");
        var direct = Targets(read).Single(p => p.PlainText == "BODY_FALSE");
        direct.StyleId.Should().Be(Leaf);
        IsSet(direct.Formatting, field).Should().BeTrue(); Value(direct.Formatting, field).Should().BeFalse();
        Value(ParagraphStyleCascade.Resolve(read, inherited), field).Should().BeTrue();
        Value(ParagraphStyleCascade.Resolve(read, direct), field).Should().BeFalse();
        ChangeOrigin(read, field, false);
        Value(ParagraphStyleCascade.Resolve(read, inherited), field).Should().BeFalse();
        ChangeOrigin(read, field, true);
        Value(ParagraphStyleCascade.Resolve(read, direct), field).Should().BeFalse();
        var again = Load(Save(read)); AssertGraph(again);
        var againDirect = Targets(again).Single(p => p.PlainText == "BODY_FALSE");
        IsSet(againDirect.Formatting, field).Should().BeTrue();
        Value(ParagraphStyleCascade.Resolve(again, againDirect), field).Should().BeFalse();
    }

    private static TextDocument Source()
    {
        var document = new TextDocument
        {
            DefaultParagraph = Set(ParagraphFormatting.Default, "pageBreakBefore", true, true),
            DefaultRun = RunFormatting.Default with { FontFamily = "Liberation Serif", FontSizePt = 12 },
        };
        document.Styles.Add(Normal, new DocumentStyle { Id = Normal, Name = "Flow normal", IsDefault = true,
            Paragraph = Set(ParagraphFormatting.Default, "keepNext", true, true) });
        document.Styles.Add(Base, new DocumentStyle { Id = Base, Name = "Flow base", BasedOnStyleId = Normal,
            Paragraph = Set(ParagraphFormatting.Default, "keepLines", true, true),
            Run = RunFormatting.Default with { Italic = true } });
        document.Styles.Add(Leaf, new DocumentStyle { Id = Leaf, Name = "Flow leaf α", BasedOnStyleId = Base,
            Paragraph = ParagraphFormatting.Default with { SpaceBeforePt = 3, SpaceBeforeIsSet = true } });
        document.Blocks.Add(Paragraph("BODY_INHERITED")); document.Blocks.Add(Paragraph("BODY_FALSE"));
        var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0];
        cell.Paragraphs.Clear(); cell.Paragraphs.Add(new Paragraph("outer terminal"));
        var nested = Table.Create(1, 1); nested.Rows[0].Cells[0].Paragraphs.Clear();
        nested.Rows[0].Cells[0].Paragraphs.Add(Paragraph("NESTED_INHERITED"));
        cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(0);
        document.Blocks.Add(outer);
        return document;
    }
    private static Paragraph Paragraph(string text)
    {
        var paragraph = new Paragraph { StyleId = Leaf };
        paragraph.Runs.Add(new Run(text, RunFormatting.Default with { Bold = true }));
        return paragraph;
    }
    private static void AssertGraph(TextDocument document)
    {
        document.Styles.Should().ContainKey(Normal).And.ContainKey(Base).And.ContainKey(Leaf);
        var normal = document.Styles[Normal]; var parent = document.Styles[Base]; var leaf = document.Styles[Leaf];
        normal.Id.Should().Be(Normal); normal.Name.Should().Be("Flow normal"); normal.Type.Should().Be(StyleType.Paragraph); normal.BasedOnStyleId.Should().BeNull();
        parent.Id.Should().Be(Base); parent.Name.Should().Be("Flow base"); parent.BasedOnStyleId.Should().Be(Normal);
        leaf.Id.Should().Be(Leaf); leaf.Name.Should().Be("Flow leaf α"); leaf.BasedOnStyleId.Should().Be(Base);
        parent.Run.Italic.Should().BeTrue(); leaf.Paragraph.SpaceBeforePt.Should().Be(3);
        leaf.Paragraph.SpaceBeforeIsSet.Should().BeTrue();
    }
    private static void AssertRawOrigins(TextDocument document)
    {
        Value(document.DefaultParagraph, "pageBreakBefore").Should().BeTrue();
        IsSet(document.DefaultParagraph, "pageBreakBefore").Should().BeTrue();
        IsSet(document.DefaultParagraph, "keepNext").Should().BeFalse();
        IsSet(document.DefaultParagraph, "keepLines").Should().BeFalse();
        Value(document.Styles[Normal].Paragraph, "keepNext").Should().BeTrue();
        IsSet(document.Styles[Normal].Paragraph, "keepNext").Should().BeTrue();
        IsSet(document.Styles[Normal].Paragraph, "pageBreakBefore").Should().BeFalse();
        Value(document.Styles[Base].Paragraph, "keepLines").Should().BeTrue();
        IsSet(document.Styles[Base].Paragraph, "keepLines").Should().BeTrue();
        IsSet(document.Styles[Base].Paragraph, "keepNext").Should().BeFalse();
        foreach (var field in new[] { "pageBreakBefore", "keepNext", "keepLines" })
        {
            IsSet(document.Styles[Leaf].Paragraph, field).Should().BeFalse();
            IsSet(Targets(document).Single(p => p.PlainText == "BODY_INHERITED").Formatting, field).Should().BeFalse();
            IsSet(Targets(document).Single(p => p.PlainText == "NESTED_INHERITED").Formatting, field).Should().BeFalse();
        }
        document.DefaultRun.FontFamily.Should().Be("Liberation Serif"); document.DefaultRun.FontSizePt.Should().Be(12);
        Targets(document).Single(p => p.PlainText == "BODY_INHERITED").Runs.Single().Formatting.Bold.Should().BeTrue();
    }
    private static void ChangeOrigin(TextDocument document, string field, bool value)
    {
        if (field == "pageBreakBefore") document.DefaultParagraph = Set(document.DefaultParagraph, field, value, true);
        else
        {
            var style = document.Styles[field == "keepNext" ? Normal : Base];
            style.Paragraph = Set(style.Paragraph, field, value, true);
        }
    }
    private static IEnumerable<Paragraph> Targets(TextDocument document) => Paragraphs(document.Blocks)
        .Where(p => p.PlainText is "BODY_INHERITED" or "BODY_FALSE" or "NESTED_INHERITED");
    private static IEnumerable<Paragraph> Paragraphs(IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
            if (block is Paragraph paragraph) yield return paragraph;
            else if (block is Table table)
                foreach (var cell in table.Rows.SelectMany(row => row.Cells))
                {
                    foreach (var child in cell.Paragraphs) yield return child;
                    foreach (var child in Paragraphs(cell.NestedTables)) yield return child;
                }
    }
    private static ParagraphFormatting Set(ParagraphFormatting p, string field, bool value, bool presence) => field switch
    {
        "pageBreakBefore" => p with { PageBreakBefore = value, PageBreakBeforeIsSet = presence },
        "keepNext" => p with { KeepWithNext = value, KeepWithNextIsSet = presence },
        "keepLines" => p with { KeepLinesTogether = value, KeepLinesTogetherIsSet = presence },
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };
    private static bool Value(ParagraphFormatting p, string field) => field switch
    { "pageBreakBefore" => p.PageBreakBefore, "keepNext" => p.KeepWithNext, "keepLines" => p.KeepLinesTogether, _ => throw new ArgumentOutOfRangeException(nameof(field)) };
    private static bool IsSet(ParagraphFormatting p, string field) => field switch
    { "pageBreakBefore" => p.PageBreakBeforeIsSet, "keepNext" => p.KeepWithNextIsSet, "keepLines" => p.KeepLinesTogetherIsSet, _ => throw new ArgumentOutOfRangeException(nameof(field)) };
    private static XName Attribute(string field) => Fo + (field switch
    { "pageBreakBefore" => "break-before", "keepNext" => "keep-with-next", "keepLines" => "keep-together", _ => throw new ArgumentOutOfRangeException(nameof(field)) });
    private static void AssertNoFlowAttributes(XElement? properties)
    {
        foreach (var name in new[] { "break-before", "keep-with-next", "keep-together" })
            properties?.Attribute(Fo + name).Should().BeNull();
    }
    private static XElement Named(XElement common, string id) => common.Elements(Style + "style")
        .Single(s => (string?)s.Attribute(Style + "name") == id && (string?)s.Attribute(Style + "family") == "paragraph");
    private static byte[] Save(TextDocument document)
    {
        using var stream = new MemoryStream(); new OdtFileAdapter().Save(document, stream); return stream.ToArray();
    }
    private static TextDocument Load(byte[] bytes)
    { using var stream = new MemoryStream(bytes); return new OdtFileAdapter().Load(stream); }
    private static XDocument Xml(byte[] bytes, string part)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var stream = archive.GetEntry(part)!.Open(); return XDocument.Load(stream);
    }
    private static string Snapshot(TextDocument d) => JsonSerializer.Serialize(new
        { Blocks = d.Blocks.Cast<object>().ToArray(), d.DefaultRun, d.DefaultParagraph, d.Styles });

    private static byte[] NativePackage(string field)
    {
        // All origin data uses standard ODF elements/attributes; no producer-specific metadata.
        var common = new XElement(Office + "styles",
            new XElement(Style + "default-style", new XAttribute(Style + "family", "paragraph"),
                new XElement(Style + "paragraph-properties", new XAttribute(Fo + "break-before", "page")),
                new XElement(Style + "text-properties", new XAttribute(Fo + "font-family", "Liberation Serif"), new XAttribute(Fo + "font-size", "12pt"))),
            Common(Normal, "Flow normal", null, new XElement(Style + "paragraph-properties", new XAttribute(Fo + "keep-with-next", "always"))),
            Common(Base, "Flow base", Normal, new XElement(Style + "paragraph-properties", new XAttribute(Fo + "keep-together", "always")),
                new XElement(Style + "text-properties", new XAttribute(Fo + "font-style", "italic"))),
            Common(Leaf, "Flow leaf α", Base, new XElement(Style + "paragraph-properties", new XAttribute(Fo + "margin-top", "3pt"))));
        var automatic = new XElement(Office + "automatic-styles",
            new XElement(Style + "style", new XAttribute(Style + "name", "DirectFalse"), new XAttribute(Style + "family", "paragraph"),
                new XAttribute(Style + "parent-style-name", Leaf),
                new XElement(Style + "paragraph-properties", new XAttribute(Attribute(field), "auto"))),
            new XElement(Style + "style", new XAttribute(Style + "name", "BoldRun"), new XAttribute(Style + "family", "text"),
                new XElement(Style + "text-properties", new XAttribute(Fo + "font-weight", "bold"))));
        XNamespace table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
        XElement P(string marker, string style) => new(Text + "p", new XAttribute(Text + "style-name", style),
            new XElement(Text + "span", new XAttribute(Text + "style-name", "BoldRun"), marker));
        var text = new XElement(Office + "text", P("BODY_INHERITED", Leaf), P("BODY_FALSE", "DirectFalse"),
            new XElement(table + "table", new XAttribute(table + "name", "Outer"), new XElement(table + "table-row", new XElement(table + "table-cell",
                new XElement(table + "table", new XAttribute(table + "name", "Nested"), new XElement(table + "table-row", new XElement(table + "table-cell", P("NESTED_INHERITED", Leaf)))),
                new XElement(Text + "p", "outer terminal")))));
        using var result = new MemoryStream();
        using (var zip = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true))
        {
            Put(zip, "mimetype", "application/vnd.oasis.opendocument.text");
            Put(zip, "styles.xml", new XDocument(Root("document-styles", common)).ToString());
            Put(zip, "content.xml", new XDocument(Root("document-content", automatic, new XElement(Office + "body", text))).ToString());
            XNamespace manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
            Put(zip, "META-INF/manifest.xml", new XDocument(new XElement(manifest + "manifest",
                new XAttribute(manifest + "version", "1.3"),
                new XElement(manifest + "file-entry", new XAttribute(manifest + "full-path", "/"),
                    new XAttribute(manifest + "media-type", "application/vnd.oasis.opendocument.text"), new XAttribute(manifest + "version", "1.3")),
                new XElement(manifest + "file-entry", new XAttribute(manifest + "full-path", "styles.xml"), new XAttribute(manifest + "media-type", "text/xml")),
                new XElement(manifest + "file-entry", new XAttribute(manifest + "full-path", "content.xml"), new XAttribute(manifest + "media-type", "text/xml")))).ToString());
        }
        return result.ToArray();
    }
    private static XElement Common(string id, string name, string? parent, params XElement[] properties) =>
        new(Style + "style", new XAttribute(Style + "name", id), new XAttribute(Style + "display-name", name),
            new XAttribute(Style + "family", "paragraph"), parent is null ? null : new XAttribute(Style + "parent-style-name", parent), properties);
    private static XElement Root(string local, params object[] children) => new(Office + local,
        new XAttribute(XNamespace.Xmlns + "office", Office.NamespaceName), new XAttribute(XNamespace.Xmlns + "style", Style.NamespaceName),
        new XAttribute(XNamespace.Xmlns + "text", Text.NamespaceName), new XAttribute(XNamespace.Xmlns + "fo", Fo.NamespaceName),
        new XAttribute(Office + "version", "1.3"), children);
    private static void Put(ZipArchive zip, string name, string contents)
    { using var stream = zip.CreateEntry(name, CompressionLevel.NoCompression).Open(); using var writer = new StreamWriter(stream, new UTF8Encoding(false)); writer.Write(contents); }
}
