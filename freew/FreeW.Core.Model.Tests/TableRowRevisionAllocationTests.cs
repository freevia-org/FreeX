namespace FreeW.Core.Model.Tests;

public sealed class TableRowRevisionAllocationTests
{
    [Fact]
    public void FourTimesAsManyChangedRowsUseAtMostEightTimesTheDiscoveryAllocation()
    {
        // Warm the same synchronous public path; construction/assertions are outside measurement.
        var warm = Create(32); Measure(warm.Document).Entries.Should().HaveCount(32);
        var small = Create(1000); var large = Create(4000);
        TrackChanges.HasRevisions(small.Document).Should().BeTrue();
        TrackChanges.HasRevisions(large.Document).Should().BeTrue();

        var smallResult = Measure(small.Document);
        var largeResult = Measure(large.Document);

        AssertEntriesAndSource(small, smallResult.Entries, 1000);
        AssertEntriesAndSource(large, largeResult.Entries, 4000);
        smallResult.Bytes.Should().BeGreaterThan(0);
        // Four times the public input permits twice linear allocation growth. This is not a
        // timing/benchmark threshold or an assertion about private collection implementation.
        largeResult.Bytes.Should().BeLessThanOrEqualTo(checked(smallResult.Bytes * 8),
            "four times the changed rows permits at most twice linear growth (1000-row allocation: {0} bytes)",
            smallResult.Bytes);
    }

    private static (IReadOnlyList<RevisionEntry> Entries, long Bytes) Measure(TextDocument document)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var entries = RevisionList.Enumerate(document);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        return (entries, bytes);
    }

    private static Source Create(int count)
    {
        var document = new TextDocument(); var table = Table.Create(count, 1);
        for (var index = 0; index < count; index++)
        {
            var row = table.Rows[index]; row.Cells[0] = new TableCell("ROW " + index);
            row.RowRevision = RevisionKind.Inserted; row.RowRevisionAuthor = "Review";
            row.RowRevisionDateXml = "2026-01-01T00:00:00Z";
        }
        document.Blocks.Add(table);
        return new(document, table, table.Rows.ToArray(),
            table.Rows.Select(row => row.Cells.Single().Paragraphs.Single()).ToArray(),
            table.Rows.Select(row => row.Cells.Single().Paragraphs.Single().Runs.Single()).ToArray());
    }

    private static void AssertEntriesAndSource(Source source, IReadOnlyList<RevisionEntry> entries, int count)
    {
        entries.Should().HaveCount(count);
        entries.Should().OnlyContain(entry => entry.Target == RevisionEntryTarget.TableRow
            && entry.Kind == RevisionEntryKind.Insertion && entry.Author == "Review"
            && entry.DateXml == "2026-01-01T00:00:00Z" && entry.Run == null);
        entries.Select(entry => entry.Paragraph).Should().Equal(source.Paragraphs);
        source.Document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(source.Table);
        source.Table.Rows.Should().Equal(source.Rows);
        for (var index = 0; index < count; index++)
        {
            var row = source.Rows[index]; row.Cells.Single().Paragraphs.Single().Should().BeSameAs(source.Paragraphs[index]);
            source.Paragraphs[index].Runs.Single().Should().BeSameAs(source.Runs[index]);
            source.Runs[index].Text.Should().Be("ROW " + index); source.Runs[index].Revision.Should().Be(RevisionKind.None);
            source.Runs[index].Formatting.Should().Be(RunFormatting.Default); source.Runs[index].StyleId.Should().BeNull();
            source.Runs[index].FormatRevision.Should().BeNull(); source.Paragraphs[index].MarkRevision.Should().Be(RevisionKind.None);
            source.Paragraphs[index].Formatting.Should().Be(ParagraphFormatting.Default);
            row.RowRevision.Should().Be(RevisionKind.Inserted); row.RowRevisionAuthor.Should().Be("Review");
            row.RowRevisionDateXml.Should().Be("2026-01-01T00:00:00Z");
        }
    }
    private sealed record Source(TextDocument Document, Table Table, TableRow[] Rows, Paragraph[] Paragraphs, Run[] Runs);
}
