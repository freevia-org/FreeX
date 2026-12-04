using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class ParagraphLogicalIndentRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    public void PhysicalEditUsesInheritedStyleDirectionInBodyFootnoteAndEndnote(int story)
    {
        var document = new TextDocument();
        document.Styles.Add("Rtl", new DocumentStyle { Id = "Rtl", Name = "Rtl",
            Paragraph = ParagraphFormatting.Default with { Rtl = true, RtlIsSet = true } });
        var paragraph = new Paragraph("source") { StyleId = "Rtl", Formatting = ParagraphFormatting.Default with
        {
            LogicalIndents = new(18, 36), IndentLeftPt = 18, IndentRightPt = 36,
            IndentLeftIsSet = true, IndentRightIsSet = true,
        } };
        if (story == 0) document.Blocks.Add(paragraph);
        else
        {
            var body = new Paragraph("anchor");
            if (story is 1 or 2) body.Runs.Add(story == 1 ? Run.FootnoteReference(47) : Run.EndnoteReference(47));
            if (story == 3)
            {
                var shape = new Shape(ShapeKind.TextBox, 180, 72); shape.TextParagraphs.Add(paragraph);
                body.Runs.Add(new Run(string.Empty) { Shape = shape });
            }
            if (story == 4) document.Header = HeaderFooter.FromOrderedBlocks([paragraph]);
            document.Blocks.Add(body);
            if (story == 1) document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [paragraph]);
            else if (story == 2) document.Endnotes[47] = Endnote.FromOrderedBlocks(47, [paragraph]);
        }
        paragraph.Formatting = paragraph.Formatting with { IndentLeftPt = 42 };
        var before = paragraph.Formatting;
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream);
        using (var zip = new ZipArchive(new MemoryStream(stream.ToArray()), ZipArchiveMode.Read))
        {
            var part = story is 0 or 3 ? "word/document.xml" : story == 1 ? "word/footnotes.xml" : story == 2 ? "word/endnotes.xml" : "word/header1.xml";
            using var input = zip.GetEntry(part)!.Open();
            var indent = XDocument.Load(input).Descendants(W + "ind").Single();
            ((string?)indent.Attribute(W + "start")).Should().Be("360");
            ((string?)indent.Attribute(W + "end")).Should().Be("840");
        }
        stream.Position = 0; var read = DocxReader.Read(stream);
        var actual = story switch
        {
            0 => (Paragraph)read.Blocks[0],
            1 => read.Footnotes[47].Content.Single(),
            2 => read.Endnotes[47].Content.Single(),
            3 => ((Paragraph)read.Blocks[0]).Runs.Single(run => run.Shape is not null).Shape!.TextParagraphs.Single(),
            _ => read.Header!.Paragraphs.Single(),
        };
        var effective = ParagraphStyleCascade.Resolve(read, actual);
        effective.Rtl.Should().BeTrue(); effective.IndentLeftPt.Should().Be(42); effective.IndentRightPt.Should().Be(18);
        paragraph.Formatting.Should().BeSameAs(before);
    }

    [Fact]
    public void DirectBidiOffRemainsAuthoredAndOverridesAnRtlStyleAfterSave()
    {
        var document = new TextDocument();
        document.Styles.Add("Rtl", new DocumentStyle { Id = "Rtl", Name = "Rtl",
            Paragraph = ParagraphFormatting.Default with { Rtl = true, RtlIsSet = true } });
        document.Blocks.Add(new Paragraph("source") { StyleId = "Rtl",
            Formatting = ParagraphFormatting.Default with { Rtl = false, RtlIsSet = true } });
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        var read = DocxReader.Read(stream); var actual = (Paragraph)read.Blocks[0];
        actual.Formatting.RtlIsSet.Should().BeTrue(); actual.Formatting.Rtl.Should().BeFalse();
        read.Styles["Rtl"].Paragraph.Rtl.Should().BeTrue();
        ParagraphStyleCascade.Resolve(read, actual).Rtl.Should().BeFalse();
    }
}
