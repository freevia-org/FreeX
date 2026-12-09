using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class DocumentCompareTableGapBoundaryTests
{
    [Theory]
    [InlineData("leading")]
    [InlineData("middle")]
    [InlineData("trailing")]
    [InlineData("multiple")]
    public void MatchedTablesKeepTheirPhysicalBoundariesBetweenUnchangedParagraphs(string location)
    {
        Block[] Blocks() => location switch
        {
            "leading" => [Table("ONE"), new Paragraph("AFTER")],
            "middle" => [new Paragraph("BEFORE"), Table("ONE"), new Paragraph("AFTER")],
            "trailing" => [new Paragraph("BEFORE"), Table("ONE")],
            _ => [Table("ONE"), new Paragraph("BETWEEN"), Table("TWO"), new Paragraph("AFTER")]
        };
        var original = Document(Blocks()); var revised = Document(Blocks());
        var beforeOriginal = Snapshot(original); var beforeRevised = Snapshot(revised);
        var originalBlocks = original.Blocks.ToArray(); var revisedBlocks = revised.Blocks.ToArray();
        var compared = DocumentCompare.Compare(original, revised, "Review", "2026-01-01T00:00:00Z");
        compared.Blocks.Select(Description).Should().Equal(revised.Blocks.Select(Description));
        TrackChanges.HasRevisions(compared).Should().BeFalse();
        compared.Blocks.OfType<Table>().Select(CellText).Should().Equal(location == "multiple" ? new[] { "ONE", "TWO" } : new[] { "ONE" });
        for (var index = 0; index < compared.Blocks.Count; index++)
            compared.Blocks[index].Should().NotBeSameAs(originalBlocks[index]).And.NotBeSameAs(revisedBlocks[index]);
        Snapshot(original).Should().Be(beforeOriginal); Snapshot(revised).Should().Be(beforeRevised);
        original.Blocks.Should().Equal(originalBlocks); revised.Blocks.Should().Equal(revisedBlocks);
    }

    [Fact]
    public void AnUnmatchedNewTableAtAnExistingAnchorBoundaryDoesNotDeleteEitherAnchor()
    {
        var original = Document(new Paragraph("BEFORE"), new Paragraph("AFTER"));
        var revised = Document(new Paragraph("BEFORE"), Table("NEW_TABLE"), new Paragraph("AFTER"));
        var originalBefore = Snapshot(original); var revisedBefore = Snapshot(revised);
        var compared = DocumentCompare.Compare(original, revised, "Review");
        compared.Blocks.Select(Description).Should().Equal("p:BEFORE", "table:NEW_TABLE", "p:AFTER");
        compared.Blocks.OfType<Paragraph>().SelectMany(p => p.Runs).Should().OnlyContain(run => run.Revision == RevisionKind.None);
        // Existing unmatched-table cloning is preserved; no new table-insertion/move revision is invented.
        compared.Blocks.OfType<Table>().Single().Rows.Should().OnlyContain(row => row.RowRevision == RevisionKind.None);
        Snapshot(original).Should().Be(originalBefore); Snapshot(revised).Should().Be(revisedBefore);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void ParagraphReplacementGapsRemainOnTheirOwnSideOfTheMatchedTable(bool insertions, bool deletions)
    {
        var original = Document(new Paragraph("START"), new Paragraph("OLD_LEFT"), Table("CELL"), new Paragraph("OLD_RIGHT"), new Paragraph("END"));
        var revised = Document(new Paragraph("START"), new Paragraph("NEW_LEFT"), Table("CELL"), new Paragraph("NEW_RIGHT"), new Paragraph("END"));
        var originalBefore = Snapshot(original); var revisedBefore = Snapshot(revised);
        var settings = new CompareSettings { Insertions = insertions, Deletions = deletions };
        var compared = DocumentCompare.Compare(original, revised, "Review", "2026-01-01T00:00:00Z", settings);
        compared.Blocks.Select(block => block.GetType()).Should().Equal(typeof(Paragraph), typeof(Paragraph), typeof(Table), typeof(Paragraph), typeof(Paragraph));
        ((Paragraph)compared.Blocks[0]).PlainText.Should().Be("START"); ((Paragraph)compared.Blocks[4]).PlainText.Should().Be("END");
        var left = (Paragraph)compared.Blocks[1]; var right = (Paragraph)compared.Blocks[3];
        left.PlainText.Should().Be((deletions ? "OLD_LEFT" : "") + "NEW_LEFT");
        right.PlainText.Should().Be((deletions ? "OLD_RIGHT" : "") + "NEW_RIGHT");
        foreach (var paragraph in new[] { left, right })
        {
            paragraph.Runs.Any(run => run.Revision == RevisionKind.Inserted).Should().Be(insertions);
            paragraph.Runs.Any(run => run.Revision == RevisionKind.Deleted).Should().Be(deletions);
        }
        CellText((Table)compared.Blocks[2]).Should().Be("CELL");
        TrackChanges.AcceptAll(compared);
        compared.Blocks.Select(Description).Should().Equal("p:START", "p:NEW_LEFT", "table:CELL", "p:NEW_RIGHT", "p:END");
        TrackChanges.HasRevisions(compared).Should().BeFalse();
        Snapshot(original).Should().Be(originalBefore); Snapshot(revised).Should().Be(revisedBefore);
    }

    [Fact]
    public void APhysicalTableBoundaryCannotConsumeAParagraphAlreadyMatchedToALaterAnchor()
    {
        var original = Document(new Paragraph("BEFORE"), new Paragraph("AFTER"), Table("CELL"));
        var revised = Document(new Paragraph("BEFORE"), Table("CELL"), new Paragraph("AFTER"));
        var originalBefore = Snapshot(original); var revisedBefore = Snapshot(revised);
        var compared = DocumentCompare.Compare(original, revised, "Review");
        compared.Blocks.Select(Description).Should().Equal("p:BEFORE", "table:CELL", "p:AFTER");
        compared.Blocks.OfType<Paragraph>().SelectMany(p => p.Runs).Should().OnlyContain(run => run.Revision == RevisionKind.None);
        // This only fences existing paragraph anchors under ordinal table correspondence;
        // it does not assert structural table-move detection or a Word move policy.
        Snapshot(original).Should().Be(originalBefore); Snapshot(revised).Should().Be(revisedBefore);
    }

    private static TextDocument Document(params Block[] blocks)
    {
        var document = new TextDocument { DefaultRun = new RunFormatting { FontFamily = "Cambria", FontSizePt = 11 } };
        document.Blocks.AddRange(blocks); return document;
    }
    private static Table Table(string text)
    {
        var table = global::FreeW.Core.Model.Table.Create(1, 1); table.ColumnWidthsPt.Add(180); table.PreferredWidthPt = 180;
        table.Rows[0].Cells[0] = new TableCell(text); return table;
    }
    private static string CellText(Table table) => table.Rows.Single().Cells.Single().Paragraphs.Single().PlainText;
    private static string Description(Block block) => block switch
    { Paragraph paragraph => "p:" + paragraph.PlainText, Table table => "table:" + CellText(table), _ => "unsupported" };
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { blocks = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph });
}
