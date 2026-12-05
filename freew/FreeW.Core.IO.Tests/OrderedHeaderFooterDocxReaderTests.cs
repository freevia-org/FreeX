using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed partial class OrderedHeaderFooterDocxTests
{
    [Fact]
    public void OptedReader_PreservesMixedRootsAndExactAliasIdentitiesOnce()
    {
        using var input = SourcePackage(P("before") + T(P("first")) + P("", "Header") + T(P("second")) + P("after"));
        var document = ReadOrdered(input); var story = document.Header!;
        story.HasOrderedBlocks.Should().BeTrue();
        story.OrderedBlocks!.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph), typeof(Table), typeof(Paragraph));
        story.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("before", "first", "", "second", "after");
        story.Paragraphs[0].Should().BeSameAs(story.OrderedBlocks![0]);
        story.Paragraphs[1].Should().BeSameAs(((Table)story.OrderedBlocks![1]).Rows[0].Cells[0].Paragraphs[0]);
        story.Paragraphs[2].Should().BeSameAs(story.OrderedBlocks![2]);
        var restored = OrderedRoundTrip(document).Header!;
        restored.OrderedBlocks!.Select(block => block.GetType()).Should().Equal(story.OrderedBlocks.Select(block => block.GetType()));
        restored.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("before", "first", "", "second", "after");
        ((Paragraph)restored.OrderedBlocks![2]).StyleId.Should().Be("Header");
    }

    [Fact]
    public void OrderedNestedCell_PreservesParagraphTableParagraphOrderAndAliases()
    {
        using var input = SourcePackage(T(P("before nested") + T(P("nested")) + P("after nested")));
        var document = ReadOrdered(input); var story = document.Header!;
        var cell = ((Table)story.OrderedBlocks![0]).Rows[0].Cells[0];
        cell.NestedTableParagraphOffsets.Should().Equal(1);
        story.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("before nested", "nested", "after nested");
        story.Paragraphs[1].Should().BeSameAs(cell.NestedTables[0].Rows[0].Cells[0].Paragraphs[0]);
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        using (var part = zip.GetEntry("word/header1.xml")!.Open())
            XDocument.Load(part).Descendants(W + "tc").First().Elements().Where(element => element.Name != W + "tcPr")
                .Select(element => element.Name.LocalName).Should().Equal("p", "tbl", "p");
        stream.Position = 0;
        ((Table)ReadOrdered(stream).Header!.OrderedBlocks![0]).Rows[0].Cells[0].NestedTableParagraphOffsets.Should().Equal(1);
    }

    [Fact]
    public void DirectSdtAndCustomXmlGroups_RetainMetadataAndSharedWrapperIdentity()
    {
        var sdt = "<w:sdt><w:sdtPr><w:alias w:val=\"group\"/><w:tag w:val=\"tag\"/><w:id w:val=\"42\"/><w:lock w:val=\"sdtContentLocked\"/><w:dataBinding w:storeItemID=\"{00000000-0000-0000-0000-000000000001}\" w:xpath=\"/root/value\"/><w:richText/></w:sdtPr><w:sdtContent>" + P("sdt before") + T(P("sdt cell")) + P("sdt after") + "</w:sdtContent></w:sdt>";
        var custom = "<w:customXml w:element=\"value\" w:uri=\"urn:synthetic\"><w:customXmlPr><w:attr w:name=\"kind\" w:val=\"test\"/></w:customXmlPr>" + P("custom before") + T(P("custom cell")) + P("custom after") + "</w:customXml>";
        using var input = SourcePackage(sdt + custom);
        var document = ReadOrdered(input); var blocks = document.Header!.OrderedBlocks!;
        blocks.Should().HaveCount(6);
        blocks[0].BlockContentControl.Should().BeSameAs(blocks[1].BlockContentControl).And.BeSameAs(blocks[2].BlockContentControl);
        blocks[0].BlockContentControl!.WordMetadata!.Id.Should().Be("42");
        blocks[0].BlockContentControl!.WordMetadata!.DataBinding!.XPath.Should().Be("/root/value");
        blocks[0].BlockContentControl!.LockMode.Should().Be(ContentControlLockMode.ControlAndContentLocked);
        blocks[3].BlockCustomXml.Should().BeSameAs(blocks[4].BlockCustomXml).And.BeSameAs(blocks[5].BlockCustomXml);
        var restored = OrderedRoundTrip(document).Header!;
        restored.OrderedBlocks![0].BlockContentControl.Should().BeEquivalentTo(blocks[0].BlockContentControl);
        restored.OrderedBlocks![3].BlockCustomXml!.Element.Should().Be(blocks[3].BlockCustomXml!.Element);
        restored.OrderedBlocks![3].BlockCustomXml!.Uri.Should().Be(blocks[3].BlockCustomXml!.Uri);
        XNode.DeepEquals(XElement.Parse(restored.OrderedBlocks![3].BlockCustomXml!.PropertiesXml!),
            XElement.Parse(blocks[3].BlockCustomXml!.PropertiesXml!)).Should().BeTrue();
        restored.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal("sdt before", "sdt cell", "sdt after", "custom before", "custom cell", "custom after");
    }

    [Fact]
    public void CellBlockWrapper_PreservesInterleavedNestedTableAndFinalParagraph()
    {
        var content = "<w:sdt><w:sdtPr><w:tag w:val=\"cell-group\"/><w:richText/></w:sdtPr><w:sdtContent>" + P("wrapped") + T(P("nested")) + "</w:sdtContent></w:sdt>" + P("tail");
        using var input = SourcePackage(T(content)); var document = ReadOrdered(input);
        var cell = ((Table)document.Header!.OrderedBlocks![0]).Rows[0].Cells[0];
        cell.Paragraphs[0].BlockContentControl.Should().BeSameAs(cell.NestedTables[0].BlockContentControl);
        cell.Paragraphs[1].BlockContentControl.Should().BeNull();
        var restored = ((Table)OrderedRoundTrip(document).Header!.OrderedBlocks![0]).Rows[0].Cells[0];
        restored.NestedTableParagraphOffsets.Should().Equal(1);
        restored.Paragraphs[0].BlockContentControl.Should().BeSameAs(restored.NestedTables[0].BlockContentControl);
    }

    [Theory]
    [InlineData("<w:sdt><w:sdtContent/></w:sdt>")]
    [InlineData("<w:sdt><w:sdtContent><w:sdt><w:sdtContent><w:p/></w:sdtContent></w:sdt></w:sdtContent></w:sdt>")]
    [InlineData("<w:customXml><w:sdt><w:sdtContent><w:p/></w:sdtContent></w:sdt></w:customXml>")]
    [InlineData("<w:altChunk r:id=\"unknown\"/>")]
    [InlineData("<w:sdt><w:sdtPr><w:date/></w:sdtPr><w:sdtContent><w:p/></w:sdtContent></w:sdt>")]
    [InlineData("<w:tbl><w:tblGrid/><w:tr><w:sdt><w:sdtContent><w:tc><w:p/></w:tc></w:sdtContent></w:sdt></w:tr></w:tbl>")]
    public void UnsupportedOptedStory_FailsWithPartAndXmlPathWithoutFallback(string content)
    {
        using var input = SourcePackage(content); var bytes = input.ToArray();
        Action read = () => ReadOrdered(input);
        var error = read.Should().Throw<OrderedHeaderFooterUnsupportedException>().Which;
        error.PartPath.Should().Be("word/header1.xml"); error.XmlPath.Should().StartWith("/hdr[1]/");
        input.ToArray().Should().Equal(bytes);
        using var ordinary = SourcePackage(T(P("cell")) + P("", "Header"));
        DocxReader.Read(ordinary).Header!.HasOrderedBlocks.Should().BeFalse();
    }

    [Theory]
    [InlineData("<w:alias w:val=\"known\" w:unsupported=\"unrepresented\"/>")]
    [InlineData("<w:dataBinding w:xpath=\"/root/value\"><w:unrepresented/></w:dataBinding>")]
    public void UnsupportedOrderedSdtMetadata_IsNotSilentlyStripped(string properties)
    {
        using var input = SourcePackage("<w:sdt><w:sdtPr><w:richText/>" + properties + "</w:sdtPr><w:sdtContent>" + P("cached") + "</w:sdtContent></w:sdt>");
        Action read = () => ReadOrdered(input);
        read.Should().Throw<OrderedHeaderFooterUnsupportedException>().Which.Reason.Should().Be("UnsupportedSdtProperty");
    }

    [Fact]
    public void SupportedPlainSdtProperty_AllowsNamespaceDeclarations()
    {
        using var input = SourcePackage("<w:sdt><w:sdtPr><w:text xmlns:w=\"" + W + "\"/></w:sdtPr><w:sdtContent>" + P("cached") + "</w:sdtContent></w:sdt>");
        ReadOrdered(input).Header!.OrderedBlocks![0].BlockContentControl!.Kind.Should().Be(BlockContentControlKind.PlainText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HeaderFooterReadMode_PreservesAuthoredBodyTableInterleaving(bool orderedHeaderFooter)
    {
        var body = T(P("body first") + T(P("body nested")) + P("body tail"));
        using var input = SourcePackage(P("header"), bodyContent: body);
        var document = DocxReader.Read(input, new DocxReadOptions(orderedHeaderFooter));
        var cell = document.Blocks.OfType<Table>().Single().Rows[0].Cells[0];
        cell.NestedTableParagraphOffsets.Should().Equal(1);
        document.Header!.HasOrderedBlocks.Should().Be(orderedHeaderFooter);
        var paragraphs = cell.Paragraphs.ToArray(); var children = cell.NestedTables.ToArray();
        var payload = paragraphs.Concat(children.Single().Rows[0].Cells[0].Paragraphs)
            .Select(paragraph => (Source: paragraph, paragraph.Formatting, Runs: paragraph.Runs.ToArray(),
                Texts: paragraph.Runs.Select(run => run.Text).ToArray(), Formats: paragraph.Runs.Select(run => run.Formatting).ToArray())).ToArray();
        try
        {
            using var output = new MemoryStream(); DocxWriter.Write(document, output); output.Position = 0;
            using var zip = new ZipArchive(output, ZipArchiveMode.Read); using var main = zip.GetEntry("word/document.xml")!.Open();
            var blocks = XDocument.Load(main).Descendants(W + "tc").First().Elements()
                .Where(element => element.Name != W + "tcPr").ToArray();
            blocks.Select(element => element.Name.LocalName).Should().Equal("p", "tbl", "p");
            blocks.Select(element => string.Concat(element.Descendants(W + "t").Select(text => text.Value)))
                .Should().Equal("body first", "body nested", "body tail");
        }
        finally
        {
            cell.Paragraphs.Should().Equal(paragraphs); cell.NestedTables.Should().Equal(children);
            cell.NestedTableParagraphOffsets.Should().Equal(1);
            document.Header!.HasOrderedBlocks.Should().Be(orderedHeaderFooter);
            foreach (var paragraph in payload)
            {
                paragraph.Source.Formatting.Should().BeSameAs(paragraph.Formatting);
                paragraph.Source.Runs.Should().Equal(paragraph.Runs);
                paragraph.Source.Runs.Select(run => run.Text).Should().Equal(paragraph.Texts);
                for (var index = 0; index < paragraph.Runs.Length; index++)
                    paragraph.Runs[index].Formatting.Should().BeSameAs(paragraph.Formats[index]);
            }
        }
    }

    [Fact]
    public void StrictInput_PropagatesTheExplicitReadOption()
    {
        using var input = SourcePackage(P("before") + T(P("cell")) + P("after"), strict: true);
        ReadOrdered(input).Header!.OrderedBlocks!.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Table), typeof(Paragraph));
    }

    [Fact]
    public async Task ConcurrentLegacyAndOrderedReads_DoNotShareMode()
    {
        using var input = SourcePackage(T(P("cell")) + P("", "Header")); var bytes = input.ToArray();
        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(index => Task.Run(() =>
        {
            using var source = new MemoryStream(bytes, writable: false);
            var ordered = index % 2 == 0;
            return (ordered, actual: DocxReader.Read(source, new DocxReadOptions(ordered)).Header!.HasOrderedBlocks);
        })));
        results.Should().OnlyContain(result => result.ordered == result.actual);
    }
}
