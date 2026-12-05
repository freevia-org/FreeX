using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class RtfParagraphShadingHatchTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    // Independent standards-derived crosswalk, not RtfWriter output or Word-native pixel evidence.
    // Microsoft Ipat explicitly maps ipat[Dk]ForeDiag to [thin]reverseDiagStripe and
    // ipat[Dk]BackDiag to [thin]diagStripe (and distinguishes dark from thin for all six shapes):
    // https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-doc/3f7d0bde-4e59-4395-a6d6-a1242c577e3f
    // Microsoft-authored RTF paragraph shading defines forward diagonals as backslashes and backward
    // diagonals as slashes: https://latex2rtf.sourceforge.net/rtfspec_7.html (Paragraph Shading).
    // Native ECMA mask examples independently confirm the direction, without specifying pixel grain:
    // https://c-rex.net/samples/ooxml/e1/part4/OOXML_P4_DOCX_ST_Shd_topic_ID0ELVN3.html
    public static IEnumerable<object[]> Hatches()
    {
        yield return ["horzStripe", "bgdkhoriz"];
        yield return ["vertStripe", "bgdkvert"];
        yield return ["reverseDiagStripe", "bgdkfdiag"];
        yield return ["diagStripe", "bgdkbdiag"];
        yield return ["horzCross", "bgdkcross"];
        yield return ["diagCross", "bgdkdcross"];
        yield return ["thinHorzStripe", "bghoriz"];
        yield return ["thinVertStripe", "bgvert"];
        yield return ["thinReverseDiagStripe", "bgfdiag"];
        yield return ["thinDiagStripe", "bgbdiag"];
        yield return ["thinHorzCross", "bgcross"];
        yield return ["thinDiagCross", "bgdcross"];
    }

    [Theory]
    [MemberData(nameof(Hatches))]
    public void ExportWritesTheNativeHatchAndEffectiveColorChannelsWithoutChangingSource(string token, string control)
    {
        var document = new TextDocument();
        document.Theme = document.Theme with
        { ColorScheme = document.Theme.ColorScheme with { Accent1 = "112233", Accent2 = "DDEEFF" } };
        var paragraph = new Paragraph("EXPORT_HATCH")
        {
            Formatting = new ParagraphFormatting
            {
                Shading = new() { PatternToken = token,
                    Foreground = WordParagraphColor.FromTheme(new("accent1", "010203")),
                    Background = WordParagraphColor.FromTheme(new("accent2", "040506")) },
            },
        };
        paragraph.Runs.Single().Formatting = RunFormatting.Default with { HighlightColorHex = "#FFFF00" };
        document.Blocks.Add(paragraph);
        var before = Snapshot(document);
        var effective = ParagraphStyleCascade.Resolve(document, paragraph).Shading!;
        effective.Foreground!.ColorHex.Should().Be("#112233"); effective.Background!.ColorHex.Should().Be("#DDEEFF");
        paragraph.Formatting.Shading!.Foreground!.ColorHex.Should().Be("#010203");
        paragraph.Formatting.Shading.Background!.ColorHex.Should().Be("#040506");
        try
        {
            var rtf = Write(document);
            rtf.Should().Contain("EXPORT_HATCH");
            rtf.Should().Contain(@"\red17\green34\blue51;").And.Contain(@"\red221\green238\blue255;");
            ColorFor(rtf, "highlight").Should().Be("#FFFF00");
            AssertControl(rtf, control);
            ColorFor(rtf, "cfpat").Should().Be("#112233"); ColorFor(rtf, "cbpat").Should().Be("#DDEEFF");
            rtf.Should().NotMatchRegex(@"\\shading\d+\b", "a hatch is not a percentage or solid-fill approximation");
        }
        finally { Snapshot(document).Should().Be(before); }
    }

    [Theory]
    [MemberData(nameof(Hatches))]
    public void IndependentImportKeepsExactHatchAndBothChannelsThroughNativeAndRtfSave(string token, string control)
    {
        var document = Read(Header + @"\pard\" + control + @"\cfpat1\cbpat2 {\highlight3 TARGET}\par}");
        var paragraph = document.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "TARGET");
        paragraph.Runs.Single().Formatting.HighlightColorHex.Should().Be("#FFFF00");
        AssertShading(paragraph, token, "#112233", "#DDEEFF");
        var before = Snapshot(document);
        using var native = new MemoryStream(); DocxWriter.Write(document, native); native.Position = 0;
        using (var zip = new ZipArchive(native, ZipArchiveMode.Read, leaveOpen: true))
        using (var input = zip.GetEntry("word/document.xml")!.Open())
        {
            var shading = XDocument.Load(input).Descendants(W + "p").Single().Element(W + "pPr")!.Element(W + "shd")!;
            ((string?)shading.Attribute(W + "val")).Should().Be(token);
            ((string?)shading.Attribute(W + "color")).Should().Be("112233");
            ((string?)shading.Attribute(W + "fill")).Should().Be("DDEEFF");
        }
        var rtf = Write(document); AssertControl(rtf, control);
        ColorFor(rtf, "cfpat").Should().Be("#112233"); ColorFor(rtf, "cbpat").Should().Be("#DDEEFF");
        Snapshot(document).Should().Be(before);
    }

    [Fact]
    public void HatchShapeThicknessAndBothChannelsFollowGroupScopeAndParagraphReset()
    {
        var document = Read(Header + @"\pard\bgfdiag\cfpat1\cbpat2 OUTER\par"
            + @"{\pard\bgdkbdiag\cfpat2\cbpat1 INNER\par}AFTER\par\pard RESET\par}");
        var paragraphs = document.Blocks.OfType<Paragraph>().ToArray();
        paragraphs.Select(p => p.PlainText).Should().Equal("OUTER", "INNER", "AFTER", "RESET");
        AssertShading(paragraphs[0], "thinReverseDiagStripe", "#112233", "#DDEEFF");
        AssertShading(paragraphs[1], "diagStripe", "#DDEEFF", "#112233");
        AssertShading(paragraphs[2], "thinReverseDiagStripe", "#112233", "#DDEEFF");
        paragraphs[3].Formatting.Shading.Should().BeNull();
    }

    [Fact]
    public void ExplicitAutomaticZeroClearsHatchWhilePardRemovesTheOverride()
    {
        var document = Read(Header + @"\pard\bghoriz\cfpat1\cbpat2 HATCH\par"
            + @"\pard\shading0\cfpat0\cbpat0 OFF\par\pard PLAIN\par}");
        var paragraphs = document.Blocks.OfType<Paragraph>().ToArray();
        paragraphs.Select(p => p.PlainText).Should().Equal("HATCH", "OFF", "PLAIN");
        AssertShading(paragraphs[0], "thinHorzStripe", "#112233", "#DDEEFF");
        var off = paragraphs[1]; off.Formatting.Shading!.PatternToken.Should().Be("clear");
        off.Formatting.Shading.Foreground!.LiteralToken.Should().Be("auto");
        off.Formatting.Shading.Background!.LiteralToken.Should().Be("auto");
        paragraphs[2].Formatting.Shading.Should().BeNull();
        document.DefaultParagraph = new ParagraphFormatting
        { Shading = new() { PatternToken = "diagCross", Foreground = WordParagraphColor.Literal("123456"), Background = WordParagraphColor.Literal("ABCDEF") } };
        var effective = ParagraphStyleCascade.Resolve(document, off).Shading!;
        effective.PatternToken.Should().Be("clear");
        effective.Foreground!.ColorHex.Should().BeNull(); effective.Background!.ColorHex.Should().BeNull();
        ParagraphStyleCascade.Resolve(document, paragraphs[2]).Shading!.PatternToken.Should().Be("diagCross");
    }

    private const string Header = @"{\rtf1\ansi{\colortbl;\red17\green34\blue51;\red221\green238\blue255;\red255\green255\blue0;}";
    private static TextDocument Read(string rtf)
    { using var stream = new MemoryStream(Encoding.ASCII.GetBytes(rtf)); return RtfReader.Read(stream); }
    private static string Write(TextDocument document)
    { using var stream = new MemoryStream(); RtfWriter.Write(document, stream); return Encoding.ASCII.GetString(stream.ToArray()); }
    private static void AssertShading(Paragraph paragraph, string token, string foreground, string background)
    {
        paragraph.Formatting.Shading.Should().NotBeNull(); paragraph.Formatting.Shading!.PatternToken.Should().Be(token);
        paragraph.Formatting.Shading.Foreground!.ColorHex.Should().Be(foreground);
        paragraph.Formatting.Shading.Background!.ColorHex.Should().Be(background);
    }
    private static void AssertControl(string rtf, string control) => rtf.Should().MatchRegex(@"\\" + control + @"\b");
    private static string ColorFor(string rtf, string control)
    {
        var table = Regex.Match(rtf, @"\{\\colortbl(?<table>[^{}]*)\}").Groups["table"].Value;
        var entries = table.Split(';'); var reference = Regex.Match(rtf, @"\\" + control + @"(?<index>\d+)\b");
        reference.Success.Should().BeTrue();
        var index = int.Parse(reference.Groups["index"].Value, CultureInfo.InvariantCulture);
        index.Should().BeInRange(1, entries.Length - 1);
        var channels = Regex.Match(entries[index], @"\\red(?<r>\d+)\\green(?<g>\d+)\\blue(?<b>\d+)");
        channels.Success.Should().BeTrue();
        return "#" + string.Concat(new[] { "r", "g", "b" }.Select(channel =>
            int.Parse(channels.Groups[channel].Value, CultureInfo.InvariantCulture).ToString("X2", CultureInfo.InvariantCulture)));
    }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { document.DefaultParagraph, document.Theme, document.Styles, Blocks = document.Blocks.Cast<object>().ToArray() });
}
