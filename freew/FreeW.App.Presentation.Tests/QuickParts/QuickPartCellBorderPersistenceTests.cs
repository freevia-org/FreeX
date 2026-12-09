using System.IO.Compression;
using System.Xml.Linq;
using FreeW.App.Presentation.QuickParts;
using FreeW.Core.IO;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.QuickParts;

public sealed class QuickPartCellBorderPersistenceTests
{
    [Theory]
    [InlineData("top", CellBorderAbsence.None)]
    [InlineData("left", CellBorderAbsence.None)]
    [InlineData("bottom", CellBorderAbsence.None)]
    [InlineData("right", CellBorderAbsence.None)]
    [InlineData("top", CellBorderAbsence.Nil)]
    [InlineData("left", CellBorderAbsence.Nil)]
    [InlineData("bottom", CellBorderAbsence.Nil)]
    [InlineData("right", CellBorderAbsence.Nil)]
    public void FreshLibraryKeepsTheAuthoredCellBorderAbsenceAndNativeToken(string side, CellBorderAbsence absence)
    {
        using var temp = new TestTemporaryDirectory("freew-quickpart-cell-border-");
        var path = Path.Combine(temp.Path, "quickparts.json");
        var source = TextDocument.CreateEmpty(); source.Blocks.Clear(); source.Styles.Clear();
        source.Blocks.Add(new Paragraph("BEFORE"));
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0];
        cell.Paragraphs[0].Runs.Add(new Run("CELL"));
        cell.Borders = side switch
        {
            "top" => new CellBorders { TopAbsence = absence },
            "left" => new CellBorders { LeftAbsence = absence },
            "bottom" => new CellBorders { BottomAbsence = absence },
            "right" => new CellBorders { RightAbsence = absence },
            _ => throw new ArgumentOutOfRangeException(nameof(side))
        };
        source.Blocks.Add(table); source.Blocks.Add(new Paragraph("AFTER"));
        // Independent source export/read establishes that the model and IO distinguish the two tokens.
        AssertBorders(cell, side, absence);
        AssertNativeRoundTrip(source, side, absence);
        var selection = source.Blocks.Select((block, index) => new QuickPartBlockSelection(block,
            block is Paragraph paragraph ? new(paragraph, 0, paragraph.PlainText.Length,
                index < source.Blocks.Count - 1) : null)).ToArray();
        var capture = QuickPartRichCapture.CaptureBlocks(source, selection);
        capture.Status.Should().Be(QuickPartRichCaptureStatus.Captured);
        AssertBorders(((Table)capture.Content!.Materialize().Document.Blocks[1]).Rows[0].Cells[0], side, absence);
        var library = QuickPartLibrary.LoadFromPath(path);
        library.TrySaveEntry(QuickPart.FromRichContent("Cell border", capture.Content!)).Should().BeTrue();
        library.LastError.Should().BeNull();

        var fresh = QuickPartLibrary.LoadFromPath(path);
        fresh.Entries.Should().ContainSingle().Which.CanInsert.Should().BeTrue();
        var entry = fresh.Get("Cell border"); entry.Should().NotBeNull(); entry!.RichContent.Should().NotBeNull();
        var materialized = entry.RichContent!.Materialize().Document;
        materialized.Blocks.Should().HaveCount(3);
        ((Paragraph)materialized.Blocks[0]).PlainText.Should().Be("BEFORE");
        ((Paragraph)materialized.Blocks[2]).PlainText.Should().Be("AFTER");
        var storedCell = ((Table)materialized.Blocks[1]).Rows[0].Cells[0];
        storedCell.PlainText.Should().Be("CELL");
        AssertBorders(storedCell, side, absence);
        AssertNativeRoundTrip(materialized, side, absence);
        AssertBorders(cell, side, absence);
    }

    private static void AssertBorders(TableCell cell, string side, CellBorderAbsence absence)
    {
        cell.Borders.Should().NotBeNull(); var borders = cell.Borders!;
        foreach (var (name, value, edge) in new[]
        {
            ("top", borders.TopAbsence, borders.Top), ("left", borders.LeftAbsence, borders.Left),
            ("bottom", borders.BottomAbsence, borders.Bottom), ("right", borders.RightAbsence, borders.Right)
        })
        {
            value.Should().Be(name == side ? absence : CellBorderAbsence.Unspecified,
                "the authored {0} token must survive independently on {1}", absence, side);
            edge.Should().BeNull();
        }
    }

    private static void AssertNativeRoundTrip(TextDocument document, string side, CellBorderAbsence absence)
    {
        using var bytes = new MemoryStream(); DocxWriter.Write(document, bytes); bytes.Position = 0;
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Read, leaveOpen: true))
        {
            using var xmlInput = zip.GetEntry("word/document.xml")!.Open(); var xml = XDocument.Load(xmlInput);
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var borders = xml.Descendants(w + "tcBorders").Single();
            borders.Elements().Should().ContainSingle();
            borders.Elements().Single().Name.Should().Be(w + side);
            ((string?)borders.Element(w + side)!.Attribute(w + "val")).Should()
                .Be(absence == CellBorderAbsence.None ? "none" : "nil");
        }
        bytes.Position = 0; var fresh = DocxReader.Read(bytes);
        ((Table)fresh.Blocks[1]).Rows[0].Cells[0].PlainText.Should().Be("CELL");
        AssertBorders(((Table)fresh.Blocks[1]).Rows[0].Cells[0], side, absence);
    }
}
