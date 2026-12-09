namespace FreeW.Core.Model.Tests;

public sealed class TableRowRevisionDiscoverySafetyTests
{
    [Fact]
    public void DiscoveryOwnsItsRowWhileAcceptedHistoryStillOwnsCompleteMembership()
    {
        var document = new TextDocument(); var table = Table.Create(2, 1);
        table.Rows[0].Cells[0] = new TableCell("KEEP"); table.Rows[1].Cells[0] = new TableCell("CHANGE");
        var row = table.Rows[1]; row.RowRevision = RevisionKind.Inserted;
        row.RowRevisionAuthor = "Review"; row.RowRevisionDateXml = "2026-01-01T00:00:00Z";
        document.Blocks.Add(table);
        var entries = RevisionList.Enumerate(document); entries.Should().HaveCount(1); var entry = entries[0];
        var paragraph = row.Cells[0].Paragraphs[0]; var run = paragraph.Runs[0];
        var sibling = PlainRow("BEFORE_ACCEPT"); table.Rows.Add(sibling);

        // A newly added sibling does not replace the exact physical row or its source data.
        RevisionList.IsCurrent(document, entry).Should().BeTrue();
        var navigation = RevisionList.ResolveNavigationTarget(document, entry); navigation.Should().NotBeNull();
        navigation!.TablePath.Single().Row.Should().BeSameAs(row);
        var bus = new DocumentCommandBus(new Context(document));
        RevisionResolutionCoordinator.Accept(bus, document, entry).Should().BeTrue();
        row.RowRevision.Should().Be(RevisionKind.None); table.Rows[2].Should().BeSameAs(sibling);
        bus.Undo().Should().BeTrue(); row.RowRevision.Should().Be(RevisionKind.Inserted);
        table.Rows[2].Should().BeSameAs(sibling); sibling.Cells[0].PlainText.Should().Be("BEFORE_ACCEPT");
        bus.Redo().Should().BeTrue(); row.RowRevision.Should().Be(RevisionKind.None);

        // The inverse may not overwrite a membership change made after the accepted command.
        var intruder = PlainRow("AFTER_ACCEPT"); table.Rows.Add(intruder); bus.RecordExternalMutation();
        var state = bus.GetCommittedState(); var rows = table.Rows.ToArray();
        Action undo = () => bus.Undo(); undo.Should().Throw<InvalidOperationException>();
        table.Rows.Should().Equal(rows); table.Rows[2].Should().BeSameAs(sibling); table.Rows[3].Should().BeSameAs(intruder);
        row.RowRevision.Should().Be(RevisionKind.None); row.RowRevisionAuthor.Should().BeNull();
        row.Cells[0].Paragraphs[0].Should().BeSameAs(paragraph); paragraph.Runs[0].Should().BeSameAs(run);
        run.Text.Should().Be("CHANGE"); run.Revision.Should().Be(RevisionKind.None);
        bus.GetCommittedState().Should().Be(state); bus.CanUndo.Should().BeTrue();
    }

    private static TableRow PlainRow(string text)
    { var row = new TableRow(); row.Cells.Add(new TableCell(text)); return row; }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
