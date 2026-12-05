using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class DocDefaultsParagraphEditTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Extension = "urn:freew:test:defaults";

    [Fact]
    public void EditingMultipleImportedTabsUpdatesKnownStopsAndRetainsSurvivingExtensionPayload()
    {
        var source = Native("""
            <w:tabs x:hint="tabs"><w:tab w:pos="240" w:val="left" x:hint="stop"/>
              <w:tab w:pos="480" w:val="right"/><w:tab w:pos="720" w:val="clear"/></w:tabs>
            <w:kinsoku w:val="0"/>
            """);
        source.DefaultParagraph = source.DefaultParagraph with
        {
            TabStops = new List<TabStop> { new(12, TabStopAlignment.Center, TabLeader.Dots), new(24, IsClear: true), new(48, TabStopAlignment.Right) }
        };
        var before = Snapshot(source); var bytes = Write(source); var root = Defaults(bytes);
        var tabs = root.Element(W + "tabs")!;
        ((string?)tabs.Attribute(Extension + "hint")).Should().Be("tabs");
        tabs.Elements(W + "tab").Select(e => ((string?)e.Attribute(W + "pos"), (string?)e.Attribute(W + "val")))
            .Should().Equal(("240", "center"), ("480", "clear"), ("960", "right"));
        var first = tabs.Elements(W + "tab").First();
        ((string?)first.Attribute(Extension + "hint")).Should().Be("stop");
        ((string?)first.Attribute(W + "leader")).Should().Be("dot");
        ((string?)root.Element(W + "kinsoku")?.Attribute(W + "val")).Should().Be("0");
        Read(bytes).DefaultParagraph.TabStops.Should().Equal(new TabStop(12, TabStopAlignment.Center, TabLeader.Dots), new TabStop(24, IsClear: true), new TabStop(48, TabStopAlignment.Right));
        Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void EnablingPositiveRtlReplacesPreservedOffWithoutDiscardingItsUnknownAttribute()
    {
        var source = Native("<w:bidi w:val=\"0\" x:hint=\"direction\"/>");
        source.DefaultParagraph.Rtl.Should().BeFalse();
        source.DefaultParagraph = source.DefaultParagraph with { Rtl = true };
        var before = Snapshot(source); var bytes = Write(source); var bidi = Defaults(bytes).Element(W + "bidi")!;
        ((string?)bidi.Attribute(W + "val")).Should().BeNull();
        ((string?)bidi.Attribute(Extension + "hint")).Should().Be("direction");
        Read(bytes).DefaultParagraph.Rtl.Should().BeTrue(); Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData("widowControl")]
    [InlineData("suppressAutoHyphens")]
    [InlineData("suppressLineNumbers")]
    public void PositiveProgrammaticControlsRemainWritableWithoutRequiringNewCallerPresenceFlags(string property)
    {
        var source = new TextDocument
        {
            DefaultParagraph = property switch
            {
                "widowControl" => ParagraphFormatting.Default with { WidowControl = true },
                "suppressAutoHyphens" => ParagraphFormatting.Default with { SuppressAutoHyphens = true },
                "suppressLineNumbers" => ParagraphFormatting.Default with { SuppressLineNumbers = true },
                _ => throw new ArgumentOutOfRangeException(nameof(property))
            }
        };
        source.Blocks.Add(new Paragraph("unmodified body")); var before = Snapshot(source); var bytes = Write(source);
        var token = Defaults(bytes).Element(W + property); token.Should().NotBeNull();
        ((string?)token!.Attribute(W + "val")).Should().BeNull();
        var read = Read(bytes).DefaultParagraph;
        (property switch { "widowControl" => read.WidowControl, "suppressAutoHyphens" => read.SuppressAutoHyphens, _ => read.SuppressLineNumbers }).Should().BeTrue();
        (property switch { "widowControl" => read.WidowControlIsSet, "suppressAutoHyphens" => read.SuppressAutoHyphensIsSet, _ => read.SuppressLineNumbersIsSet }).Should().BeTrue();
        Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void ExpandedDefaultCodecKeepsExactlyOneExistingOutlineAxisAfterAlignment(int outline)
    {
        var source = new TextDocument
        {
            DefaultParagraph = ParagraphFormatting.Default with
            {
                OutlineLevel = outline, Rtl = true, Alignment = TextAlignment.Center,
                IndentLeftPt = 18, IndentLeftIsSet = true,
                WidowControl = false, WidowControlIsSet = true
            }
        };
        source.Blocks.Add(new Paragraph("inherits defaults")); var before = Snapshot(source);
        var bytes = Write(source); var root = Defaults(bytes);
        root.Elements(W + "outlineLvl").Should().ContainSingle();
        ((string?)root.Element(W + "outlineLvl")!.Attribute(W + "val")).Should().Be(outline.ToString(System.Globalization.CultureInfo.InvariantCulture));
        root.Elements().Select(e => e.Name.LocalName).Should().ContainInOrder("bidi", "ind", "jc", "outlineLvl");
        Xml(bytes, "word/document.xml").Descendants(W + "outlineLvl").Should().BeEmpty();
        Read(bytes).DefaultParagraph.OutlineLevel.Should().Be(outline); Snapshot(source).Should().Be(before);
    }

    [Fact]
    public void RemovingATabWithUnmodeledPayloadIsRefusedWithoutDroppingThatPayload()
    {
        var source = Native("<w:tabs><w:tab w:pos=\"240\" w:val=\"left\" x:hint=\"retain\"/><w:tab w:pos=\"480\" w:val=\"right\"/></w:tabs>");
        source.DefaultParagraph = source.DefaultParagraph with { TabStops = new List<TabStop> { new(24, TabStopAlignment.Right) } };
        var before = Snapshot(source); Action write = () => Write(source);
        write.Should().Throw<InvalidDataException>().WithMessage("*document-default property*tab*");
        Snapshot(source).Should().Be(before);
    }

    [Theory]
    [InlineData("shading-theme")]
    [InlineData("border-theme")]
    public void EditingAModeledThemeChannelWritesALiteralAndRetainsOtherSources(string kind)
    {
        var source = Native(kind switch
        {
            "shading-theme" => """
                <w:shd w:val="pct20" w:fill="112233" w:themeFill="accent1" w:themeFillTint="99" w:themeFillShade="BF"
                  w:color="445566" w:themeColor="accent2" w:themeTint="66" w:themeShade="80" x:hint="edited"/>
                """,
            "border-theme" => """
                <w:pBdr x:hint="border-envelope">
                  <w:top w:val="double" w:sz="16" w:color="445566" w:themeColor="accent2" w:themeTint="66" w:themeShade="80" x:hint="other"/>
                  <w:bottom w:val="single" w:sz="8" w:color="112233" w:themeColor="accent1" w:themeTint="99" w:themeShade="BF" x:hint="edited"/>
                </w:pBdr>
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        });
        var beforeEdit = source.DefaultParagraph;
        var oldColor = ThemeChannel(beforeEdit, kind, edited: true);
        oldColor.Theme.Should().Be(new WordThemeColor("accent1", "112233", "99", "BF"));
        if (kind == "shading-theme") source.DefaultParagraph = beforeEdit with { ShadingColorHex = "#AABBCC" };
        else
        {
            var border = beforeEdit.BorderDefinition!;
            source.DefaultParagraph = beforeEdit with
            {
                BorderDefinition = border with
                { Edges = border.Edges with { Bottom = border.Edges.Bottom! with { Color = WordParagraphColor.Literal("AABBCC") } } }
            };
        }
        oldColor.Theme.Should().NotBeNull();
        ThemeChannel(source.DefaultParagraph, kind, edited: false).Should().BeSameAs(ThemeChannel(beforeEdit, kind, edited: false));

        for (var pass = 0; pass < 2; pass++)
        {
            var palette = pass == 0 ? "DDEEFF" : "224466";
            source.Theme = source.Theme with
            { ColorScheme = source.Theme.ColorScheme with { Accent1 = palette, Accent2 = pass == 0 ? "778899" : "334455" } };
            var theme = source.Theme; var before = Snapshot(source);
            var bytes = Write(source); var defaults = Defaults(bytes);
            AssertLiteralChannelXml(defaults, kind);
            Snapshot(source).Should().Be(before); source.Theme.Should().BeSameAs(theme);
            var read = Read(bytes);
            read.Theme.ColorScheme.Accent1.Should().Be(palette, "the literal must survive a real palette change and readback");
            var literal = ThemeChannel(read.DefaultParagraph, kind, edited: true);
            literal.LiteralToken.Should().Be("AABBCC"); literal.Theme.Should().BeNull();
            ThemeChannel(read.DefaultParagraph, kind, edited: false).Theme.Should().Be(new WordThemeColor("accent2", "445566", "66", "80"));
            var readBefore = Snapshot(read);
            var effective = ParagraphStyleCascade.Resolve(read, read.Blocks.OfType<Paragraph>().Single());
            ThemeChannel(effective, kind, edited: true).ColorHex.Should().Be("#AABBCC");
            Snapshot(read).Should().Be(readBefore);
            source = read;
        }
    }

    private static WordParagraphColor ThemeChannel(ParagraphFormatting formatting, string kind, bool edited) => kind == "shading-theme"
        ? (edited ? formatting.Shading!.Background : formatting.Shading!.Foreground)!
        : (edited ? formatting.BorderDefinition!.Edges.Bottom : formatting.BorderDefinition!.Edges.Top)!.Color!;

    private static void AssertLiteralChannelXml(XElement defaults, string kind)
    {
        var shading = kind == "shading-theme";
        var edited = shading ? defaults.Element(W + "shd")! : defaults.Element(W + "pBdr")!.Element(W + "bottom")!;
        ((string?)edited.Attribute(W + (shading ? "fill" : "color"))).Should().Be("AABBCC");
        foreach (var name in shading ? new[] { "themeFill", "themeFillTint", "themeFillShade" } : new[] { "themeColor", "themeTint", "themeShade" })
            edited.Attribute(W + name).Should().BeNull();
        ((string?)edited.Attribute(Extension + "hint")).Should().Be("edited");
        var other = shading ? edited : defaults.Element(W + "pBdr")!.Element(W + "top")!;
        ((string?)other.Attribute(W + "color")).Should().Be("445566");
        ((string?)other.Attribute(W + "themeColor")).Should().Be("accent2");
        ((string?)other.Attribute(W + "themeTint")).Should().Be("66");
        ((string?)other.Attribute(W + "themeShade")).Should().Be("80");
        if (shading) ((string?)edited.Attribute(W + "val")).Should().Be("pct20");
        else
        {
            ((string?)defaults.Element(W + "pBdr")!.Attribute(Extension + "hint")).Should().Be("border-envelope");
            ((string?)other.Attribute(Extension + "hint")).Should().Be("other");
            ((string?)other.Attribute(W + "val")).Should().Be("double");
            ((string?)other.Attribute(W + "sz")).Should().Be("16");
            ((string?)edited.Attribute(W + "val")).Should().Be("single");
            ((string?)edited.Attribute(W + "sz")).Should().Be("8");
        }
    }

    [Fact]
    public void AProjectedLogicalIndentCanBeEditedWithoutDiscardingTheOtherAxisOrOpaqueMetadata()
    {
        var source = Native("<w:ind w:start=\"360\" w:end=\"720\" x:hint=\"retain\"/>");
        source.DefaultParagraph = source.DefaultParagraph with { IndentLeftPt = 42, IndentLeftIsSet = true };
        var before = Snapshot(source); var bytes = Write(source);
        var indentation = Defaults(bytes).Element(W + "ind")!;
        ((string?)indentation.Attribute(W + "start")).Should().Be("840");
        ((string?)indentation.Attribute(W + "end")).Should().Be("720");
        ((string?)indentation.Attribute(Extension + "hint")).Should().Be("retain");
        indentation.Attribute(W + "left").Should().BeNull();
        var read = Read(bytes);
        var effective = ParagraphStyleCascade.Resolve(read, read.Blocks.OfType<Paragraph>().Single());
        effective.IndentLeftPt.Should().Be(42); effective.IndentRightPt.Should().Be(36);
        Snapshot(source).Should().Be(before);
    }

    private static TextDocument Native(string properties)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            Put(zip, "word/styles.xml", $"<w:styles xmlns:w=\"{W}\" xmlns:x=\"{Extension}\" xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"><w:docDefaults mc:Ignorable=\"x\"><w:pPrDefault><w:pPr>{properties}</w:pPr></w:pPrDefault></w:docDefaults></w:styles>");
            Put(zip, "word/document.xml", $"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:r><w:t>unchanged body</w:t></w:r></w:p></w:body></w:document>");
        }
        return Read(output.ToArray());
    }
    private static XElement Defaults(byte[] bytes) => Xml(bytes, "word/styles.xml").Root!
        .Element(W + "docDefaults")!.Element(W + "pPrDefault")!.Element(W + "pPr")!;
    private static byte[] Write(TextDocument document) { using var stream = new MemoryStream(); DocxWriter.Write(document, stream); return stream.ToArray(); }
    private static TextDocument Read(byte[] bytes) { using var stream = new MemoryStream(bytes); return DocxReader.Read(stream); }
    private static XDocument Xml(byte[] bytes, string name)
    { using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read); using var stream = zip.GetEntry(name)!.Open(); return XDocument.Load(stream); }
    private static void Put(ZipArchive zip, string name, string xml)
    { using var stream = zip.CreateEntry(name).Open(); using var writer = new StreamWriter(stream, new UTF8Encoding(false)); writer.Write(xml); }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    {
        document.DefaultParagraph, Paragraphs = document.Blocks.OfType<Paragraph>().ToArray(),
        OriginalDefaults = document.Preserved.DocumentDefaults?.Original?.ToString(SaveOptions.DisableFormatting),
        DefaultProjection = document.Preserved.DocumentDefaults?.ParagraphProjection?.ToString(SaveOptions.DisableFormatting)
    });
}
