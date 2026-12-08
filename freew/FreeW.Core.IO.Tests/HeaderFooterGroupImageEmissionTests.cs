using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

/// <summary>Writer-only OPC image ownership. Reader admission is tested separately; a marker-only
/// group picture cannot satisfy these byte/relationship assertions.</summary>
public sealed class HeaderFooterGroupImageEmissionTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Ct = "http://schemas.openxmlformats.org/package/2006/content-types";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectGroupPictureGetsAnActualOwningStoryRelationshipAndItsExactBytes(bool footer)
    {
        var image = Image(1); var shape = TextBox();
        var group = Group(shape, image);
        var host = new Paragraph("HOST"); host.Runs.Add(Run.FromDrawingGroup(group));
        var fixture = Create(footer, host, [image], mixed: false);
        AssertWrites(fixture, footer, mixed: false);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void MixedRunNestedGroupAndTextboxPicturesKeepPartLocalOrderAndNeverUseBodyImageIds(bool footer, bool mixed)
    {
        var before = Image(2); var child = Image(3); var inText = Image(4); var nestedChild = Image(5); var after = Image(6);
        var textBox = TextBox(); textBox.TextParagraphs[0].Runs.Add(Run.FromImage(inText));
        var inner = Group(textBox, nestedChild);
        var outer = new DrawingGroup { WidthPt = 240, HeightPt = 100 };
        outer.Children.Add(child); outer.ChildOffsets.Add((0, 0));
        outer.Children.Add(inner); outer.ChildOffsets.Add((40, 4));
        var host = new Paragraph("HOST"); host.Runs.Add(Run.FromImage(before));
        host.Runs.Add(Run.FromDrawingGroup(outer)); host.Runs.Add(Run.FromImage(after));
        var fixture = Create(footer, host, [before, child, inText, nestedChild, after], mixed);
        AssertWrites(fixture, footer, mixed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CyclicGroupImageSourceRefusesBeforeWritingAnyPackageBytes(bool footer)
    {
        var image = Image(7); var group = Group(TextBox(), image); group.Children[0] = group;
        var host = new Paragraph("HOST"); host.Runs.Add(Run.FromDrawingGroup(group));
        var document = new TextDocument(); document.Properties.Clear(); document.Blocks.Add(new Paragraph("BODY_UNCHANGED"));
        var story = new HeaderFooter { Paragraphs = { host } };
        if (footer) document.Footer = story; else document.Header = story;
        var children = group.Children.ToArray(); var runs = host.Runs.ToArray();
        using var output = new MemoryStream(); output.Write([9, 8, 7]); output.Position = 1;
        Action write = () => DocxWriter.Write(document, output);
        write.Should().Throw<InvalidDataException>(); output.ToArray().Should().Equal(9, 8, 7);
        host.Runs.Should().Equal(runs); group.Children.Should().Equal(children); image.Bytes.Should().Equal(Png(7));
    }

    private static void AssertWrites(Fixture fixture, bool footer, bool mixed)
    {
        var hostRuns = fixture.Host.Runs.ToArray(); var roots = fixture.Document.Blocks.ToArray();
        var sourceProperties = fixture.Document.Properties.ToCoreProperties();
        var expectedBytes = fixture.Images.Select(image => image.Bytes.ToArray()).ToArray();
        var sourceGroupChildren = fixture.Groups.Select(group => group.Children.ToArray()).ToArray();
        foreach (var image in fixture.Images) InlineImage.HasRecognisedSignature(image.Bytes).Should().BeTrue();
        using var first = new MemoryStream(); DocxWriter.Write(fixture.Document, first);
        AssertPackage(first.ToArray(), footer, mixed, expectedBytes, fixture.BodyImage.Bytes);
        using var saved = new MemoryStream(); DocxFileAdapter.Docx().Save(fixture.Document, saved);
        AssertPackage(saved.ToArray(), footer, mixed, expectedBytes, fixture.BodyImage.Bytes);
        fixture.Host.Runs.Should().Equal(hostRuns); fixture.Document.Blocks.Should().Equal(roots);
        fixture.Document.Properties.ToCoreProperties().Should().Be(sourceProperties);
        for (var index = 0; index < fixture.Images.Length; index++) fixture.Images[index].Bytes.Should().Equal(expectedBytes[index]);
        for (var index = 0; index < fixture.Groups.Length; index++) fixture.Groups[index].Children.Should().Equal(sourceGroupChildren[index]);
    }

    private static void AssertPackage(byte[] bytes, bool footer, bool mixed, byte[][] expected, byte[] bodyImage)
    {
        var story = footer ? "word/footer1.xml" : "word/header1.xml";
        var root = Xml(bytes, story).Root!;
        if (mixed) root.Elements().Select(element => element.Name).Should().Equal(W + "p", W + "tbl", W + "p");
        var ids = root.Descendants(A + "blip").Select(blip => (string?)blip.Attribute(R + "embed")).ToArray();
        ids.Should().HaveCount(expected.Length); ids.Should().OnlyContain(value => !string.IsNullOrEmpty(value));
        ids.Distinct(StringComparer.Ordinal).Should().HaveCount(expected.Length);
        var relationships = Xml(bytes, "word/_rels/" + Path.GetFileName(story) + ".rels").Root!
            .Elements(Rel + "Relationship").Where(element => (string?)element.Attribute("Type") == R.NamespaceName + "/image").ToArray();
        relationships.Should().HaveCount(expected.Length);
        var targets = new List<string>();
        for (var index = 0; index < expected.Length; index++)
        {
            var relationship = relationships.Single(element => (string?)element.Attribute("Id") == ids[index]);
            relationship.Attribute("TargetMode").Should().BeNull();
            var part = Resolve(story, (string)relationship.Attribute("Target")!); targets.Add(part);
            Entry(bytes, part).Should().Equal(expected[index], "every physical source image keeps its exact bytes and order");
        }
        targets.Distinct(StringComparer.Ordinal).Should().HaveCount(expected.Length);
        var bodyId = (string)Xml(bytes, "word/document.xml").Descendants(A + "blip").Single().Attribute(R + "embed")!;
        var bodyRelationship = Xml(bytes, "word/_rels/document.xml.rels").Root!.Elements(Rel + "Relationship")
            .Single(element => (string?)element.Attribute("Id") == bodyId);
        var bodyPart = Resolve("word/document.xml", (string)bodyRelationship.Attribute("Target")!);
        Entry(bytes, bodyPart).Should().Equal(bodyImage); targets.Should().NotContain(bodyPart);
        using var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        archive.Entries.Where(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal))
            .Should().HaveCount(expected.Length + 1);
        Xml(bytes, "[Content_Types].xml").Root!.Elements(Ct + "Default").Should().ContainSingle(element =>
            (string?)element.Attribute("Extension") == "png" && (string?)element.Attribute("ContentType") == "image/png");
        // Core properties are required; extended properties are optional preserved content.
        // Check every emitted metadata field without inventing an authored app.xml part.
        Xml(bytes, "docProps/core.xml").Should().NotBeNull();
        foreach (var entry in archive.Entries.Where(entry => entry.FullName is "docProps/core.xml" or "docProps/app.xml"))
        {
            using var input = entry.Open();
            XDocument.Load(input).Descendants().Where(element => element.Name.LocalName is
                "creator" or "lastModifiedBy" or "Company" or "Manager" or "HyperlinkBase")
                .Should().OnlyContain(element => string.IsNullOrWhiteSpace(element.Value));
        }
    }

    private static Fixture Create(bool footer, Paragraph host, InlineImage[] images, bool mixed)
    {
        var document = new TextDocument(); document.Properties.Clear();
        var bodyImage = Image(20); var body = new Paragraph("BODY_UNCHANGED"); body.Runs.Add(Run.FromImage(bodyImage));
        document.Blocks.Add(body); HeaderFooter story;
        if (!mixed) story = new HeaderFooter { Paragraphs = { host } };
        else
        {
            var table = Table.Create(1, 1); table.PreferredWidthPt = 180; table.ColumnWidthsPt.Add(180);
            table.Rows[0].Cells[0].Paragraphs.Clear(); table.Rows[0].Cells[0].Paragraphs.Add(host);
            story = HeaderFooter.FromOrderedBlocks([new Paragraph("LEAD"), table, new Paragraph("TAIL")]);
        }
        story.EnsureValidStructure(); if (footer) document.Footer = story; else document.Header = story;
        return new(document, host, images, bodyImage, Groups(host.Runs.Single(run => run.DrawingGroup != null).DrawingGroup!).ToArray());
    }
    private static IEnumerable<DrawingGroup> Groups(DrawingGroup group)
    {
        yield return group;
        foreach (var nested in group.Children.OfType<DrawingGroup>()) foreach (var child in Groups(nested)) yield return child;
    }
    private static Shape TextBox()
    { var shape = new Shape(ShapeKind.TextBox, 100, 40); shape.TextParagraphs.Add(new Paragraph("TEXT_UNCHANGED")); return shape; }
    private static DrawingGroup Group(Shape shape, InlineImage image)
    {
        var group = new DrawingGroup { WidthPt = 160, HeightPt = 60 };
        group.Children.Add(shape); group.ChildOffsets.Add((0, 0));
        group.Children.Add(image); group.ChildOffsets.Add((120, 4)); return group;
    }
    private static InlineImage Image(byte value) => new(Png(value), 16, 12);
    private static byte[] Png(byte value)
    {
        using var output = new MemoryStream(); output.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        byte[] header = [0, 0, 0, 1, 0, 0, 0, 1, 8, 6, 0, 0, 0]; Chunk("IHDR", header);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write([0, value, (byte)(value + 1), (byte)(value + 2), 255]);
        Chunk("IDAT", compressed.ToArray()); Chunk("IEND", []); return output.ToArray();
        void Chunk(string type, byte[] payload)
        {
            var name = Encoding.ASCII.GetBytes(type); Span<byte> word = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(word, (uint)payload.Length); output.Write(word); output.Write(name); output.Write(payload);
            uint crc = uint.MaxValue;
            foreach (var item in name.Concat(payload))
            {
                crc ^= item;
                for (var bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
            }
            BinaryPrimitives.WriteUInt32BigEndian(word, ~crc); output.Write(word);
        }
    }
    private static string Resolve(string source, string target) =>
        new Uri(new Uri("https://package.invalid/" + source), target).AbsolutePath.TrimStart('/');
    private static XDocument Xml(byte[] bytes, string name) => XDocument.Load(new MemoryStream(Entry(bytes, name), writable: false));
    private static byte[] Entry(byte[] bytes, string name)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        var entry = archive.GetEntry(name); entry.Should().NotBeNull("the actual image relationship/part must exist: " + name);
        using var input = entry!.Open(); using var output = new MemoryStream(); input.CopyTo(output); return output.ToArray();
    }
    private sealed record Fixture(TextDocument Document, Paragraph Host, InlineImage[] Images, InlineImage BodyImage, DrawingGroup[] Groups);
}
