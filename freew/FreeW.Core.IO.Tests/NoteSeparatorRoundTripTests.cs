using System.IO;
using System.Xml.Linq;
using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public class NoteSeparatorRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Fact]
    public void TextProjection_DistinguishesRuleBlankAndFormattedText()
    {
        string Separator(string content) => $"<w:footnote xmlns:w='{W}'><w:p>{content}</w:p></w:footnote>";
        NoteSeparatorReader.ReadText(Separator(new XElement(W + "r", new XElement(W + "separator")).ToString()))
            .Should().BeNull();
        NoteSeparatorReader.ReadText(Separator("")).Should().BeEmpty();
        var text = NoteSeparatorReader.ReadText(Separator(new XElement(W + "r",
            new XElement(W + "rPr", new XElement(W + "b")), new XElement(W + "t", "Divider")).ToString()));
        text!.Single().Runs.Single().Text.Should().Be("Divider");
        text!.Single().Runs.Single().Formatting.Bold.Should().BeTrue();
        NoteSeparatorReader.ReadText("<invalid").Should().BeNull();
    }

    [Fact]
    public void TextProjection_PreservesParagraphAndCharacterStyleIds()
    {
        var xml = $"<w:footnote xmlns:w='{W}'><w:p><w:pPr><w:pStyle w:val='DividerPara'/></w:pPr>"
            + "<w:r><w:rPr><w:rStyle w:val='DividerChar'/></w:rPr><w:t>Divider</w:t></w:r></w:p></w:footnote>";
        var paragraph = NoteSeparatorReader.ReadText(xml)!.Single();
        paragraph.StyleId.Should().Be("DividerPara");
        paragraph.Runs.Single().StyleId.Should().Be("DividerChar");
    }

    [Theory]
    [InlineData(false, "separator")]
    [InlineData(false, "continuationSeparator")]
    [InlineData(true, "separator")]
    [InlineData(true, "continuationSeparator")]
    public void AuthoredSeparatorFormattingSurvivesRoundTrip(bool endnote, string type)
    {
        var doc = new TextDocument();
        doc.Footnotes[1] = new Footnote(1, "Footnote");
        doc.Endnotes[1] = new Endnote(1, "Endnote");
        var name = endnote ? "endnote" : "footnote";
        var xml = new XElement(W + name, new XAttribute(W + "type", type), new XAttribute(W + "id", -1),
            new XElement(W + "p", new XElement(W + "r",
                new XElement(W + "rPr", new XElement(W + "color", new XAttribute(W + "val", "123456"))),
                new XElement(W + "t", "Custom separator"))));
        (endnote ? doc.EndnoteSeparators : doc.FootnoteSeparators)[type] = xml.ToString();

        using var stream = new MemoryStream();
        DocxWriter.Write(doc, stream);
        stream.Position = 0;
        var read = DocxReader.Read(stream);
        var preserved = XElement.Parse((endnote ? read.EndnoteSeparators : read.FootnoteSeparators)[type]);
        preserved.Descendants(W + "t").Single().Value.Should().Be("Custom separator");
        preserved.Descendants(W + "color").Single().Attribute(W + "val")!.Value.Should().Be("123456");
    }
}
