using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class DocxBodyCellOrderPreflightTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyLegacyCellGetsOnlyAWriterProjectedFinalParagraph(bool explicitZero)
    {
        var document = new TextDocument(); var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
        cell.Paragraphs.Clear(); var child = Table.Create(1, 1); child.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("child"));
        cell.NestedTables.Add(child); if (explicitZero) cell.NestedTableParagraphOffsets.Add(0);
        var hints = cell.NestedTableParagraphOffsets.ToArray(); document.Blocks.Add(table);
        using var output = new MemoryStream(); DocxWriter.Write(document, output); output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read); using var part = zip.GetEntry("word/document.xml")!.Open();
        var xml = XDocument.Load(part); var native = xml.Root!.Element(W + "body")!.Element(W + "tbl")!.Element(W + "tr")!.Element(W + "tc")!;
        native.Elements().Where(element => element.Name != W + "tcPr").Select(element => element.Name)
            .Should().Equal(W + "tbl", W + "p");
        native.Elements(W + "p").Single().Descendants(W + "t").Should().BeEmpty();
        cell.Paragraphs.Should().BeEmpty(); cell.NestedTables.Should().ContainSingle().Which.Should().BeSameAs(child);
        cell.NestedTableParagraphOffsets.Should().Equal(hints); child.Rows[0].Cells[0].PlainText.Should().Be("child");
    }

    [Theory]
    [InlineData("negative")]
    [InlineData("after-final")]
    [InlineData("extra")]
    [InlineData("cycle")]
    public void InvalidBodyOrderingIsRefusedBeforeDestinationBytesOrPositionChange(string invalid)
    {
        var document = new TextDocument(); var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
        cell.Paragraphs[0].Runs.Add(new Run("tail")); cell.NestedTables.Add(invalid == "cycle" ? table : Table.Create(1, 1));
        if (invalid == "negative") cell.NestedTableParagraphOffsets.Add(-1);
        if (invalid == "after-final") cell.NestedTableParagraphOffsets.Add(1);
        if (invalid == "extra") cell.NestedTableParagraphOffsets.AddRange([0, 0]);
        document.Blocks.Add(table); var hints = cell.NestedTableParagraphOffsets.ToArray();
        using var output = new MemoryStream(); output.Write([9, 8, 7, 6]); output.Position = 2;
        Action streamSave = () => DocxWriter.Write(document, output);
        streamSave.Should().Throw<InvalidOperationException>();
        output.ToArray().Should().Equal(9, 8, 7, 6); output.Position.Should().Be(2);
        var directory = Path.Combine(Path.GetTempPath(), "freew-body-order-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "existing.docx"); byte[] original = [9, 8, 7, 6]; File.WriteAllBytes(path, original);
            Action fileSave = () => DocxWriter.Write(document, path); fileSave.Should().Throw<InvalidOperationException>();
            File.ReadAllBytes(path).Should().Equal(original);
        }
        finally { Directory.Delete(directory, recursive: true); }
        cell.NestedTableParagraphOffsets.Should().Equal(hints); cell.Paragraphs.Should().ContainSingle().Which.PlainText.Should().Be("tail");
        document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(table);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyHeaderFooterTableOrderingIsAlsoValidatedBeforeStreamUse(bool nonfinalFooter)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("body"));
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
        cell.NestedTables.Add(Table.Create(1, 1)); cell.NestedTableParagraphOffsets.Add(1);
        var story = new HeaderFooter { Table = table }; story.HasOrderedBlocks.Should().BeFalse();
        if (nonfinalFooter)
        {
            var section = new Section(new PageSettings(), SectionBreakKind.NextPage);
            section.HeadersFooters.Footer = story; document.Blocks.Add(new Paragraph { SectionBreak = section });
        }
        else document.Header = story;
        using var output = new MemoryStream(); output.Write([9, 8, 7, 6]); output.Position = 2;
        Action save = () => DocxWriter.Write(document, output); save.Should().Throw<InvalidOperationException>();
        output.ToArray().Should().Equal(9, 8, 7, 6); output.Position.Should().Be(2);
        cell.NestedTableParagraphOffsets.Should().Equal(1); story.Table.Should().BeSameAs(table);
    }

}
