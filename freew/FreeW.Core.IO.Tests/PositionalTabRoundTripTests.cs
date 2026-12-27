using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class PositionalTabRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static MemoryStream WordHeaderWithTab(string alignment, string relativeTo, string leader)
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("Body"));
        document.Header = new HeaderFooter("Header");
        var stream = new MemoryStream();
        DocxWriter.Write(document, stream);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/header1.xml")!;
            XDocument header;
            using (var input = entry.Open())
                header = XDocument.Load(input);
            var paragraph = header.Descendants(W + "p").First();
            paragraph.Elements().Where(e => e.Name != W + "pPr").Remove();
            paragraph.Add(new XElement(W + "r",
                new XElement(W + "t", "before"),
                new XElement(W + "ptab", new XAttribute(W + "alignment", alignment),
                    new XAttribute(W + "relativeTo", relativeTo), new XAttribute(W + "leader", leader)),
                new XElement(W + "t", "after")));
            entry.Delete();
            using var output = zip.CreateEntry("word/header1.xml").Open();
            header.Save(output);
        }
        stream.Position = 0;
        return stream;
    }

    [Theory]
    [InlineData("left", "indent", "none", PositionalTabAlignment.Left, PositionalTabRelativeTo.Indent, TabLeader.None)]
    [InlineData("center", "margin", "dot", PositionalTabAlignment.Center, PositionalTabRelativeTo.Margin, TabLeader.Dots)]
    [InlineData("right", "margin", "hyphen", PositionalTabAlignment.Right, PositionalTabRelativeTo.Margin, TabLeader.Dashes)]
    [InlineData("right", "indent", "underscore", PositionalTabAlignment.Right, PositionalTabRelativeTo.Indent, TabLeader.Underline)]
    [InlineData("center", "indent", "middleDot", PositionalTabAlignment.Center, PositionalTabRelativeTo.Indent, TabLeader.MiddleDot)]
    public void WordHeader_PositionalTabSurvivesReadCloneAndSave(
        string alignment, string relativeTo, string leader, PositionalTabAlignment expectedAlignment,
        PositionalTabRelativeTo expectedRelativeTo, TabLeader expectedLeader)
    {
        using var source = WordHeaderWithTab(alignment, relativeTo, leader);
        var document = DocxReader.Read(source);
        var paragraph = document.Header!.Paragraphs.Single();
        Assert.Equal("before\tafter", paragraph.PlainText);
        var tabRun = Assert.Single(paragraph.Runs, r => r.PositionalTab is not null);
        Assert.Equal(new PositionalTab(expectedAlignment, expectedRelativeTo, expectedLeader), tabRun.PositionalTab);
        Assert.Equal(tabRun.PositionalTab, DocumentModelCloner.CloneRun(tabRun, RevisionClonePolicy.Preserve).PositionalTab);

        using var saved = new MemoryStream();
        DocxWriter.Write(document, saved);
        saved.Position = 0;
        using (var zip = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        using (var input = zip.GetEntry("word/header1.xml")!.Open())
        {
            var tab = Assert.Single(XDocument.Load(input).Descendants(W + "ptab"));
            Assert.Equal(alignment, tab.Attribute(W + "alignment")?.Value);
            Assert.Equal(relativeTo, tab.Attribute(W + "relativeTo")?.Value);
            Assert.Equal(leader, tab.Attribute(W + "leader")?.Value);
        }
        saved.Position = 0;
        var reopened = DocxReader.Read(saved).Header!.Paragraphs.Single();
        Assert.Equal("before\tafter", reopened.PlainText);
        Assert.Equal(tabRun.PositionalTab, Assert.Single(reopened.Runs, r => r.PositionalTab is not null).PositionalTab);
    }

    [Fact]
    public void OrdinaryTabs_AreWrittenAsWordTabs()
    {
        var document = new TextDocument();
        document.Blocks.Add(new Paragraph("a\tb\tc"));
        using var saved = new MemoryStream();
        DocxWriter.Write(document, saved);
        saved.Position = 0;
        using (var zip = new ZipArchive(saved, ZipArchiveMode.Read, leaveOpen: true))
        using (var input = zip.GetEntry("word/document.xml")!.Open())
        {
            var xml = XDocument.Load(input);
            Assert.Equal(2, xml.Descendants(W + "tab").Count());
            Assert.Empty(xml.Descendants(W + "ptab"));
        }
        saved.Position = 0;
        Assert.Equal("a\tb\tc", DocxReader.Read(saved).Paragraphs.Single().PlainText);
    }
}
