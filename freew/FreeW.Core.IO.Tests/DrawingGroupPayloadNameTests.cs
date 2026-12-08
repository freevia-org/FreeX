using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

/// <summary>Actual payload type outranks authored child labels. Legacy marker-only inputs remain
/// a separate compatibility contract; these tests do not solve ambiguous marker-only names.</summary>
public sealed class DrawingGroupPayloadNameTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace Wpg = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Theory]
    [InlineData("textbox", "GroupChild:Image")]
    [InlineData("textbox", "GroupChild:Chart:Column")]
    [InlineData("textbox", "GroupChild:SmartArt")]
    [InlineData("wordart", "GroupChild:Image")]
    [InlineData("wordart", "GroupChild:Chart:Column")]
    [InlineData("wordart", "GroupChild:SmartArt")]
    public void SchemaValidRealTextPayloadKeepsItsTypeTextAndExactMarkerLookingName(string kind, string name)
    {
        var original = Write(Create(kind)); AssertValid(original);
        AssertPayload(Read(original), kind);
        var input = RenameFirstChild(original, name); AssertValid(input);
        var childXml = FirstChildXml(input);
        ((string?)childXml.Element(Wps + "cNvPr")!.Attribute("name")).Should().Be(name);
        childXml.Element(Wps + "txbx")!.Element(W + "txbxContent")!.Descendants(W + "t")
            .Select(element => element.Value).Should().Equal(kind == "textbox" ? "ACTUAL_TEXTBOX" : "ACTUAL_WORDART");
        if (kind == "wordart") childXml.Element(Wps + "bodyPr")!.Element(A + "prstTxWarp")!.Attribute("prst")!
            .Value.Should().Be("textArchUp", "the WordArt witness is actual XML payload, not the name");
        else childXml.Element(Wps + "bodyPr")!.Elements(A + "prstTxWarp").Should().BeEmpty();

        var document = Read(input); AssertPayload(document, kind);
        document.Blocks.Single().Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_UNCHANGED");
        var saved = Write(document); AssertValid(saved);
        ((string?)FirstChildXml(saved).Element(Wps + "cNvPr")!.Attribute("name")).Should().Be(name);
        var fresh = Read(saved); AssertPayload(fresh, kind);
        var savedAgain = Write(fresh); AssertValid(savedAgain);
        ((string?)FirstChildXml(savedAgain).Element(Wps + "cNvPr")!.Attribute("name")).Should().Be(name);
    }

    [Theory]
    [InlineData("GroupChild:Image")]
    [InlineData("GroupChild:Chart:Column")]
    [InlineData("GroupChild:SmartArt")]
    public void MarkerOnlyLegacyPlaceholderKeepsItsExistingReadCompatibility(string name)
    {
        var input = RenameFirstChild(Write(Create("legacy-placeholder")), name); AssertValid(input);
        var source = FirstChildXml(input);
        source.Element(Wps + "txbx").Should().BeNull("this contrast has no real text payload");
        ((string?)source.Element(Wps + "spPr")!.Element(A + "prstGeom")!.Attribute("prst")).Should().Be("rect");
        ((string?)source.Element(Wps + "spPr")!.Element(A + "solidFill")!.Element(A + "srgbClr")!.Attribute("val")).Should().Be("C0C0C0");
        var group = Group(Read(input)); group.Children.Should().HaveCount(2);
        switch (name)
        {
            case "GroupChild:Image": group.Children[0].Should().BeOfType<InlineImage>().Which.Bytes.Should().BeEmpty(); break;
            case "GroupChild:Chart:Column": group.Children[0].Should().BeOfType<Chart>().Which.Kind.Should().Be(ChartKind.Column); break;
            default: group.Children[0].Should().BeOfType<SmartArt>().Which.Nodes.Should().BeEmpty(); break;
        }
        group.Children[1].Should().BeOfType<Shape>().Which.Kind.Should().Be(ShapeKind.Ellipse);
        // This is historical marker-only read compatibility, not a claim of lossless arbitrary labels
        // on genuinely textless Word shapes or of a full chart/SmartArt payload in this placeholder.
    }

    private static void AssertPayload(TextDocument document, string kind)
    {
        var group = Group(document); group.Children.Should().HaveCount(2);
        if (kind == "textbox")
        {
            var shape = group.Children[0].Should().BeOfType<Shape>().Subject;
            shape.Kind.Should().Be(ShapeKind.TextBox); shape.PlainText.Should().Be("ACTUAL_TEXTBOX");
            shape.WidthPt.Should().BeApproximately(90, .001); shape.HeightPt.Should().BeApproximately(40, .001);
        }
        else
        {
            var wordArt = group.Children[0].Should().BeOfType<WordArt>().Subject;
            wordArt.Text.Should().Be("ACTUAL_WORDART"); wordArt.Warp.Should().Be(WordArtWarp.ArchUp);
            wordArt.Style.Should().Be(WordArtStyle.FillBlue); wordArt.FontSizePt.Should().Be(18);
        }
        group.Children[1].Should().BeOfType<Shape>().Which.Kind.Should().Be(ShapeKind.Ellipse);
    }
    private static TextDocument Create(string kind)
    {
        object child;
        if (kind == "wordart") child = new WordArt("ACTUAL_WORDART", WordArtStyle.FillBlue, 18)
            { Warp = WordArtWarp.ArchUp, WidthPt = 90, HeightPt = 40 };
        else
        {
            var shape = new Shape(kind == "textbox" ? ShapeKind.TextBox : ShapeKind.Rectangle, 90, 40,
                kind == "legacy-placeholder" ? "#C0C0C0" : null);
            if (kind == "textbox") shape.TextParagraphs.Add(new Paragraph("ACTUAL_TEXTBOX"));
            child = shape;
        }
        var group = new DrawingGroup { WidthPt = 160, HeightPt = 70 };
        group.Children.Add(child); group.ChildOffsets.Add((0, 0));
        group.Children.Add(new Shape(ShapeKind.Ellipse, 16, 12)); group.ChildOffsets.Add((120, 0));
        var paragraph = new Paragraph(); paragraph.Runs.Add(Run.FromDrawingGroup(group));
        var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY_UNCHANGED"));
        document.Header = new HeaderFooter { Paragraphs = { paragraph } }; return document;
    }
    private static DrawingGroup Group(TextDocument document) => document.Header!.Paragraphs[0].Runs[0].DrawingGroup!;
    private static byte[] RenameFirstChild(byte[] input, string name)
    {
        using var buffer = new MemoryStream(); buffer.Write(input); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/header1.xml")!; XDocument xml;
            using (var source = entry.Open()) xml = XDocument.Load(source);
            xml.Descendants(Wpg + "wgp").Single().Elements(Wps + "wsp").First().Element(Wps + "cNvPr")!.SetAttributeValue("name", name);
            entry.Delete(); using var target = zip.CreateEntry("word/header1.xml").Open(); xml.Save(target);
        }
        return buffer.ToArray();
    }
    private static XElement FirstChildXml(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        using var input = zip.GetEntry("word/header1.xml")!.Open();
        return XDocument.Load(input).Descendants(Wpg + "wgp").Single().Elements(Wps + "wsp").First();
    }
    private static byte[] Write(TextDocument document)
    { using var output = new MemoryStream(); DocxFileAdapter.Docx().Save(document, output); return output.ToArray(); }
    private static TextDocument Read(byte[] bytes)
    { using var input = new MemoryStream(bytes, writable: false); return DocxFileAdapter.Docx().Load(input); }
    private static void AssertValid(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, writable: false); using var package = WordprocessingDocument.Open(input, false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error =>
            $"{error.Part?.Uri} {error.Path?.XPath}: {error.Description}").Should().BeEmpty();
        package.PackageProperties.Creator.Should().BeNullOrEmpty(); package.PackageProperties.LastModifiedBy.Should().BeNullOrEmpty();
    }
}
