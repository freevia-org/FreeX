using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

public sealed class HeaderFooterDrawingIdTests
{
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAACklEQVR4nGMAAQAABQABDQottAAAAABJRU5ErkJggg==");

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ModeledImageShapeGroupAndWordArtHaveDisjointPartLocalDrawingIds(bool footer)
    {
        var paragraph = new Paragraph(); paragraph.Runs.Add(Run.FromImage(new InlineImage(Png.ToArray(), 16, 12)));
        var shape = new Shape(ShapeKind.TextBox, 90, 40); shape.TextParagraphs.Add(new Paragraph("SHAPE"));
        paragraph.Runs.Add(Run.FromShape(shape));
        var group = new DrawingGroup(); group.Children.Add(new Shape(ShapeKind.Rectangle, 16, 12)); group.ChildOffsets.Add((0, 0));
        group.Children.Add(new Shape(ShapeKind.Ellipse, 16, 12)); group.ChildOffsets.Add((30, 0));
        paragraph.Runs.Add(Run.FromDrawingGroup(group)); paragraph.Runs.Add(Run.FromWordArt(WordArt.Create("WORDART", WordArtStyle.FillBlue, 18)));
        var document = Create(footer, paragraph); var sources = paragraph.Runs.ToArray();
        var bytes = Write(document); AssertValid(bytes);
        var ids = DrawingIds(bytes, footer); ids.Should().HaveCount(4); ids.Distinct().Should().HaveCount(4);
        ids[0].Should().Be(1); ids.Skip(1).Should().OnlyContain(value => value > 1, "modeled drawings start after image IDs");
        paragraph.Runs.Should().Equal(sources); AssertValid(Write(document));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void OrdinaryImageDrawingIdsKeepTheirExistingAllocationOrder(bool footer)
    {
        var paragraph = new Paragraph(); paragraph.Runs.Add(Run.FromImage(new InlineImage(Png.ToArray(), 16, 12)));
        paragraph.Runs.Add(Run.FromImage(new InlineImage(Png.ToArray(), 24, 18)));
        var bytes = Write(Create(footer, paragraph)); AssertValid(bytes); DrawingIds(bytes, footer).Should().Equal(1, 2);
    }
    private static TextDocument Create(bool footer, Paragraph paragraph)
    {
        var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY"));
        var story = new HeaderFooter { Paragraphs = { paragraph } }; if (footer) document.Footer = story; else document.Header = story; return document;
    }
    private static byte[] Write(TextDocument document)
    { using var output = new MemoryStream(); DocxFileAdapter.Docx().Save(document, output); return output.ToArray(); }
    private static int[] DrawingIds(byte[] bytes, bool footer)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        using var input = zip.GetEntry(footer ? "word/footer1.xml" : "word/header1.xml")!.Open();
        return XDocument.Load(input).Descendants(Wp + "docPr").Select(element => (int)element.Attribute("id")!).ToArray();
    }
    private static void AssertValid(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, writable: false); using var package = WordprocessingDocument.Open(input, false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error =>
            $"{error.Part?.Uri} {error.Path?.XPath}: {error.Description}").Should().BeEmpty();
    }
}
