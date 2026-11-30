using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed partial class OrderedHeaderFooterDocxTests
{
    private static DocxFileAdapter PreservingAdapter() =>
        DocxFileAdapter.Docx(HeaderFooterImportMode.SupportedOrderedOrPreserveSource);

    private static string OpaqueContent(string text = "source") =>
        "<w:sdt><w:sdtContent><w:customXml>" + P(text) + "</w:customXml></w:sdtContent></w:sdt>";

    [Fact]
    public void PreservingProfile_PublicAdapterKeepsSupportedParagraphTableParagraphOrder()
    {
        using var input = SourcePackage(P("before") + T(P("cell")) + P("after"));
        var document = PreservingAdapter().Load(input);

        document.Header!.HasOrderedBlocks.Should().BeTrue();
        document.Header.OrderedBlocks!.Select(block => block.GetType())
            .Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
        document.Header.Paragraphs[0].Runs[0].Text = "changed";
        using var output = new MemoryStream();
        PreservingAdapter().Save(document, output);
        output.Position = 0;
        PreservingAdapter().Load(output).Header!.Paragraphs.Select(p => p.PlainText)
            .Should().Equal("changed", "cell", "after");
    }

    [Fact]
    public void PreservingProfile_UnsupportedStoryRetainsWholeRootAndLocalRelationshipClosureOnBodyEdit()
    {
        var graph = SourceGraph();
        using var input = SourcePackage(OpaqueContent(), graph);
        var sourceRoot = ReadEntry(input, "word/header1.xml");

        var document = PreservingAdapter().Load(input);
        document.Preserved.Parts.Should().Contain(part => part.PartName == "/word/header1.xml");
        document.Blocks.Add(new Paragraph("body edit"));
        using var output = new MemoryStream();
        PreservingAdapter().Save(document, output);

        ReadEntry(output, "word/header1.xml").Should().Equal(sourceRoot);
        foreach (var pair in graph)
            ReadEntry(output, pair.Key).Should().Equal(pair.Value);
        output.Position = 0;
        using var archive = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        archive.Entries.Select(entry => entry.FullName).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void PreservingProfile_NewModeledHeaderCannotOverwriteAPreservedHeaderPart()
    {
        using var input = SourcePackage(OpaqueContent(), SourceGraph());
        var sourceRoot = ReadEntry(input, "word/header1.xml");
        var document = PreservingAdapter().Load(input);
        var source = document.Header!;
        document.Header = HeaderFooter.FromOrderedBlocks([new Paragraph("new editable header")]);
        document.FirstHeader = source;
        using var output = new MemoryStream();

        PreservingAdapter().Save(document, output);

        ReadEntry(output, "word/header1.xml").Should().Equal(sourceRoot);
        output.Position = 0;
        var read = PreservingAdapter().Load(output);
        read.Header!.PlainText.Should().Be("new editable header");
        read.FirstHeader.Should().NotBeNull("an inactive source-owned first-page slot must remain attached");
    }

    [Fact]
    public void PreservingProfile_DefaultAndStrictMigrationReadersRetainTheirExistingModes()
    {
        using var legacy = SourcePackage(OpaqueContent());
        new DocxFileAdapter().Load(legacy).Header!.HasOrderedBlocks.Should().BeFalse();
        using var strict = SourcePackage(OpaqueContent());
        var read = () => DocxFileAdapter.Docx(HeaderFooterImportMode.StrictOrdered).Load(strict);
        read.Should().Throw<OrderedHeaderFooterUnsupportedException>();
    }

    private static Dictionary<string, byte[]> SourceGraph() => new()
    {
        ["word/_rels/header1.xml.rels"] = Encoding.UTF8.GetBytes(
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"sourceImage\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/image\" Target=\"media/source.png\"/>"
            + "<Relationship Id=\"sourceLink\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink\" Target=\"https://example.invalid/source\" TargetMode=\"External\"/>"
            + "</Relationships>"),
        ["word/media/source.png"] = [1, 2, 3, 4],
    };

    private static byte[] ReadEntry(MemoryStream package, string name)
    {
        package.Position = 0;
        using var zip = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        using var stream = zip.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        package.Position = 0;
        return bytes.ToArray();
    }
}
