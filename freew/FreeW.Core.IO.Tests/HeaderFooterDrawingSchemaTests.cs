using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

public sealed class HeaderFooterDrawingSchemaTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Wpg = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";
    private static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void NestedWordGroupsEmitGrpSpAndFreshReadRetainsBothTransforms(bool footer)
    {
        var bytes = Write(Nested(footer)); AssertValid(bytes); AssertGroupXml(bytes, footer);
        var read = Read(bytes); AssertGroups(read, footer);
        var saved = Write(read); AssertValid(saved); AssertGroupXml(saved, footer); AssertGroups(Read(saved), footer);
    }

    [Fact]
    public void LegacyNestedWgpRemainsReadableButResavesAsValidGrpSp()
    {
        var valid = Write(Nested(false)); AssertValid(valid);
        using var buffer = new MemoryStream(); buffer.Write(valid); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/header1.xml")!; XDocument xml;
            using (var input = entry.Open()) xml = XDocument.Load(input);
            foreach (var nested in xml.Descendants(Wpg + "grpSp")) nested.Name = Wpg + "wgp";
            entry.Delete(); using var output = zip.CreateEntry("word/header1.xml").Open(); xml.Save(output);
        }
        // Deliberate compatibility input from the old producer; do not call it schema-valid Word markup.
        var read = Read(buffer.ToArray()); AssertGroups(read, false);
        var rewritten = Write(read); AssertValid(rewritten); AssertGroupXml(rewritten, false);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void CroppedPictureEmitsSourceRectangleBeforeStretchAndKeepsItsValues(bool footer)
    {
        var document = Base(); var paragraph = new Paragraph();
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAACklEQVR4nGMAAQAABQABDQottAAAAABJRU5ErkJggg==");
        paragraph.Runs.Add(Run.FromImage(new InlineImage(bytes, 24, 18)
            { CropLeft = .1, CropRight = .05, CropTop = .2, RotationAngle = 13.25, FlipH = true }));
        Put(document, footer, paragraph);
        var written = Write(document); AssertValid(written); AssertCrop(written, footer);
        var read = Read(written); var image = Story(read, footer).Paragraphs[0].Runs[0].Image!;
        image.Bytes.Should().Equal(bytes); image.CropLeft.Should().Be(.1); image.CropRight.Should().Be(.05); image.CropTop.Should().Be(.2);
        image.RotationAngle.Should().Be(13.25); image.FlipH.Should().BeTrue();
        var saved = Write(read); AssertValid(saved); AssertCrop(saved, footer);
    }
    private static TextDocument Nested(bool footer)
    {
        var shape = new Shape(ShapeKind.TextBox, 70, 30); shape.TextParagraphs.Add(new Paragraph("NESTED_TEXT"));
        var inner = new DrawingGroup { WidthPt = 100, HeightPt = 50, RotationAngle = 15, FlipH = true };
        inner.Children.Add(shape); inner.ChildOffsets.Add((4, 6));
        inner.Children.Add(new Shape(ShapeKind.Rectangle, 12, 12)); inner.ChildOffsets.Add((80, 0));
        var outer = new DrawingGroup { WidthPt = 200, HeightPt = 90, RotationAngle = -10, FlipV = true };
        outer.Children.Add(inner); outer.ChildOffsets.Add((8, 12));
        outer.Children.Add(new Shape(ShapeKind.Rectangle, 16, 16)); outer.ChildOffsets.Add((170, 0));
        var paragraph = new Paragraph(); paragraph.Runs.Add(Run.FromDrawingGroup(outer));
        var document = Base(); Put(document, footer, paragraph); return document;
    }
    private static void AssertGroups(TextDocument document, bool footer)
    {
        var outer = Story(document, footer).Paragraphs[0].Runs[0].DrawingGroup!;
        outer.Children.Should().HaveCount(2); outer.RotationAngle.Should().Be(-10); outer.FlipV.Should().BeTrue();
        var inner = outer.Children[0].Should().BeOfType<DrawingGroup>().Subject;
        inner.WidthPt.Should().BeApproximately(100, .001); inner.HeightPt.Should().BeApproximately(50, .001);
        inner.RotationAngle.Should().Be(15); inner.FlipH.Should().BeTrue(); inner.Children.Should().HaveCount(2);
        outer.ChildOffsets[0].X.Should().BeApproximately(8, .001); outer.ChildOffsets[0].Y.Should().BeApproximately(12, .001);
        inner.Children[0].Should().BeOfType<Shape>().Which.PlainText.Should().Be("NESTED_TEXT");
    }
    private static void AssertGroupXml(byte[] bytes, bool footer)
    { var xml = Xml(bytes, footer); xml.Descendants(Wpg + "wgp").Should().ContainSingle(); xml.Descendants(Wpg + "grpSp").Should().ContainSingle(); }
    private static void AssertCrop(byte[] bytes, bool footer)
    {
        var fill = Xml(bytes, footer).Descendants(Pic + "blipFill").Single();
        fill.Elements().Select(element => element.Name).Should().Equal(A + "blip", A + "srcRect", A + "stretch");
        var crop = fill.Element(A + "srcRect")!;
        ((string?)crop.Attribute("l")).Should().Be("10000"); ((string?)crop.Attribute("r")).Should().Be("5000");
        ((string?)crop.Attribute("t")).Should().Be("20000");
    }
    private static TextDocument Base() { var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY")); return document; }
    private static HeaderFooter Story(TextDocument document, bool footer) => (footer ? document.Footer : document.Header)!;
    private static void Put(TextDocument document, bool footer, Paragraph paragraph)
    { var story = new HeaderFooter { Paragraphs = { paragraph } }; if (footer) document.Footer = story; else document.Header = story; }
    private static byte[] Write(TextDocument document) { using var output = new MemoryStream(); DocxFileAdapter.Docx().Save(document, output); return output.ToArray(); }
    private static TextDocument Read(byte[] bytes) { using var input = new MemoryStream(bytes, writable: false); return DocxFileAdapter.Docx().Load(input); }
    private static XDocument Xml(byte[] bytes, bool footer)
    { using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read); using var input = zip.GetEntry(footer ? "word/footer1.xml" : "word/header1.xml")!.Open(); return XDocument.Load(input); }
    private static void AssertValid(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false); using var package = WordprocessingDocument.Open(stream, false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error =>
            $"{error.Part?.Uri} {error.Path?.XPath} [{error.Node?.LocalName}]: {error.Description}").Should().BeEmpty();
    }
}
