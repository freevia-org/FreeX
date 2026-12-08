using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

/// <summary>Finite historical neutral placeholders are not real image/chart/diagram data.
/// Legacy import is exercised first so default admission cannot hide a package-writing defect.</summary>
public sealed class NativeHeaderFooterLegacyPlaceholderSaveTests
{
    private static readonly XNamespace Wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
    private static readonly XNamespace Wpg = "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Theory]
    [InlineData("GroupChild:Image")]
    [InlineData("GroupChild:Chart:Column")]
    [InlineData("GroupChild:SmartArt")]
    public void NeutralLegacyProjectionSurvivesActualBodyEditAndPublicSaveWithoutInventedResources(string marker)
    {
        var input = Fixture(marker); AssertValid(input); AssertNeutralWire(input, marker);
        AssertNoInventedResources(input, "the authored placeholder contains no media or chart/diagram payload");
        foreach (var mode in new[] { HeaderFooterImportMode.Legacy, HeaderFooterImportMode.NativeRichTextSubset })
        {
            var document = Read(input, mode); var group = AssertProjection(document, marker, mode);
            var bus = new DocumentCommandBus(new Context(document));
            bus.Execute(new ReplaceParagraphRunsCommand(0, paragraph =>
            { paragraph.Runs.Clear(); paragraph.Runs.Add(new Run("BODY_EDITED", RunFormatting.Default)); }));
            AssertProjection(document, marker, mode).Should().BeSameAs(group);
            using var output = new MemoryStream(); DocxFileAdapter.Docx().Save(document, output);
            var saved = output.ToArray();
            // Inspect the actual ZIP first: a schema/decoder failure must not hide a zero-byte media part.
            AssertNoInventedResources(saved, $"{mode} marker-only projection has no embedded resource bytes");
            AssertValid(saved); AssertNeutralWire(saved, marker);
            var fresh = Read(saved, mode); AssertProjection(fresh, marker, mode);
            fresh.Blocks.Single().Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_EDITED");
        }
    }

