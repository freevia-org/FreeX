using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class PermissionRangeRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Fact]
    public void ProtectedDocument_PreservesOrderedCrossParagraphPermissionRanges()
    {
        var seed = TextDocument.CreateEmpty();
        seed.Protection = new ProtectionSettings(ProtectionMode.ReadOnly);
        using var package = new MemoryStream();
        DocxWriter.Write(seed, package);
        package.Position = 0;
        using (var zip = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry("word/document.xml")!.Delete();
            var entry = zip.CreateEntry("word/document.xml");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("""
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body>
                    <w:p><w:r><w:t>Before</w:t></w:r>
                      <w:permStart w:id="7" w:edGrp="everyone" w:colFirst="1" w:colLast="2"/>
                      <w:r><w:t>First</w:t></w:r><w:permStart w:id="8" w:ed="editor@example.invalid"/>
                    </w:p>
                    <w:p><w:r><w:t>Second</w:t></w:r><w:permEnd w:id="8"/>
                      <w:r><w:t>Third</w:t></w:r><w:permEnd w:id="7" w:displacedByCustomXml="next"/>
                      <w:r><w:t>After</w:t></w:r>
                    </w:p>
                  </w:body>
                </w:document>
                """);
        }

        package.Position = 0;
        var document = DocxReader.Read(package);
        document.Protection.Mode.Should().Be(ProtectionMode.ReadOnly);
        document.Paragraphs.First().PermissionBoundaries.Should().HaveCount(2);
        // Exercise the same clone path used by document snapshots and merge operations.
        var clone = TextDocument.CreateEmpty();
        clone.Protection = document.Protection;
        clone.Blocks.Clear();
        clone.Blocks.AddRange(DocumentModelCloner.CloneBlocks(document, RevisionClonePolicy.Preserve));

        for (var pass = 0; pass < 2; pass++)
        {
            using var output = new MemoryStream();
            DocxWriter.Write(clone, output);
            output.Position = 0;
            using (var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true))
            {
                using var xml = zip.GetEntry("word/document.xml")!.Open();
                var root = XDocument.Load(xml);
                var paragraphs = root.Descendants(W + "p").ToArray();
                paragraphs[0].Elements().Where(e => e.Name != W + "pPr").Select(e => e.Name.LocalName)
                    .Should().Equal("r", "permStart", "r", "permStart");
                paragraphs[1].Elements().Where(e => e.Name != W + "pPr").Select(e => e.Name.LocalName)
                    .Should().Equal("r", "permEnd", "r", "permEnd", "r");
                var starts = root.Descendants(W + "permStart").ToArray();
                ((string?)starts[0].Attribute(W + "id")).Should().Be("7");
                ((string?)starts[0].Attribute(W + "edGrp")).Should().Be("everyone");
                ((string?)starts[0].Attribute(W + "colFirst")).Should().Be("1");
                ((string?)starts[0].Attribute(W + "colLast")).Should().Be("2");
                ((string?)starts[1].Attribute(W + "ed")).Should().Be("editor@example.invalid");
                var ends = root.Descendants(W + "permEnd").ToArray();
                ends.Select(e => (string?)e.Attribute(W + "id")).Should().Equal("8", "7");
                ((string?)ends[1].Attribute(W + "displacedByCustomXml")).Should().Be("next");
            }
            output.Position = 0;
            clone = DocxReader.Read(output);
            clone.Protection.Mode.Should().Be(ProtectionMode.ReadOnly);
        }
    }
}
