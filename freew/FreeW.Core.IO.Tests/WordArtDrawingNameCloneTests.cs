using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

public sealed class WordArtDrawingNameCloneTests
{
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";

    [Fact]
    public void DirectWarpedWordArtPublicCloneKeepsBothAuthoredNamesWithoutSharingMutableText()
    {
        var source = new WordArt("ORIGINAL", WordArtStyle.FillBlue, 18)
            { Warp = WordArtWarp.ArchUp, WidthPt = 90, HeightPt = 40 };
        using var buffer = new MemoryStream(); buffer.Write(Write(Document(source))); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/document.xml")!; XDocument xml;
            using (var input = entry.Open()) xml = XDocument.Load(input);
            xml.Descendants(Wp + "docPr").Single().SetAttributeValue("name", "Container Ω");
            xml.Descendants(Wps + "wsp").Single().AddFirst(new XElement(Wps + "cNvPr",
                new XAttribute("id", 901), new XAttribute("name", "Object Ж")));
            entry.Delete(); using var output = zip.CreateEntry("word/document.xml").Open(); xml.Save(output);
        }
        var originalBytes = buffer.ToArray(); AssertValid(originalBytes);
        using var inputDocument = new MemoryStream(originalBytes, writable: false);
        var imported = DocxFileAdapter.Docx().Load(inputDocument).Paragraphs.Single().Runs.Single().WordArt!;
        imported.Text.Should().Be("ORIGINAL"); imported.Warp.Should().Be(WordArtWarp.ArchUp);
        var clone = imported.Clone(); clone.Should().NotBeSameAs(imported); clone.Text = "CLONED";
        imported.Text.Should().Be("ORIGINAL");
        foreach (var item in new[] { (WordArt: imported, Text: "ORIGINAL"), (WordArt: clone, Text: "CLONED") })
        {
            var bytes = Write(Document(item.WordArt)); AssertValid(bytes);
            using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
            using var encoded = zip.GetEntry("word/document.xml")!.Open(); var xml = XDocument.Load(encoded);
            ((string?)xml.Descendants(Wp + "docPr").Single().Attribute("name")).Should().Be("Container Ω");
            ((string?)xml.Descendants(Wps + "cNvPr").Single().Attribute("name")).Should().Be("Object Ж");
            using var freshInput = new MemoryStream(bytes, writable: false);
            DocxFileAdapter.Docx().Load(freshInput).Paragraphs.Single().Runs.Single().WordArt!.Text.Should().Be(item.Text);
        }
    }
    [Fact]
    public void InvalidWordArtNameInEitherRoleRefusesBeforeChangingExistingOutput()
    {
        foreach (var names in new[] { new DrawingNonVisualNames("bad\0container", "object"), new DrawingNonVisualNames("container", "bad\0object") })
        {
            var wordArt = new WordArt("UNCHANGED", WordArtStyle.FillBlue, 18)
                { Warp = WordArtWarp.ArchUp, NonVisualNames = names };
            var document = Document(wordArt); var runs = document.Paragraphs.Single().Runs.ToArray();
            using var output = new MemoryStream(); output.Write([9, 8, 7]); output.Position = 1;
            Action write = () => DocxWriter.Write(document, output);
            write.Should().Throw<System.Xml.XmlException>(); output.ToArray().Should().Equal(9, 8, 7);
            wordArt.NonVisualNames.Should().BeSameAs(names); wordArt.Text.Should().Be("UNCHANGED");
            document.Paragraphs.Single().Runs.Should().Equal(runs);
        }
    }

    private static TextDocument Document(WordArt wordArt)
    {
        var document = new TextDocument(); document.Properties.Clear(); var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromWordArt(wordArt)); document.Blocks.Add(paragraph); return document;
    }
    private static byte[] Write(TextDocument document)
    { using var output = new MemoryStream(); DocxFileAdapter.Docx().Save(document, output); return output.ToArray(); }
    private static void AssertValid(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, writable: false); using var package = WordprocessingDocument.Open(input, false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error =>
            $"{error.Part?.Uri} {error.Path?.XPath}: {error.Description}").Should().BeEmpty();
    }
}