    private static byte[] Fixture(string marker)
    {
        var group = new DrawingGroup { WidthPt = 160, HeightPt = 70 };
        group.Children.Add(new Shape(ShapeKind.Rectangle, 90, 40, "#C0C0C0")); group.ChildOffsets.Add((7, 9));
        group.Children.Add(new Shape(ShapeKind.Ellipse, 16, 12)); group.ChildOffsets.Add((120, 0));
        var anchor = new Paragraph(); anchor.Runs.Add(Run.FromDrawingGroup(group));
        var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY_ORIGINAL"));
        document.Header = new HeaderFooter { Paragraphs = { anchor } };
        using var buffer = new MemoryStream(); DocxFileAdapter.Docx().Save(document, buffer); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, true))
        {
            var entry = zip.GetEntry("word/header1.xml")!; XDocument xml;
            using (var source = entry.Open()) xml = XDocument.Load(source);
            xml.Descendants(Wpg + "wgp").Single().Elements(Wps + "wsp").First()
                .Element(Wps + "cNvPr")!.SetAttributeValue("name", marker);
            entry.Delete(); using var target = zip.CreateEntry("word/header1.xml").Open(); xml.Save(target);
        }
        return buffer.ToArray();
    }
    private static DrawingGroup AssertProjection(TextDocument document, string marker, HeaderFooterImportMode mode)
    {
        var story = document.Header!; story.IsReadOnly.Should().BeFalse($"{mode} retains the finite historical compatibility projection");
        story.OriginalSource.Should().BeNull();
        var run = story.Paragraphs.Should().ContainSingle().Which.Runs.Should().ContainSingle().Which;
        run.PreservedDrawing.Should().BeNull(); var group = run.DrawingGroup.Should().BeOfType<DrawingGroup>().Subject;
        group.Children.Should().HaveCount(2); group.ChildOffsets.Should().Equal((7d, 9d), (120d, 0d));
        switch (marker)
        {
            case "GroupChild:Image":
                var image = group.Children[0].Should().BeOfType<InlineImage>().Subject;
                image.Bytes.Should().BeEmpty(); image.LinkedImageTarget.Should().BeNullOrEmpty();
                image.WidthPt.Should().Be(90); image.HeightPt.Should().Be(40); break;
            case "GroupChild:Chart:Column":
                var chart = group.Children[0].Should().BeOfType<Chart>().Subject;
                chart.Kind.Should().Be(ChartKind.Column); chart.WidthPt.Should().Be(90); chart.HeightPt.Should().Be(40); break;
            default:
                var smartArt = group.Children[0].Should().BeOfType<SmartArt>().Subject;
                smartArt.Nodes.Should().BeEmpty(); smartArt.WidthPt.Should().Be(90); smartArt.HeightPt.Should().Be(40); break;
        }
        var sibling = group.Children[1].Should().BeOfType<Shape>().Subject;
        sibling.Kind.Should().Be(ShapeKind.Ellipse); sibling.WidthPt.Should().Be(16); sibling.HeightPt.Should().Be(12);
        return group;
    }
    private static void AssertNoInventedResources(byte[] bytes, string because)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
        var resources = zip.Entries.Where(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal)
            || entry.FullName.StartsWith("word/charts/", StringComparison.Ordinal)
            || entry.FullName.StartsWith("word/diagrams/", StringComparison.Ordinal)).ToArray();
        resources.Where(entry => entry.Length == 0).Select(entry => $"{entry.FullName}: {entry.Length} bytes")
            .Should().BeEmpty(because);
        resources.Select(entry => $"{entry.FullName}: {entry.Length} bytes").Should().BeEmpty(because);
    }
    private static void AssertNeutralWire(byte[] bytes, string marker)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
        using var source = zip.GetEntry("word/header1.xml")!.Open(); var root = XDocument.Load(source);
        var children = root.Descendants(Wpg + "wgp").Single().Elements(Wps + "wsp").ToArray(); children.Should().HaveCount(2);
        var placeholder = children[0]; ((string?)placeholder.Element(Wps + "cNvPr")!.Attribute("name")).Should().Be(marker);
        placeholder.Elements(Wps + "txbx").Should().BeEmpty(); placeholder.Element(Wps + "bodyPr")!.Elements().Should().BeEmpty();
        var properties = placeholder.Element(Wps + "spPr")!;
        ((string?)properties.Element(A + "prstGeom")!.Attribute("prst")).Should().Be("rect");
        ((string?)properties.Element(A + "solidFill")!.Element(A + "srgbClr")!.Attribute("val")).Should().Be("C0C0C0");
        ((string?)properties.Element(A + "xfrm")!.Element(A + "off")!.Attribute("x")).Should().Be("88900");
        ((string?)properties.Element(A + "xfrm")!.Element(A + "off")!.Attribute("y")).Should().Be("114300");
        ((string?)properties.Element(A + "xfrm")!.Element(A + "ext")!.Attribute("cx")).Should().Be("1143000");
        ((string?)properties.Element(A + "xfrm")!.Element(A + "ext")!.Attribute("cy")).Should().Be("508000");
        ((string?)children[1].Element(Wps + "spPr")!.Element(A + "prstGeom")!.Attribute("prst")).Should().Be("ellipse");
    }
    private static TextDocument Read(byte[] bytes, HeaderFooterImportMode mode)
    { using var input = new MemoryStream(bytes, false); return DocxFileAdapter.Docx(mode).Load(input); }
    private static void AssertValid(byte[] bytes)
    { using var package = WordprocessingDocument.Open(new MemoryStream(bytes, false), false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error => $"{error.Part?.Uri} {error.Path?.XPath}: {error.Description}").Should().BeEmpty();
        package.PackageProperties.Creator.Should().BeNullOrEmpty(); package.PackageProperties.LastModifiedBy.Should().BeNullOrEmpty(); }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
