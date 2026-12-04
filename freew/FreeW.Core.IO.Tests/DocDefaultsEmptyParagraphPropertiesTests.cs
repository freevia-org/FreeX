using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class DocDefaultsEmptyParagraphPropertiesTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingAndEmptyParagraphPropertiesKeepEquivalentRawOriginsAndUnpromotedSave(bool authoredDefaults)
    {
        using var input = new MemoryStream();
        using (var zip = new ZipArchive(input, ZipArchiveMode.Create, leaveOpen: true))
        {
            var defaults = authoredDefaults ? """
                <w:docDefaults><w:pPrDefault><w:pPr><w:keepNext/><w:widowControl w:val="0"/>
                  <w:suppressLineNumbers/><w:pBdr><w:bottom w:val="single" w:sz="8" w:color="123456"/></w:pBdr>
                  <w:shd w:fill="DDEEFF"/><w:tabs><w:tab w:val="left" w:pos="240"/></w:tabs>
                  <w:suppressAutoHyphens/><w:bidi/><w:spacing w:before="80" w:after="120" w:line="300" w:lineRule="exact"/>
                  <w:ind w:left="360" w:right="480" w:hanging="120"/><w:jc w:val="center"/><w:outlineLvl w:val="2"/>
                </w:pPr></w:pPrDefault></w:docDefaults>
                """ : string.Empty;
            Put(zip, "word/styles.xml", $"<w:styles xmlns:w=\"{W}\">{defaults}</w:styles>");
            Put(zip, "word/document.xml", $"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:r><w:t>MISSING</w:t></w:r></w:p><w:p><w:pPr/><w:r><w:t>EMPTY</w:t></w:r></w:p></w:body></w:document>");
        }
        input.Position = 0; var document = DocxReader.Read(input); var paragraphs = document.Blocks.OfType<Paragraph>().ToArray();
        paragraphs.Should().HaveCount(2);
        paragraphs[0].Formatting.Should().BeEquivalentTo(paragraphs[1].Formatting);
        foreach (var paragraph in paragraphs)
        {
            var raw = paragraph.Formatting;
            raw.OutlineLevel.Should().BeNull(); raw.AlignmentIsSet.Should().BeFalse();
            raw.IndentLeftIsSet.Should().BeFalse(); raw.IndentRightIsSet.Should().BeFalse(); raw.FirstLineIndentIsSet.Should().BeFalse();
            raw.WidowControlIsSet.Should().BeFalse(); raw.SuppressAutoHyphensIsSet.Should().BeFalse(); raw.SuppressLineNumbersIsSet.Should().BeFalse();
            raw.Border.Should().BeNull(); raw.ShadingColorHex.Should().BeNull(); raw.TabStops.Should().BeEmpty(); raw.Rtl.Should().BeFalse();
            raw.SpaceBeforeIsSet.Should().BeFalse(); raw.SpaceAfterIsSet.Should().BeFalse(); raw.LineSpacingIsSet.Should().BeFalse();
            if (authoredDefaults)
            {
                raw.SpaceBeforePt.Should().Be(4); raw.SpaceAfterPt.Should().Be(6); raw.LineHeightPt.Should().Be(15);
                var effective = ParagraphStyleCascade.Resolve(document, paragraph);
                effective.Alignment.Should().Be(TextAlignment.Center); effective.IndentLeftPt.Should().Be(18);
                effective.Rtl.Should().BeTrue(); effective.WidowControlIsSet.Should().BeTrue();
                effective.OutlineLevel.Should().Be(2);
            }
        }
        if (authoredDefaults)
        {
            document.DefaultParagraph.IndentLeftIsSet.Should().BeTrue(); document.DefaultParagraph.IndentLeftPt.Should().Be(18);
            document.DefaultParagraph.OutlineLevel.Should().Be(2); document.DefaultParagraph.Rtl.Should().BeTrue();
        }
        var before = Snapshot(document); using var output = new MemoryStream(); DocxWriter.Write(document, output);
        Snapshot(document).Should().Be(before); output.Position = 0;
        using var written = new ZipArchive(output, ZipArchiveMode.Read);
        using var part = written.GetEntry("word/document.xml")!.Open();
        XDocument.Load(part).Descendants(W + "pPr").SelectMany(pPr => pPr.Elements()).Should().BeEmpty();
    }

    private static void Put(ZipArchive zip, string name, string xml)
    { using var stream = zip.CreateEntry(name).Open(); using var writer = new StreamWriter(stream, new UTF8Encoding(false)); writer.Write(xml); }
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
        { document.DefaultParagraph, Paragraphs = document.Blocks.OfType<Paragraph>().ToArray() });
}
