using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class ReadAloudDocxCellOrderTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void SpeechMatchesThePhysicalDocxParagraphTableOrderAtEachNestedDepth(int depth)
    {
        var document = TextDocument.CreateEmpty(); document.Blocks.Clear(); document.Blocks.Add(new Paragraph("INTRO"));
        var leaf = Table.Create(1, 1); leaf.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("LEAF");
        var child = depth == 1 ? leaf : Around("MIDDLE", leaf);
        document.Blocks.Add(Around("OUTER", child)); document.Blocks.Add(new Paragraph("OUTRO"));
        var expected = depth == 1
            ? new[] { "INTRO", "OUTER_BEFORE", "LEAF", "OUTER_AFTER", "OUTRO" }
            : new[] { "INTRO", "OUTER_BEFORE", "MIDDLE_BEFORE", "LEAF", "MIDDLE_AFTER", "OUTER_AFTER", "OUTRO" };
        var before = JsonSerializer.Serialize(document);
        using var output = new MemoryStream(); DocxWriter.Write(document, output); var bytes = output.ToArray();
        using var package = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var xmlStream = package.GetEntry("word/document.xml")!.Open();
        var xml = XDocument.Load(xmlStream);
        var physical = xml.Root!.Element(W + "body")!.Descendants(W + "p")
            .Select(paragraph => string.Concat(paragraph.Descendants(W + "t").Select(text => text.Value)))
            .Where(text => !string.IsNullOrWhiteSpace(text)).ToArray();
        physical.Should().Equal(expected, "the independent witness is the serialized paragraph/table order");
        using var input = new MemoryStream(bytes); var reopened = DocxReader.Read(input);
        ReadAloudController.ExtractSegments(reopened).Select(segment => segment.Text).Should().Equal(expected);
        ReadAloudController.MapCaretBlockToSegmentIndex(reopened, 2).Should().Be(expected.Length - 1);
        JsonSerializer.Serialize(document).Should().Be(before);
    }

    private static Table Around(string prefix, Table child)
    {
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        cell.Paragraphs.Add(new Paragraph(prefix + "_BEFORE")); cell.Paragraphs.Add(new Paragraph(prefix + "_AFTER"));
        cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(1); return table;
    }
}
