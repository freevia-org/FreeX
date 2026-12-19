using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public class ExplicitParagraphSpacingRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData("before", "0")]
    [InlineData("after", "0")]
    [InlineData("line", "276")]
    public void ImportedExplicitDefault_PreservesOnlyAuthoredSpacingAxis(string axis, string value)
    {
        using var source = new MemoryStream();
        DocxWriter.Write(TextDocument.CreateEmpty(), source);
        using (var zip = new ZipArchive(source, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/document.xml")!;
            XDocument xml;
            using (var input = entry.Open())
                xml = XDocument.Load(input);
            var properties = xml.Descendants(W + "p").First().Element(W + "pPr");
            if (properties is null)
            {
                properties = new XElement(W + "pPr");
                xml.Descendants(W + "p").First().AddFirst(properties);
            }
            properties.Element(W + "spacing")?.Remove();
            properties.Add(new XElement(W + "spacing", new XAttribute(W + axis, value)));
            entry.Delete();
            using var output = zip.CreateEntry("word/document.xml").Open();
            xml.Save(output);
        }

        source.Position = 0;
        var document = DocxReader.Read(source);
        using var saved = new MemoryStream();
        DocxWriter.Write(document, saved);
        saved.Position = 0;
        using (var zip = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        using (var input = zip.GetEntry("word/document.xml")!.Open())
        {
            var spacing = XDocument.Load(input).Descendants(W + "p").First()
                .Element(W + "pPr")!.Element(W + "spacing")!;
            Assert.Equal(value, spacing.Attribute(W + axis)?.Value);
            foreach (var other in new[] { "before", "after", "line" }.Where(name => name != axis))
                Assert.Null(spacing.Attribute(W + other));
        }

        saved.Position = 0;
        var formatting = DocxReader.Read(saved).Blocks.OfType<Paragraph>().First().Formatting;
        Assert.Equal(axis == "before", formatting.SpaceBeforeIsSet);
        Assert.Equal(axis == "after", formatting.SpaceAfterIsSet);
        Assert.Equal(axis == "line", formatting.LineSpacingIsSet);
    }
}
