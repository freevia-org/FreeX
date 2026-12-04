using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

/// <summary>Native package input and model-authored output are independent oracles.</summary>
public sealed class DocDefaultsParagraphPropertiesTests
{
    private const string Wns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace W = Wns;
    public static IEnumerable<object[]> Axes => new[]
    {
        "alignment", "left", "right", "first", "tabs", "border", "shading",
        "widow-on", "widow-off", "hyphens-on", "hyphens-off", "lineNumbers-on", "lineNumbers-off", "rtl"
    }.Select(axis => new object[] { axis });

    [Theory]
    [MemberData(nameof(Axes))]
    public void NativeParagraphDefaultsPopulateCanonicalModelBeforeAnyWriterRuns(string axis)
    {
        var bytes = NativePackage(axis); var original = bytes.ToArray();
        var read = Read(bytes);
        AssertModelAxis(read.DefaultParagraph, axis);
        bytes.Should().Equal(original);
        var paragraph = Find(read, "INHERITS");
        paragraph.StyleId.Should().BeNull();
        AssertNoDirectNonflow(paragraph.Formatting);
    }

    [Theory]
    [MemberData(nameof(Axes))]
    public void ModelAuthoredDefaultsWriteTheirOwnRootWithoutPromotingPropertiesIntoTheBody(string axis)
    {
        var source = ModelDocument(axis); var before = Snapshot(source);
        var bytes = Write(source);
        AssertXmlAxis(DefaultProperties(bytes), axis);
        AssertNoBodyPromotion(bytes);
        Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void ModelAuthoredDefaultPropertiesUseTheCanonicalParagraphPropertyOrder()
    {
        var source = ModelDocument(); var before = Snapshot(source);
        DefaultProperties(Write(source)).Elements().Select(element => element.Name.LocalName).Should().Equal(
            "keepNext", "keepLines", "pageBreakBefore", "widowControl", "suppressLineNumbers",
            "pBdr", "shd", "tabs", "suppressAutoHyphens", "bidi", "spacing", "ind", "contextualSpacing", "jc");
        Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeAndModelOriginsRetainAllSupportedAxesThroughTwoSaves(bool native)
    {
        var document = native ? Read(NativePackage()) : ModelDocument();
        for (var pass = 0; pass < 2; pass++)
        {
            foreach (var axis in DefaultAxes()) AssertModelAxis(document.DefaultParagraph, axis);
            var before = Snapshot(document); var bytes = Write(document);
            foreach (var axis in DefaultAxes()) AssertXmlAxis(DefaultProperties(bytes), axis);
            AssertNoBodyPromotion(bytes); Snapshot(document).Should().Be(before);
            document = Read(bytes);
            foreach (var axis in DefaultAxes()) AssertModelAxis(document.DefaultParagraph, axis);
            var paragraph = Find(document, "INHERITS");
            AssertNoDirectNonflow(paragraph.Formatting);
            var effective = ParagraphStyleCascade.Resolve(document, paragraph);
            effective.Alignment.Should().Be(TextAlignment.Center);
            effective.IndentLeftPt.Should().Be(18); effective.IndentRightPt.Should().Be(24);
            effective.FirstLineIndentPt.Should().Be(-6);
            effective.TabStops.Should().Equal(new TabStop(12), new TabStop(36, TabStopAlignment.Right, TabLeader.Dots));
            paragraph.Runs.Where(run => run.FieldKind == RunFieldKind.PageNumber).Select(run => run.Text).Should().Contain("cached-source");
        }
    }

    [Fact]
    public void NativeBasedOnPropertiesOverrideOnlyTheirAxesAndKeepOtherDefaultOriginsLive()
    {
        var document = Read(NativePackage());
        var paragraph = Find(document, "CHAIN"); var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, paragraph);
        paragraph.StyleId.Should().Be("Leaf");
        document.Styles["Leaf"].BasedOnStyleId.Should().Be("Base");
        effective.IndentLeftPt.Should().Be(0); effective.IndentRightPt.Should().Be(10);
        effective.FirstLineIndentPt.Should().Be(-6); effective.Alignment.Should().Be(TextAlignment.Center);
        effective.WidowControl.Should().BeFalse(); effective.WidowControlIsSet.Should().BeTrue();
        effective.Rtl.Should().BeTrue();
        effective.TabStops.Should().Equal(new TabStop(24), new TabStop(36, TabStopAlignment.Right, TabLeader.Dots));
        AssertNoDirectNonflow(paragraph.Formatting); Snapshot(document).Should().Be(before);
        document.DefaultParagraph = document.DefaultParagraph with { FirstLineIndentPt = -9 };
        ParagraphStyleCascade.Resolve(document, paragraph).FirstLineIndentPt.Should().Be(-9);
    }

    [Fact]
    public void NativeDirectLeftZeroAndOffDeclarationsSurviveReadbackWithoutBecomingInherited()
    {
        var document = Read(NativePackage());
        for (var pass = 0; pass < 2; pass++)
        {
            var paragraph = Find(document, "DIRECT"); var before = Snapshot(document);
            var effective = ParagraphStyleCascade.Resolve(document, paragraph);
            paragraph.StyleId.Should().Be("Leaf");
            paragraph.Formatting.AlignmentIsSet.Should().BeTrue(); effective.Alignment.Should().Be(TextAlignment.Left);
            paragraph.Formatting.IndentLeftIsSet.Should().BeTrue(); paragraph.Formatting.IndentRightIsSet.Should().BeTrue();
            paragraph.Formatting.FirstLineIndentIsSet.Should().BeTrue();
            effective.IndentLeftPt.Should().Be(0); effective.IndentRightPt.Should().Be(0); effective.FirstLineIndentPt.Should().Be(0);
            effective.WidowControl.Should().BeFalse(); effective.WidowControlIsSet.Should().BeTrue();
            effective.SuppressAutoHyphens.Should().BeFalse(); effective.SuppressAutoHyphensIsSet.Should().BeTrue();
            effective.SuppressLineNumbers.Should().BeFalse(); effective.SuppressLineNumbersIsSet.Should().BeTrue();
            var bytes = Write(document); Snapshot(document).Should().Be(before);
            var properties = Xml(bytes, "word/document.xml").Descendants(W + "p")
                .Single(p => p.Value == "DIRECT").Element(W + "pPr")!;
            ((string?)properties.Element(W + "jc")?.Attribute(W + "val")).Should().Be("left");
            foreach (var name in new[] { "left", "right", "firstLine" })
                ((string?)properties.Element(W + "ind")?.Attribute(W + name)).Should().Be("0");
            foreach (var name in new[] { "widowControl", "suppressAutoHyphens", "suppressLineNumbers" })
                AssertToggle(properties, name, false);
            document = Read(bytes);
        }
    }

    [Fact]
    public void EditingImportedDefaultsChangesTheCanonicalRootAndPreservesAnUnsupportedSibling()
    {
        var document = Read(NativePackage());
        document.DefaultParagraph = document.DefaultParagraph with { IndentLeftPt = 42, IndentLeftIsSet = true };
        var before = Snapshot(document); var bytes = Write(document);
        ((string?)DefaultProperties(bytes).Element(W + "ind")?.Attribute(W + "left")).Should().Be("840");
        ((string?)DefaultProperties(bytes).Element(W + "kinsoku")?.Attribute(W + "val")).Should().Be("0");
        Snapshot(document).Should().Be(before);
        var read = Read(bytes); read.DefaultParagraph.IndentLeftPt.Should().Be(42);
        read.DefaultParagraph.IndentLeftIsSet.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExistingSpacingAndFlowDefaultsAndDirectOffControlsRemainStable(bool direct)
    {
        var document = Read(NativePackage());
        for (var pass = 0; pass < 2; pass++)
        {
            var defaults = document.DefaultParagraph;
            defaults.SpaceBeforePt.Should().Be(4); defaults.SpaceBeforeIsSet.Should().BeTrue();
            defaults.SpaceAfterPt.Should().Be(6); defaults.SpaceAfterIsSet.Should().BeTrue();
            defaults.LineRule.Should().Be(LineSpacingRule.Exact); defaults.LineHeightPt.Should().Be(15);
            defaults.LineSpacingIsSet.Should().BeTrue();
            defaults.PageBreakBefore.Should().BeTrue(); defaults.KeepWithNext.Should().BeTrue();
            defaults.KeepLinesTogether.Should().BeTrue(); defaults.ContextualSpacing.Should().BeTrue();
            var paragraph = Find(document, direct ? "DIRECT" : "INHERITS");
            var effective = ParagraphStyleCascade.Resolve(document, paragraph);
            effective.PageBreakBefore.Should().Be(!direct); effective.KeepWithNext.Should().Be(!direct);
            effective.KeepLinesTogether.Should().Be(!direct); effective.ContextualSpacing.Should().Be(!direct);
            effective.SpaceBeforePt.Should().Be(direct ? 0 : 4); effective.SpaceAfterPt.Should().Be(direct ? 0 : 6);
            var before = Snapshot(document); var bytes = Write(document); Snapshot(document).Should().Be(before);
            foreach (var name in new[] { "keepNext", "keepLines", "pageBreakBefore" }) AssertToggle(DefaultProperties(bytes), name, true);
            document = Read(bytes);
        }
    }

    private static TextDocument ModelDocument(string axis = "widow-off")
    {
        var document = new TextDocument { DefaultParagraph = ModelFormatting(axis) };
        var paragraph = new Paragraph("INHERITS");
        paragraph.Runs.Add(new Run("cached-source", RunFormatting.Default with { Italic = true }) { FieldKind = RunFieldKind.PageNumber });
        document.Blocks.Add(paragraph); return document;
    }
    private static ParagraphFormatting ModelFormatting(string axis) => ParagraphFormatting.Default with
    {
        Alignment = TextAlignment.Center, AlignmentIsSet = true,
        IndentLeftPt = 18, IndentLeftIsSet = true, IndentRightPt = 24, IndentRightIsSet = true,
        FirstLineIndentPt = -6, FirstLineIndentIsSet = true,
        Border = Border(), ShadingColorHex = "#DDEEFF", ShadingPattern = ShadingPattern.Pct25,
        TabStops = new List<TabStop> { new(12), new(24, IsClear: true), new(36, TabStopAlignment.Right, TabLeader.Dots) },
        WidowControl = axis == "widow-on", WidowControlIsSet = true,
        SuppressAutoHyphens = axis != "hyphens-off", SuppressAutoHyphensIsSet = true,
        SuppressLineNumbers = axis != "lineNumbers-off", SuppressLineNumbersIsSet = true, Rtl = true,
        SpaceBeforePt = 4, SpaceBeforeIsSet = true, SpaceAfterPt = 6, SpaceAfterIsSet = true,
        LineRule = LineSpacingRule.Exact, LineHeightPt = 15, LineSpacingIsSet = true,
        PageBreakBefore = true, PageBreakBeforeIsSet = true, KeepWithNext = true, KeepWithNextIsSet = true,
        KeepLinesTogether = true, KeepLinesTogetherIsSet = true, ContextualSpacing = true
    };
    private static ParagraphBorder Border() => new("#123456", 1.25, BottomOnly: true)
        { Top = false, Left = false, Right = false, Bottom = true, LineStyle = BorderLineStyle.Double };
    private static IEnumerable<string> DefaultAxes() => Axes.Select(row => (string)row[0])
        .Where(axis => axis is not ("widow-on" or "hyphens-off" or "lineNumbers-off"));
    private static void AssertModelAxis(ParagraphFormatting f, string axis)
    {
        switch (axis)
        {
            case "alignment": f.Alignment.Should().Be(TextAlignment.Center); break;
            case "left": f.IndentLeftPt.Should().Be(18); f.IndentLeftIsSet.Should().BeTrue(); break;
            case "right": f.IndentRightPt.Should().Be(24); f.IndentRightIsSet.Should().BeTrue(); break;
            case "first": f.FirstLineIndentPt.Should().Be(-6); f.FirstLineIndentIsSet.Should().BeTrue(); break;
            case "tabs": f.TabStops.Should().Equal(new TabStop(12), new TabStop(24, IsClear: true), new TabStop(36, TabStopAlignment.Right, TabLeader.Dots)); break;
            case "border": f.Border.Should().Be(Border()); break;
            case "shading": f.ShadingColorHex.Should().Be("#DDEEFF"); f.ShadingPattern.Should().Be(ShadingPattern.Pct25); break;
            case "widow-on": case "widow-off": f.WidowControl.Should().Be(axis == "widow-on"); f.WidowControlIsSet.Should().BeTrue(); break;
            case "hyphens-on": case "hyphens-off": f.SuppressAutoHyphens.Should().Be(axis == "hyphens-on"); f.SuppressAutoHyphensIsSet.Should().BeTrue(); break;
            case "lineNumbers-on": case "lineNumbers-off": f.SuppressLineNumbers.Should().Be(axis == "lineNumbers-on"); f.SuppressLineNumbersIsSet.Should().BeTrue(); break;
            case "rtl": f.Rtl.Should().BeTrue(); break;
            default: throw new ArgumentOutOfRangeException(nameof(axis));
        }
    }
    private static void AssertXmlAxis(XElement pPr, string axis)
    {
        string? Value(string child, string attribute) => (string?)pPr.Element(W + child)?.Attribute(W + attribute);
        switch (axis)
        {
            case "alignment": Value("jc", "val").Should().Be("center"); break;
            case "left": Value("ind", "left").Should().Be("360"); break;
            case "right": Value("ind", "right").Should().Be("480"); break;
            case "first": Value("ind", "hanging").Should().Be("120"); pPr.Element(W + "ind")?.Attribute(W + "firstLine").Should().BeNull(); break;
            case "tabs":
                (pPr.Element(W + "tabs")?.Elements(W + "tab") ?? []).Select(e => ((string?)e.Attribute(W + "pos"), (string?)e.Attribute(W + "val"), (string?)e.Attribute(W + "leader")))
                    .Should().Equal(("240", "left", null), ("480", "clear", null), ("720", "right", "dot")); break;
            case "border":
                var edge = pPr.Element(W + "pBdr")?.Element(W + "bottom"); edge.Should().NotBeNull();
                ((string?)edge!.Attribute(W + "color")).Should().Be("123456"); ((string?)edge.Attribute(W + "sz")).Should().Be("10");
                ((string?)edge.Attribute(W + "val")).Should().Be("double");
                pPr.Element(W + "pBdr")!.Elements().Select(e => e.Name.LocalName).Should().Equal("bottom"); break;
            case "shading": Value("shd", "fill").Should().Be("DDEEFF"); Value("shd", "val").Should().Be("pct25"); break;
            case "widow-on": case "widow-off": AssertToggle(pPr, "widowControl", axis == "widow-on"); break;
            case "hyphens-on": case "hyphens-off": AssertToggle(pPr, "suppressAutoHyphens", axis == "hyphens-on"); break;
            case "lineNumbers-on": case "lineNumbers-off": AssertToggle(pPr, "suppressLineNumbers", axis == "lineNumbers-on"); break;
            case "rtl": AssertToggle(pPr, "bidi", true); break;
            default: throw new ArgumentOutOfRangeException(nameof(axis));
        }
    }
    private static void AssertToggle(XElement pPr, string name, bool enabled)
    {
        var element = pPr.Element(W + name); element.Should().NotBeNull();
        var value = (string?)element!.Attribute(W + "val");
        if (enabled) (value is null or "1" or "true" or "on").Should().BeTrue(); else value.Should().Be("0");
    }
    private static void AssertNoDirectNonflow(ParagraphFormatting f)
    {
        f.AlignmentIsSet.Should().BeFalse(); f.IndentLeftIsSet.Should().BeFalse(); f.IndentRightIsSet.Should().BeFalse();
        f.FirstLineIndentIsSet.Should().BeFalse(); f.Border.Should().BeNull(); f.ShadingColorHex.Should().BeNull();
        f.TabStops.Should().BeEmpty(); f.WidowControlIsSet.Should().BeFalse(); f.SuppressAutoHyphensIsSet.Should().BeFalse();
        f.SuppressLineNumbersIsSet.Should().BeFalse(); f.Rtl.Should().BeFalse();
    }
    private static void AssertNoBodyPromotion(byte[] bytes)
    {
        var nonflow = new[] { "jc", "ind", "tabs", "pBdr", "shd", "widowControl", "suppressAutoHyphens", "suppressLineNumbers", "bidi" };
        var paragraph = Xml(bytes, "word/document.xml").Descendants(W + "p").Single(p => p.Value.StartsWith("INHERITS", StringComparison.Ordinal));
        paragraph.Element(W + "pPr")?.Elements().Where(e => nonflow.Contains(e.Name.LocalName)).Should().BeEmpty();
    }
    private static byte[] NativePackage(string axis = "widow-off")
    {
        // Literal native XML is independent of ModelFormatting and DocxWriter. kinsoku is an
        // intentionally unsupported sibling retained by the existing source-default overlay.
        var defaults = XElement.Parse($"""
            <w:pPr xmlns:w="{Wns}"><w:keepNext/><w:keepLines/><w:pageBreakBefore/>
              <w:widowControl w:val="{(axis == "widow-on" ? "1" : "0")}"/>
              <w:suppressLineNumbers w:val="{(axis == "lineNumbers-off" ? "0" : "1")}"/>
              <w:pBdr><w:bottom w:val="double" w:sz="10" w:color="123456"/></w:pBdr>
              <w:shd w:val="pct25" w:fill="DDEEFF"/>
              <w:tabs><w:tab w:val="left" w:pos="240"/><w:tab w:val="clear" w:pos="480"/><w:tab w:val="right" w:leader="dot" w:pos="720"/></w:tabs>
              <w:suppressAutoHyphens w:val="{(axis == "hyphens-off" ? "0" : "1")}"/><w:kinsoku w:val="0"/><w:bidi/>
              <w:spacing w:before="80" w:after="120" w:line="300" w:lineRule="exact"/>
              <w:ind w:left="360" w:right="480" w:hanging="120"/><w:contextualSpacing/><w:jc w:val="center"/>
            </w:pPr>
            """);
        var styles = $"""
            <w:styles xmlns:w="{Wns}"><w:docDefaults><w:pPrDefault>{defaults}</w:pPrDefault></w:docDefaults>
              <w:style w:type="paragraph" w:styleId="Base"><w:name w:val="Default base"/><w:pPr><w:ind w:right="200"/></w:pPr></w:style>
              <w:style w:type="paragraph" w:styleId="Leaf"><w:name w:val="Default leaf"/><w:basedOn w:val="Base"/>
                <w:pPr><w:tabs><w:tab w:val="clear" w:pos="240"/><w:tab w:val="left" w:pos="480"/></w:tabs><w:ind w:left="0"/></w:pPr></w:style>
            </w:styles>
            """;
        var body = $"""
            <w:document xmlns:w="{Wns}"><w:body>
              <w:p><w:r><w:t>INHERITS</w:t></w:r><w:fldSimple w:instr=" PAGE "><w:r><w:t>cached-source</w:t></w:r></w:fldSimple></w:p>
              <w:p><w:pPr><w:pStyle w:val="Leaf"/></w:pPr><w:r><w:t>CHAIN</w:t></w:r></w:p>
              <w:p><w:pPr><w:pStyle w:val="Leaf"/><w:keepNext w:val="0"/><w:keepLines w:val="0"/><w:pageBreakBefore w:val="0"/>
                <w:widowControl w:val="0"/><w:suppressLineNumbers w:val="0"/><w:suppressAutoHyphens w:val="0"/>
                <w:spacing w:before="0" w:after="0"/><w:ind w:left="0" w:right="0" w:firstLine="0"/><w:contextualSpacing w:val="0"/><w:jc w:val="left"/>
              </w:pPr><w:r><w:t>DIRECT</w:t></w:r></w:p>
            </w:body></w:document>
            """;
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Put(zip, "word/document.xml", body); Put(zip, "word/styles.xml", styles);
            Put(zip, "[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/></Types>
                """);
            Put(zip, "_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>
                """);
            Put(zip, "word/_rels/document.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>
                """);
        }
        return output.ToArray();
    }
    private static Paragraph Find(TextDocument document, string marker) => document.Blocks.OfType<Paragraph>()
        .Single(p => p.PlainText.StartsWith(marker, StringComparison.Ordinal));
    private static XElement DefaultProperties(byte[] bytes) => Xml(bytes, "word/styles.xml").Root!
        .Element(W + "docDefaults")!.Element(W + "pPrDefault")!.Element(W + "pPr")!;
    private static byte[] Write(TextDocument document) { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static TextDocument Read(byte[] bytes) { using var stream = new MemoryStream(bytes, writable: false); return DocxReader.Read(stream); }
    private static XDocument Xml(byte[] bytes, string name)
    { using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read); using var stream = zip.GetEntry(name)!.Open(); return XDocument.Load(stream); }
    private static void Put(ZipArchive zip, string name, string xml)
    { using var stream = zip.CreateEntry(name).Open(); using var writer = new StreamWriter(stream, new UTF8Encoding(false)); writer.Write(xml); }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        document.DefaultParagraph, document.Styles, Paragraphs = document.Blocks.OfType<Paragraph>().ToArray(),
        OriginalDefaults = document.Preserved.DocumentDefaults?.Original?.ToString(SaveOptions.DisableFormatting),
        DefaultProjection = document.Preserved.DocumentDefaults?.ParagraphProjection?.ToString(SaveOptions.DisableFormatting)
    });
}
