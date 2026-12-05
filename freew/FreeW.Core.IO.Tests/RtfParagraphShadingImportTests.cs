using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class RtfParagraphShadingImportTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    // Independent standards-derived RTF, not output of RtfWriter or a Microsoft Word export.
    // Native token meanings: https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-doc/3f7d0bde-4e59-4395-a6d6-a1242c577e3f
    // RTF shadingN (hundredths of one percent), cfpat and cbpat: https://latex2rtf.sourceforge.net/rtfspec_7.html
    [Theory]
    [InlineData(0, "clear")]
    [InlineData(500, "pct5")]
    [InlineData(1000, "pct10")]
    [InlineData(1250, "pct12")]
    [InlineData(1500, "pct15")]
    [InlineData(2000, "pct20")]
    [InlineData(2500, "pct25")]
    [InlineData(3000, "pct30")]
    [InlineData(3500, "pct35")]
    [InlineData(3750, "pct37")]
    [InlineData(4000, "pct40")]
    [InlineData(4500, "pct45")]
    [InlineData(5000, "pct50")]
    [InlineData(5500, "pct55")]
    [InlineData(6000, "pct60")]
    [InlineData(6250, "pct62")]
    [InlineData(6500, "pct65")]
    [InlineData(7000, "pct70")]
    [InlineData(7500, "pct75")]
    [InlineData(8000, "pct80")]
    [InlineData(8500, "pct85")]
    [InlineData(8750, "pct87")]
    [InlineData(9000, "pct90")]
    [InlineData(9500, "pct95")]
    [InlineData(10000, "solid")]
    public void ImportRetainsEveryNativePercentageAndBothChannelsThroughNativeAndRtfSave(int amount, string token)
    {
        var document = Read(Header + @"\pard\shading" + amount.ToString(CultureInfo.InvariantCulture)
            + @"\cfpat1\cbpat2 TARGET\par}");
        var paragraph = document.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "TARGET");
        AssertShading(paragraph, token, "#112233", "#DDEEFF");
        paragraph.Runs.Should().OnlyContain(run => run.Formatting.HighlightColorHex == null,
            "paragraph shading does not author character highlights");
        var before = JsonSerializer.Serialize(paragraph);

        using var native = new MemoryStream(); DocxWriter.Write(document, native);
        native.Position = 0;
        using (var zip = new ZipArchive(native, ZipArchiveMode.Read, leaveOpen: true))
        using (var xml = zip.GetEntry("word/document.xml")!.Open())
        {
            var shading = XDocument.Load(xml).Descendants(W + "p").Single().Element(W + "pPr")!.Element(W + "shd")!;
            ((string?)shading.Attribute(W + "val")).Should().Be(token);
            ((string?)shading.Attribute(W + "color")).Should().Be("112233");
            ((string?)shading.Attribute(W + "fill")).Should().Be("DDEEFF");
        }
        using var exported = new MemoryStream(); RtfWriter.Write(document, exported);
        var rtf = Encoding.ASCII.GetString(exported.ToArray());
        var actual = Regex.Match(rtf, @"\\shading(?<value>\d+)\b");
        actual.Success.Should().BeTrue();
        int.Parse(actual.Groups["value"].Value, CultureInfo.InvariantCulture).Should().Be(amount);
        JsonSerializer.Serialize(paragraph).Should().Be(before);
    }

    [Fact]
    public void AutomaticZeroFillRemainsAnExplicitOverrideAndPardResetsItForTheNextParagraph()
    {
        var document = Read(Header + @"\pard\shading1250\cfpat1\cbpat2 {\highlight3 SEED}\par"
            + @"\pard\shading0\cfpat0\cbpat0 OFF\par\pard PLAIN\par}");
        var off = document.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "OFF");
        var plain = document.Blocks.OfType<Paragraph>().Single(p => p.PlainText == "PLAIN");
        off.Formatting.Shading.Should().NotBeNull();
        off.Formatting.Shading!.PatternToken.Should().Be("clear");
        off.Formatting.Shading.Foreground!.LiteralToken.Should().Be("auto");
        off.Formatting.Shading.Background!.LiteralToken.Should().Be("auto");
        plain.Formatting.Shading.Should().BeNull();
        off.Runs.Concat(plain.Runs).Should().OnlyContain(run => run.Formatting.HighlightColorHex == null);
        document.DefaultParagraph = new ParagraphFormatting
        { Shading = new() { PatternToken = "pct20", Foreground = WordParagraphColor.Literal("ABCDEF"), Background = WordParagraphColor.Literal("FEDCBA") } };
        var effective = ParagraphStyleCascade.Resolve(document, off).Shading!;
        effective.PatternToken.Should().Be("clear");
        effective.Foreground!.ColorHex.Should().BeNull(); effective.Background!.ColorHex.Should().BeNull();
        ParagraphStyleCascade.Resolve(document, plain).Shading!.PatternToken.Should().Be("pct20");
    }

    [Fact]
    public void PercentageAndColorChannelsFollowRtfGroupScopeWithoutLeakingAcrossPard()
    {
        var document = Read(Header + @"\pard\shading1250\cfpat1\cbpat2 OUTER\par"
            + @"{\pard\shading8750\cfpat2\cbpat1 INNER\par}AFTER\par\pard RESET\par}");
        var paragraphs = document.Blocks.OfType<Paragraph>().ToArray();
        paragraphs.Select(p => p.PlainText).Should().Equal("OUTER", "INNER", "AFTER", "RESET");
        AssertShading(paragraphs[0], "pct12", "#112233", "#DDEEFF");
        AssertShading(paragraphs[1], "pct87", "#DDEEFF", "#112233");
        AssertShading(paragraphs[2], "pct12", "#112233", "#DDEEFF");
        paragraphs[3].Formatting.Shading.Should().BeNull();
    }

    private const string Header = @"{\rtf1\ansi{\colortbl;\red17\green34\blue51;\red221\green238\blue255;\red255\green255\blue0;}";
    private static TextDocument Read(string rtf)
    { using var stream = new MemoryStream(Encoding.ASCII.GetBytes(rtf)); return RtfReader.Read(stream); }
    private static void AssertShading(Paragraph paragraph, string token, string foreground, string background)
    {
        paragraph.Formatting.Shading.Should().NotBeNull();
        paragraph.Formatting.Shading!.PatternToken.Should().Be(token);
        paragraph.Formatting.Shading.Foreground!.ColorHex.Should().Be(foreground);
        paragraph.Formatting.Shading.Background!.ColorHex.Should().Be(background);
    }
}
