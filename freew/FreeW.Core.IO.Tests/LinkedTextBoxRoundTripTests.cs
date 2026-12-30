using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class LinkedTextBoxRoundTripTests
{
    [Fact]
    public void BreakLink_WithImplicitZeroOwner_PreservesBothStoriesAfterSave()
    {
        var owner = Shape.TextBoxWith("Original", 100, 30);
        var middle = new Shape(ShapeKind.TextBox, 100, 30) { LinkedTextBox = new(0, 1) };
        var tail = new Shape(ShapeKind.TextBox, 100, 30) { LinkedTextBox = new(0, 2) };
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        foreach (var shape in new[] { owner, middle, tail })
        {
            shape.Placement = new() { Wrapping = ImageWrapping.Square };
            paragraph.Runs.Add(Run.FromShape(shape));
        }
        doc.Blocks.Add(paragraph);
        var bus = new DocumentCommandBus(new Context(doc));
        bus.Execute(new BreakTextBoxLinkCommand(0, 1));
        tail.TextBoxStoryId.Should().NotBe(0);
        LinkedTextBoxStory.Resolve(doc, owner)!.Select(f => f.Shape).Should().Equal(owner, middle);

        using var stream = new MemoryStream();
        DocxWriter.Write(doc, stream);
        stream.Position = 0;
        var read = DocxReader.Read(stream);
        var shapes = read.Paragraphs.Single().Runs.Where(r => r.Shape is not null).Select(r => r.Shape!).ToArray();
        LinkedTextBoxStory.Resolve(read, shapes[1])!.Select(f => f.Shape).Should().Equal(shapes[0], shapes[1]);
        shapes[0].PlainText.Should().Be("Original");
        shapes[2].PlainText.Should().BeEmpty();
        shapes[2].LinkedTextBox.Should().BeNull();
        bus.Undo().Should().BeTrue();
        LinkedTextBoxStory.Resolve(doc, tail)!.Count.Should().Be(3);
    }

    [Theory]
    [InlineData(ShapeTextDirection.Horizontal, ShapeTextDirection.Horizontal)]
    [InlineData(ShapeTextDirection.Rotate90, ShapeTextDirection.Rotate90)]
    [InlineData(ShapeTextDirection.Rotate270, ShapeTextDirection.Rotate270)]
    [InlineData(ShapeTextDirection.Horizontal, ShapeTextDirection.Rotate90)]
    [InlineData(ShapeTextDirection.Rotate90, ShapeTextDirection.Rotate270)]
    public void LinkedFrames_RetainOneEditableStoryAndAuthoredSequence(ShapeTextDirection direction, ShapeTextDirection continuationDirection)
    {
        var owner = Shape.TextBoxWith("First", 100, 30);
        owner.TextBoxStoryId = 42;
        owner.TextDirection = direction;
        owner.Placement = new() { Wrapping = ImageWrapping.Square };
        var continuation = new Shape(ShapeKind.TextBox, 65, 30)
        {
            LinkedTextBox = new(42, 1), TextDirection = continuationDirection, Placement = new() { Wrapping = ImageWrapping.Square }
        };
        var doc = new TextDocument();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(Run.FromShape(owner));
        paragraph.Runs.Add(Run.FromShape(continuation));
        doc.Blocks.Add(paragraph);

        using var stream = new MemoryStream();
        DocxWriter.Write(doc, stream);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        using (var xml = zip.GetEntry("word/document.xml")!.Open())
        {
            var root = XDocument.Load(xml);
            XNamespace wps = "http://schemas.microsoft.com/office/word/2010/wordprocessingShape";
            root.Descendants(wps + "txbx").Single().Attribute("id")!.Value.Should().Be("42");
            var link = root.Descendants(wps + "linkedTxbx").Single();
            link.Attribute("id")!.Value.Should().Be("42");
            link.Attribute("seq")!.Value.Should().Be("1");
        }
        stream.Position = 0;
        var read = DocxReader.Read(stream);
        var shapes = read.Paragraphs.Single().Runs.Where(r => r.Shape is not null).Select(r => r.Shape!).ToArray();
        shapes[0].TextBoxStoryId.Should().Be(42);
        shapes[1].LinkedTextBox.Should().Be(new LinkedTextBoxReference(42, 1));
        shapes[1].WidthPt.Should().BeApproximately(65, 0.01);
        shapes[0].TextDirection.Should().Be(direction);
        shapes[1].TextDirection.Should().Be(continuationDirection);
        shapes[1].TextParagraphs.Should().BeEmpty();
        LinkedTextBoxStory.Resolve(read, shapes[1])!.Select(f => f.Shape).Should().Equal(shapes);
        var bus = new DocumentCommandBus(new Context(read));
        bus.Execute(new ReplaceShapeTextParagraphsCommand(0, 0, [new Paragraph("Edited")]));
        shapes[0].PlainText.Should().Be("Edited");
        bus.Undo().Should().BeTrue();
        shapes[0].PlainText.Should().Be("First");
        bus.Redo().Should().BeTrue();
        shapes[1].TextParagraphs.Should().BeEmpty();
        using var saved = new MemoryStream();
        DocxWriter.Write(read, saved);
        saved.Position = 0;
        var again = DocxReader.Read(saved).Paragraphs.Single().Runs.First(r => r.Shape is not null).Shape!;
        again.PlainText.Should().Be("Edited");
        again.TextBoxStoryId.Should().Be(42);
    }

    private sealed class Context(TextDocument document) : IDocumentCommandContext
    {
        public TextDocument Document { get; } = document;
    }
}
