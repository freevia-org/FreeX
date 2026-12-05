using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class DocxBodyNestedTableHintOrderTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData("missing-all", 1)]
    [InlineData("short-zero", 1)]
    [InlineData("short-one", 1)]
    [InlineData("explicit-one", 1)]
    [InlineData("explicit-nonmonotonic", 1)]
    [InlineData("missing-all", 2)]
    [InlineData("short-zero", 2)]
    [InlineData("short-one", 2)]
    [InlineData("explicit-one", 2)]
    [InlineData("explicit-nonmonotonic", 2)]
    public void BodyCellsPreserveLogicalChildOrderWithoutAuthoringMissingHints(string mode, int depth)
    {
        var fixture = Create(mode, depth);
        var rootBlocks = fixture.Document.Blocks.ToArray();
        var snapshots = fixture.Cells.Select(cell => new CellSnapshot(cell.Cell, cell.Cell.Paragraphs.ToArray(),
            cell.Cell.NestedTables.ToArray(), cell.Cell.NestedTableParagraphOffsets.ToArray(),
            cell.Cell.Paragraphs.Select(paragraph => new ParagraphSnapshot(paragraph, paragraph.Formatting,
                paragraph.Runs.Select(run => (Run: run, run.Text, run.Formatting)).ToArray())).ToArray())).ToArray();
        try
        {
            var bytes = Write(fixture.Document);
            var xml = DocumentXml(bytes);
            AssertXmlOrder(xml, fixture.Cells, mode);
            xml.Root!.Element(W + "body")!.Elements(W + "p").Select(Text)
                .Should().Equal("UNRELATED_BEFORE", "UNRELATED_AFTER");

            var read = Read(bytes);
            var top = read.Blocks.OfType<Table>().Single().Rows.Single().Cells.Single();
            // Identify imported children by their own paragraph witness, not by their normalized
            // NestedTables list index: native XML naturally changes that storage order.
            var importedCells = new[] { top }
                .Concat(top.NestedTables.Select(table => table.Rows.Single().Cells.Single()))
                .Concat(top.NestedTables.SelectMany(table => table.Rows.Single().Cells.Single().NestedTables)
                    .Select(table => table.Rows.Single().Cells.Single()))
                .ToDictionary(cell => cell.Paragraphs[0].PlainText, StringComparer.Ordinal);
            importedCells.Should().HaveCount(fixture.Cells.Count);
            foreach (var expected in fixture.Cells)
            {
                var cell = importedCells[expected.Prefix + "_P0"];
                cell.Paragraphs.Select(paragraph => paragraph.PlainText).Should().Equal(expected.Prefix + "_P0", expected.Prefix + "_P1");
                if (expected.Cell.NestedTables.Count == 0) { cell.NestedTables.Should().BeEmpty(); continue; }
                var offsetsByWitness = cell.NestedTables.Select((table, index) =>
                    (Witness: table.Rows.Single().Cells.Single().Paragraphs[0].PlainText,
                        Offset: cell.NestedTableParagraphOffsets[index])).ToDictionary(item => item.Witness, item => item.Offset);
                offsetsByWitness.Should().HaveCount(expected.Cell.NestedTables.Count);
                offsetsByWitness[expected.Prefix + "_C0_P0"].Should().Be(mode is "short-one" or "explicit-one" or "explicit-nonmonotonic" ? 1 : 0);
                if (expected.Cell.NestedTables.Count > 1) offsetsByWitness[expected.Prefix + "_C1_P0"].Should().Be(0);
            }
            AssertXmlOrder(DocumentXml(Write(read)), fixture.Cells, mode);

            var control = Write(Create("missing-all", depth).Document);
            foreach (var part in new[] { "[Content_Types].xml", "word/styles.xml", "word/settings.xml",
                "word/theme/theme1.xml", "word/_rels/document.xml.rels" })
                Part(bytes, part).Should().Equal(Part(control, part), "cell ordering hints must not modify unrelated package parts");
        }
        finally
        {
            fixture.Document.Blocks.Should().Equal(rootBlocks);
            foreach (var snapshot in snapshots)
            {
                snapshot.Cell.Paragraphs.Should().Equal(snapshot.Paragraphs);
                snapshot.Cell.NestedTables.Should().Equal(snapshot.Children);
                snapshot.Cell.NestedTableParagraphOffsets.Should().Equal(snapshot.Offsets,
                    "serialization must not materialize or reorder the source's missing hint entries");
                foreach (var paragraph in snapshot.Payload)
                {
                    paragraph.Source.Formatting.Should().BeSameAs(paragraph.Formatting);
                    paragraph.Source.Runs.Should().Equal(paragraph.Runs.Select(run => run.Run));
                    foreach (var run in paragraph.Runs)
                    { run.Run.Text.Should().Be(run.Text); run.Run.Formatting.Should().BeSameAs(run.Formatting); }
                }
            }
        }
    }

    private static void AssertXmlOrder(XDocument document, IReadOnlyList<CellFixture> cells, string mode)
    {
        foreach (var expected in cells)
        {
            var cell = document.Descendants(W + "tc").Single(candidate => candidate.Elements(W + "p")
                .Any(paragraph => Text(paragraph) == expected.Prefix + "_P0"));
            var tokens = cell.Elements().Where(element => element.Name == W + "p" || element.Name == W + "tbl")
                .Select(element => element.Name == W + "p" ? "P:" + Text(element)
                    : "T:" + Text(element.Element(W + "tr")!.Element(W + "tc")!.Elements(W + "p").First())).ToArray();
            var p0 = "P:" + expected.Prefix + "_P0"; var p1 = "P:" + expected.Prefix + "_P1";
            if (expected.Cell.NestedTables.Count == 0) tokens.Should().Equal(p0, p1);
            else
            {
                var first = "T:" + expected.Prefix + "_C0_P0"; var second = "T:" + expected.Prefix + "_C1_P0";
                tokens.Should().Equal(mode switch
                {
                    "explicit-one" => new[] { p0, first, p1 },
                    "short-one" or "explicit-nonmonotonic" => new[] { second, p0, first, p1 },
                    _ => new[] { first, second, p0, p1 },
                });
            }
            cell.Elements().Last().Name.Should().Be(W + "p", "every native Word cell retains its real final paragraph");
        }
    }

    private static Fixture Create(string mode, int depth)
    {
        var document = new TextDocument(); var cells = new List<CellFixture>();
        Table Build(string prefix, int remainingDepth)
        {
            var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
            cell.Paragraphs[0] = new Paragraph(prefix + "_P0"); cell.Paragraphs.Add(new Paragraph(prefix + "_P1"));
            cells.Add(new(prefix, cell));
            if (remainingDepth > 0)
            {
                cell.NestedTables.Add(Build(prefix + "_C0", remainingDepth - 1));
                if (mode != "explicit-one") cell.NestedTables.Add(Build(prefix + "_C1", remainingDepth - 1));
                if (mode == "short-zero") cell.NestedTableParagraphOffsets.Add(0);
                else if (mode is "short-one" or "explicit-one" or "explicit-nonmonotonic") cell.NestedTableParagraphOffsets.Add(1);
                if (mode == "explicit-nonmonotonic") cell.NestedTableParagraphOffsets.Add(0);
            }
            return table;
        }
        document.Blocks.Add(new Paragraph("UNRELATED_BEFORE")); document.Blocks.Add(Build("OUTER", depth));
        document.Blocks.Add(new Paragraph("UNRELATED_AFTER"));
        return new(document, cells);
    }

    private static string Text(XElement paragraph) => string.Concat(paragraph.Descendants(W + "t").Select(text => text.Value));
    private static byte[] Write(TextDocument document) { using var output = new MemoryStream(); DocxWriter.Write(document, output); return output.ToArray(); }
    private static TextDocument Read(byte[] bytes) { using var input = new MemoryStream(bytes); return DocxReader.Read(input); }
    private static XDocument DocumentXml(byte[] bytes) { using var input = new MemoryStream(Part(bytes, "word/document.xml")); return XDocument.Load(input); }
    private static byte[] Part(byte[] bytes, string name)
    {
        using var input = new MemoryStream(bytes); using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        using var part = zip.GetEntry(name)!.Open(); using var output = new MemoryStream(); part.CopyTo(output); return output.ToArray();
    }
    private sealed record CellFixture(string Prefix, TableCell Cell);
    private sealed record Fixture(TextDocument Document, IReadOnlyList<CellFixture> Cells);
    private sealed record ParagraphSnapshot(Paragraph Source, ParagraphFormatting Formatting,
        (Run Run, string Text, RunFormatting Formatting)[] Runs);
    private sealed record CellSnapshot(TableCell Cell, Paragraph[] Paragraphs, Table[] Children, int[] Offsets,
        ParagraphSnapshot[] Payload);
}
