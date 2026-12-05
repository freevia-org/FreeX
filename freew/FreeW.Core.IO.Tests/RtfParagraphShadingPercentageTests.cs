using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FreeW.Core.IO.Tests;

public sealed class RtfParagraphShadingPercentageTests
{
    // Word's native ST_Shd names are not literal integer percentages. Microsoft documents pct12,
    // pct37, pct62 and pct87 as the corresponding fractional percentages:
    // https://learn.microsoft.com/en-us/openspecs/office_file_formats/ms-doc/3f7d0bde-4e59-4395-a6d6-a1242c577e3f
    // RTF shading is in hundredths of one percent, independently of its two colour-table channels:
    // https://latex2rtf.sourceforge.net/rtfspec_7.html (Paragraph Shading).
    [Theory]
    [InlineData("pct12", 1250)]
    [InlineData("pct37", 3750)]
    [InlineData("pct62", 6250)]
    [InlineData("pct87", 8750)]
    [InlineData("pct20", 2000)]
    [InlineData("clear", 0)]
    [InlineData("solid", 10000)]
    public void ExportUsesNativePatternMeaningRatherThanParsingItsTruncatedName(string token, int expected)
    {
        var paragraph = new Paragraph("SHADING_TARGET")
        {
            Formatting = new ParagraphFormatting
            {
                Shading = new ParagraphShading
                { PatternToken = token, Foreground = WordParagraphColor.Literal("112233"), Background = WordParagraphColor.Literal("DDEEFF") },
            },
        };
        var document = new TextDocument(); document.Blocks.Add(paragraph);
        var before = JsonSerializer.Serialize(paragraph);
        using var stream = new MemoryStream(); RtfWriter.Write(document, stream);
        var rtf = Encoding.ASCII.GetString(stream.ToArray());
        try
        {
            rtf.Should().Contain("SHADING_TARGET");
            rtf.Should().Contain(@"\red17\green34\blue51;").And.Contain(@"\red221\green238\blue255;");
            rtf.Should().MatchRegex(@"\\cfpat[1-9]\d*\b").And.MatchRegex(@"\\cbpat[1-9]\d*\b");
            var actual = Regex.Match(rtf, @"\\shading(?<value>\d+)\b");
            actual.Success.Should().BeTrue();
            int.Parse(actual.Groups["value"].Value, CultureInfo.InvariantCulture).Should().Be(expected,
                "the ST_Shd percentage alias denotes a fractional fill and RTF uses hundredths of a percent");
        }
        finally
        {
            JsonSerializer.Serialize(paragraph).Should().Be(before);
        }
    }
}
