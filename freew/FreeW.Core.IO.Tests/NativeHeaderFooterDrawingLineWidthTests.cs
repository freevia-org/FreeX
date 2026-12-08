using System.IO.Compression;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;

namespace FreeW.Core.IO.Tests;

public sealed class NativeHeaderFooterDrawingLineWidthTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void OriginalTwentyNineEmuLineKeepsItsExactWidthAndTextboxRoleAcrossBodyEditAndSave(bool grouped)
    {
        var input = Fixture(grouped); AssertValid(input);
        ((string?)Xml(input).Descendants(A + "ln").Single().Attribute("w")).Should().Be("29");
        Xml(input).Descendants(W + "txbxContent").Single().Descendants(W + "t").Single().Value.Should().Be("BOX_CACHE");
        var document = Read(input); var target = Target(document, grouped); var shape = target.Shape;
        AssertShape(target, grouped); var paragraphs = shape.TextParagraphs.ToArray(); var runs = paragraphs[0].Runs.ToArray();
        var bus = new DocumentCommandBus(new Context(document));
        bus.Execute(new ReplaceParagraphRunsCommand(0, paragraph =>
            { paragraph.Runs.Clear(); paragraph.Runs.Add(new Run("BODY_EDITED", RunFormatting.Default)); }));
        target.IsCurrent.Should().BeTrue(); shape.TextParagraphs.Should().Equal(paragraphs); paragraphs[0].Runs.Should().Equal(runs);
        AssertShape(target, grouped);
        var saved = Save(document); AssertValid(saved);
        ((string?)Xml(saved).Descendants(A + "ln").Single().Attribute("w")).Should().Be("29",
            "the exact source width must survive; a rounded certificate does not prove a truncating writer");
        var fresh = Read(saved); AssertShape(Target(fresh, grouped), grouped);
        fresh.Blocks.Single().Should().BeOfType<Paragraph>().Which.PlainText.Should().Be("BODY_EDITED");
        var again = Save(fresh); AssertValid(again);
        ((string?)Xml(again).Descendants(A + "ln").Single().Attribute("w")).Should().Be("29");
    }

    private static ShapeTextSourceTarget Target(TextDocument document, bool grouped)
    {
        var story = document.Header!; story.IsReadOnly.Should().BeFalse("29 EMU is a schema-valid mapped line width");
        story.OriginalSource.Should().BeNull(); var anchor = story.Paragraphs.Single();
        anchor.Runs.Should().ContainSingle(); anchor.Runs[0].PreservedDrawing.Should().BeNull();
        var target = ShapeTextSourceTarget.ForHeaderFooter(document, 0, true, StoryHeaderFooterSlot.Header, 0, anchor, 0, grouped ? [0] : []);
        target.IsCurrent.Should().BeTrue(); return target;
    }
    private static void AssertShape(ShapeTextSourceTarget target, bool grouped)
    {
        target.Shape.Kind.Should().Be(ShapeKind.TextBox); target.Shape.WidthPt.Should().Be(120); target.Shape.HeightPt.Should().Be(60);
        target.Shape.OutlineWidthPt.Should().Be(29 / 12700d); target.Shape.OutlineColorHex.Should().Be("#224466");
        target.Shape.TextParagraphs.Should().ContainSingle().Which.PlainText.Should().Be("BOX_CACHE");
        target.AnchorRun.Text.Should().Be(grouped ? "" : "BOX_CACHE");
        target.AnchorRun.Shape.Should().Be(grouped ? null : target.Shape);
        if (grouped) target.AnchorRun.DrawingGroup.Should().NotBeNull(); else target.AnchorRun.DrawingGroup.Should().BeNull();
    }
    private static byte[] Fixture(bool grouped)
    {
        var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY_ORIGINAL"));
        var shape = new Shape(ShapeKind.TextBox, 120, 60) { OutlineColorHex = "#224466", OutlineWidthPt = 1 };
        shape.TextParagraphs.Add(new Paragraph("BOX_CACHE")); var anchor = new Paragraph();
        if (!grouped) anchor.Runs.Add(Run.FromShape(shape));
        else
        {
            var group = new DrawingGroup { WidthPt = 180, HeightPt = 100 };
            group.Children.Add(shape); group.ChildOffsets.Add((7, 9)); anchor.Runs.Add(Run.FromDrawingGroup(group));
        }
        document.Header = new HeaderFooter { Paragraphs = { anchor } };
        using var buffer = new MemoryStream(); DocxFileAdapter.Docx().Save(document, buffer); buffer.Position = 0;
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, true))
        {
            var entry = zip.GetEntry("word/header1.xml")!; XDocument xml;
            using (var source = entry.Open()) xml = XDocument.Load(source);
            // Author the ORIGINAL wire value after fixture construction, so the writer's existing
            // point-to-EMU cast cannot become the expected source or pre-normalize 29 to 28.
            xml.Descendants(A + "ln").Single().SetAttributeValue("w", "29");
            entry.Delete(); using var output = zip.CreateEntry("word/header1.xml").Open(); xml.Save(output);
        }
        return buffer.ToArray();
    }
    private static void AssertValid(byte[] bytes)
    { using var package = WordprocessingDocument.Open(new MemoryStream(bytes, false), false);
        new OpenXmlValidator(FileFormatVersions.Microsoft365).Validate(package).Select(error => $"{error.Part?.Uri} {error.Path?.XPath}: {error.Description}").Should().BeEmpty();
        package.PackageProperties.Creator.Should().BeNullOrEmpty(); package.PackageProperties.LastModifiedBy.Should().BeNullOrEmpty(); }
    private static TextDocument Read(byte[] bytes) { using var input = new MemoryStream(bytes, false); return DocxFileAdapter.Docx().Load(input); }
    private static byte[] Save(TextDocument document) { using var output = new MemoryStream(); DocxFileAdapter.Docx().Save(document, output); return output.ToArray(); }
    private static XDocument Xml(byte[] bytes)
    { using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read); using var input = zip.GetEntry("word/header1.xml")!.Open(); return XDocument.Load(input); }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
}
