using System.Text.Json;

namespace FreeW.Core.Model.Tests;

public sealed class DocumentCompareTableBarrierTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LeadingOrMiddleTableDoesNotPullALaterUnchangedParagraphAcrossItsBoundary(bool beforeTable)
    {
        var original = Document(beforeTable, includeLast: false);
        var revised = Document(beforeTable, includeLast: true);
        var originalBlocks = original.Blocks.ToArray(); var revisedBlocks = revised.Blocks.ToArray();
        var originalTable = original.Blocks.OfType<Table>().Single(); var revisedTable = revised.Blocks.OfType<Table>().Single();
        var originalRows = originalTable.Rows.ToArray(); var revisedRows = revisedTable.Rows.ToArray();
        var originalRuns = AllParagraphs(original).SelectMany(p => p.Runs).ToArray();
        var revisedRuns = AllParagraphs(revised).SelectMany(p => p.Runs).ToArray();
        var originalFormats = originalRuns.Select(run => run.Formatting).ToArray();
        var revisedFormats = revisedRuns.Select(run => run.Formatting).ToArray();
        var originalSnapshot = Snapshot(original); var revisedSnapshot = Snapshot(revised);
        originalRows.Select(Text).Should().Equal("ROW_A"); revisedRows.Select(Text).Should().Equal("ROW_A", "ROW_B");
        originalRows.Concat(revisedRows).Should().OnlyContain(row => row.RowRevision == RevisionKind.None);
        originalRuns.Concat(revisedRuns).Should().OnlyContain(run => run.Revision == RevisionKind.None);

        var compared = DocumentCompare.Compare(original, revised, "Review", "2026-01-01T00:00:00Z");
        Snapshot(original).Should().Be(originalSnapshot); Snapshot(revised).Should().Be(revisedSnapshot);
        original.Blocks.Should().Equal(originalBlocks); revised.Blocks.Should().Equal(revisedBlocks);
        originalTable.Rows.Should().Equal(originalRows); revisedTable.Rows.Should().Equal(revisedRows);
        AllParagraphs(original).SelectMany(p => p.Runs).Should().Equal(originalRuns);
        AllParagraphs(revised).SelectMany(p => p.Runs).Should().Equal(revisedRuns);
        for (var index = 0; index < originalRuns.Length; index++) originalRuns[index].Formatting.Should().BeSameAs(originalFormats[index]);
        for (var index = 0; index < revisedRuns.Length; index++) revisedRuns[index].Formatting.Should().BeSameAs(revisedFormats[index]);
        var table = compared.Blocks.OfType<Table>().Should().ContainSingle().Which;
        table.Rows.Select(Text).Should().Equal("ROW_A", "ROW_B"); table.Rows[0].RowRevision.Should().Be(RevisionKind.None);
        table.Rows[1].RowRevision.Should().Be(RevisionKind.Inserted);
        table.Rows[1].RowRevisionAuthor.Should().Be("Review"); table.Rows[1].RowRevisionDateXml.Should().Be("2026-01-01T00:00:00Z");

        // FIRST feature oracle: unchanged text following a real table must remain after that
        // table, not be prematurely flushed as a deletion and then copied as an anchor again.
        compared.Blocks.Select(block => block.GetType()).Should().Equal(beforeTable
            ? new[] { typeof(Paragraph), typeof(Table), typeof(Paragraph) }
            : new[] { typeof(Table), typeof(Paragraph) });
        compared.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal(beforeTable
            ? new[] { "BEFORE", "AWAY" } : new[] { "AWAY" });
        compared.Blocks.IndexOf(table).Should().Be(beforeTable ? 1 : 0);
        AllParagraphs(compared).SelectMany(p => p.Runs).Should().OnlyContain(run => run.Revision == RevisionKind.None && run.FormatRevision == null);
        AllParagraphs(compared).Should().OnlyContain(p => p.MarkRevision == RevisionKind.None && p.ParagraphFormatRevision == null);
        TrackChanges.HasRevisions(compared).Should().BeTrue("the only revision is the genuine appended row");
        table.Should().NotBeSameAs(originalTable).And.NotBeSameAs(revisedTable);
        table.Rows[0].Should().NotBeSameAs(originalRows[0]).And.NotBeSameAs(revisedRows[0]);
        table.Rows[1].Should().NotBeSameAs(revisedRows[1]);
        Snapshot(original).Should().Be(originalSnapshot); Snapshot(revised).Should().Be(revisedSnapshot);
    }

    private static TextDocument Document(bool beforeTable, bool includeLast)
    {
        var document = new TextDocument { DefaultRun = new RunFormatting { FontFamily = "Cambria", FontSizePt = 11 } };
        if (beforeTable) document.Blocks.Add(new Paragraph("BEFORE"));
        var table = Table.Create(includeLast ? 2 : 1, 1); table.ColumnWidthsPt.Add(180); table.PreferredWidthPt = 180;
        for (var index = 0; index < table.Rows.Count; index++)
        {
            table.Rows[index].HeightPt = index == 0 ? 20 : 27;
            table.Rows[index].Cells[0] = new TableCell(index == 0 ? "ROW_A" : "ROW_B");
            var paragraph = table.Rows[index].Cells[0].Paragraphs[0];
            paragraph.Formatting = new ParagraphFormatting { SpaceAfterPt = 2, SpaceAfterIsSet = true };
            paragraph.Runs[0].Formatting = new RunFormatting { FontFamily = "Cambria", FontSizePt = 11,
                Italic = index != 0, ColorHex = index == 0 ? "#112233" : "#445566" };
        }
        document.Blocks.Add(table); document.Blocks.Add(new Paragraph("AWAY")); return document;
    }
    private static IEnumerable<Paragraph> AllParagraphs(TextDocument document) => document.Blocks.SelectMany(block => block switch
    { Paragraph paragraph => new[] { paragraph }, Table table => table.Rows.SelectMany(row => row.Cells.SelectMany(cell => cell.Paragraphs)), _ => [] });
    private static string Text(TableRow row) => row.Cells.Single().Paragraphs.Single().PlainText;
    private static string Snapshot(TextDocument document) => JsonSerializer.Serialize(new
    { blocks = document.Blocks.Cast<object>().ToArray(), styles = document.Styles.ToArray(), document.DefaultRun, document.DefaultParagraph });
}
