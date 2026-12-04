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
    public void EditingALiteralIsRefusedWhenAnUnprojectedAttributeStillControlsItsMeaning(string kind)
    {
        var source = Native(kind switch
        {
            "shading-theme" => "<w:shd w:val=\"clear\" w:fill=\"112233\" w:themeFill=\"accent1\"/>",
            "border-theme" => "<w:pBdr><w:bottom w:val=\"single\" w:sz=\"8\" w:color=\"112233\" w:themeColor=\"accent1\"/></w:pBdr>",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        });
        source.DefaultParagraph = kind switch
        {
            "shading-theme" => source.DefaultParagraph with { ShadingColorHex = "#AABBCC" },
            "border-theme" => source.DefaultParagraph with { Border = source.DefaultParagraph.Border! with { ColorHex = "#AABBCC" } },
            _ => source.DefaultParagraph with { IndentLeftPt = 42, IndentLeftIsSet = true }
        };
        var before = Snapshot(source); Action write = () => Write(source);
        write.Should().Throw<InvalidDataException>().WithMessage("*document-default property*");
        Snapshot(source).Should().Be(before);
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
