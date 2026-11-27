using System.IO;
using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class HeaderFooterTableCloneRoundTripTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClonedOrMergedHeader_WritesRealTableAndReimportsCellAliases(bool merge)
    {
        var source = new TextDocument();
        source.Blocks.Add(new Paragraph("body"));
        var table = Table.Create(1, 2);
        table.ColumnWidthsPt.AddRange([100, 180]);
        table.Rows[0].IsRepeatingHeader = true;
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("«Name»"));
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(Run.PageNumberField());
        table.Rows[0].Cells[0].ShadingColorHex = "#AABBCC";
        var header = new HeaderFooter { Table = table };
        header.Paragraphs.AddRange(table.Rows[0].Cells.SelectMany(c => c.Paragraphs));
        source.FinalSectionHeadersFooters.Header = header;
        TextDocument output;
        if (merge)
            output = MailMerge.MergeRecordWithRules(source, new Dictionary<string, string> { ["Name"] = "Recipient" }, new MergeState(), 1);
        else
        {
            output = new TextDocument();
            output.Blocks.Add(new Paragraph("body"));
            output.FinalSectionHeadersFooters.Header = DocumentModelCloner.CloneHeaderFooter(header, RevisionClonePolicy.Preserve);
        }

        using var stream = new MemoryStream();
        DocxWriter.Write(output, stream);
        stream.Position = 0;
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var part = zip.GetEntry("word/header1.xml")!.Open();
            var xml = XDocument.Load(part);
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            xml.Root!.Elements(w + "tbl").Should().ContainSingle();
        }
        stream.Position = 0;
        var read = DocxReader.Read(stream).FinalSectionHeadersFooters.Header!;
        read.Table.Should().NotBeNull();
        read.Table!.Rows[0].IsRepeatingHeader.Should().BeTrue();
        read.Table.ColumnWidthsPt.Should().Equal(100, 180);
        read.Table.Rows[0].Cells[0].ShadingColorHex.Should().Be("#AABBCC");
        read.Paragraphs[0].Should().BeSameAs(read.Table.Rows[0].Cells[0].Paragraphs[0]);
        read.Paragraphs[1].Should().BeSameAs(read.Table.Rows[0].Cells[1].Paragraphs[0]);
        read.Paragraphs[0].PlainText.Should().Be(merge ? "Recipient" : "«Name»");
        source.FinalSectionHeadersFooters.Header.Table.Should().BeSameAs(table);
        source.FinalSectionHeadersFooters.Header.Paragraphs[0].PlainText.Should().Be("«Name»");
    }
}
