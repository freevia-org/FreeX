using FluentAssertions;
using FreeW.Core.Model;

namespace FreeW.Core.Model.Tests;

public sealed class TableRowRevisionReviewTests
{
    private const string Author = "Review";
    private const string Date = "2026-01-01T00:00:00Z";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APhysicalInsertedOrDeletedRowIsOneIndividuallyReviewableChange(bool inserted)
    {
        // Existing bulk behavior is an independent positive control, not the discovery oracle.
        AssertBulkResolution(inserted, accept: true);
        AssertBulkResolution(inserted, accept: false);
        var fixture = Create(inserted); fixture.AssertPending();
        TrackChanges.HasRevisions(fixture.Document).Should().BeTrue();
        var bus = new DocumentCommandBus(new Context(fixture.Document)); var initial = bus.GetCommittedState();
        bus.CanUndo.Should().BeFalse();

        var entries = RevisionList.Enumerate(fixture.Document);
        fixture.AssertPending(); bus.GetCommittedState().Should().Be(initial);
        entries.Should().HaveCount(1, "the physical row revision must be discoverable without fabricated run revisions");
        var entry = entries[0];
        entry.Kind.Should().Be(inserted ? RevisionEntryKind.Insertion : RevisionEntryKind.Deletion);
        entry.Author.Should().Be(Author); entry.DateXml.Should().Be(Date);
        entry.Paragraph.Should().BeSameAs(fixture.Row.Cells[0].Paragraphs[0]);
        entry.Run.Should().BeNull();
        RevisionList.IsCurrent(fixture.Document, entry).Should().BeTrue();
        var navigation = RevisionList.ResolveNavigationTarget(fixture.Document, entry);
        navigation.Should().NotBeNull(); navigation!.IsCurrent(fixture.Document).Should().BeTrue();
        navigation.Paragraph.Should().BeSameAs(entry.Paragraph); navigation.RootIndex.Should().Be(1);
        navigation.TablePath.Should().HaveCount(1);
        navigation.TablePath[0].Table.Should().BeSameAs(fixture.Table);
        navigation.TablePath[0].Row.Should().BeSameAs(fixture.Row); navigation.TablePath[0].RowIndex.Should().Be(1);
        navigation.TablePath[0].Cell.Should().BeSameAs(fixture.Row.Cells[0]); navigation.TablePath[0].CellIndex.Should().Be(0);

        RevisionResolutionCoordinator.Accept(bus, fixture.Document, entry).Should().BeTrue();
        fixture.AssertResolved(keepChangedRow: inserted); TrackChanges.HasRevisions(fixture.Document).Should().BeFalse();
        var accepted = bus.GetCommittedState(); accepted.Identity.Should().NotBe(initial.Identity);
        bus.Undo().Should().BeTrue(); fixture.AssertPending();
        bus.GetCommittedState().Identity.Should().Be(initial.Identity); bus.CanUndo.Should().BeFalse();
        bus.Redo().Should().BeTrue(); fixture.AssertResolved(keepChangedRow: inserted);
        bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
        bus.Undo().Should().BeTrue(); fixture.AssertPending();

        var pendingAgain = RevisionList.Enumerate(fixture.Document);
        pendingAgain.Should().HaveCount(1); pendingAgain[0].Paragraph.Should().BeSameAs(entry.Paragraph);
        RevisionResolutionCoordinator.Reject(bus, fixture.Document, pendingAgain[0]).Should().BeTrue();
        fixture.AssertResolved(keepChangedRow: !inserted); TrackChanges.HasRevisions(fixture.Document).Should().BeFalse();
        var rejected = bus.GetCommittedState(); rejected.Identity.Should().NotBe(initial.Identity);
        bus.Undo().Should().BeTrue(); fixture.AssertPending(); bus.CanUndo.Should().BeFalse();
        bus.GetCommittedState().Identity.Should().Be(initial.Identity);
        bus.Redo().Should().BeTrue(); fixture.AssertResolved(keepChangedRow: !inserted);
        bus.GetCommittedState().Identity.Should().Be(rejected.Identity);
        RevisionList.Enumerate(fixture.Document).Should().BeEmpty();
    }

    private static void AssertBulkResolution(bool inserted, bool accept)
    {
        var fixture = Create(inserted); fixture.AssertPending();
        TrackChanges.HasRevisions(fixture.Document).Should().BeTrue();
        var bus = new DocumentCommandBus(new Context(fixture.Document)); var initial = bus.GetCommittedState();
        (accept ? RevisionResolutionCoordinator.AcceptAll(bus, fixture.Document)
            : RevisionResolutionCoordinator.RejectAll(bus, fixture.Document)).Should().BeTrue();
        fixture.AssertResolved(keepChangedRow: accept == inserted);
        TrackChanges.HasRevisions(fixture.Document).Should().BeFalse();
        bus.Undo().Should().BeTrue(); fixture.AssertPending();
        bus.GetCommittedState().Identity.Should().Be(initial.Identity);
    }

    private static Fixture Create(bool inserted)
    {
        var document = new TextDocument(); var before = new Paragraph("BEFORE"); var after = new Paragraph("AFTER");
        var table = Table.Create(2, 2); table.ColumnWidthsPt.AddRange([90, 110]);
        table.Rows[0].Cells[0] = new TableCell("KEEP_LEFT"); table.Rows[0].Cells[1] = new TableCell("KEEP_RIGHT");
        table.Rows[1].Cells[0] = new TableCell("CHANGE_LEFT"); table.Rows[1].Cells[1] = new TableCell("CHANGE_RIGHT");
        table.Rows[1].HeightPt = 25; table.Rows[1].AllowBreakAcrossPages = false;
        table.Rows[1].Cells[0].Paragraphs[0].Runs[0].Formatting = new RunFormatting { FontSizePt = 11, Italic = true };
        table.Rows[1].RowRevision = inserted ? RevisionKind.Inserted : RevisionKind.Deleted;
        table.Rows[1].RowRevisionAuthor = Author; table.Rows[1].RowRevisionDateXml = Date;
        document.Blocks.AddRange([before, table, after]);
        return new(document, table, table.Rows[0], table.Rows[1], before, after, inserted);
    }

    private sealed class Fixture(TextDocument document, Table table, TableRow keep, TableRow row,
        Paragraph before, Paragraph after, bool inserted)
    {
        private readonly TableCell[] _cells = row.Cells.ToArray();
        private readonly Paragraph[] _paragraphs = row.Cells.Select(cell => cell.Paragraphs.Single()).ToArray();
        private readonly Run[] _runs = row.Cells.Select(cell => cell.Paragraphs.Single().Runs.Single()).ToArray();
        public TextDocument Document => document;
        public Table Table => table;
        public TableRow Row => row;
        public void AssertPending()
        {
            table.Rows.Should().Equal(keep, row); AssertOwnersAndValues();
            row.RowRevision.Should().Be(inserted ? RevisionKind.Inserted : RevisionKind.Deleted);
            row.RowRevisionAuthor.Should().Be(Author); row.RowRevisionDateXml.Should().Be(Date);
        }
        public void AssertResolved(bool keepChangedRow)
        {
            table.Rows.Should().Equal(keepChangedRow ? new[] { keep, row } : [keep]); AssertOwnersAndValues();
            table.Rows.Should().OnlyContain(value => value.RowRevision == RevisionKind.None
                && value.RowRevisionAuthor == null && value.RowRevisionDateXml == null);
        }
        private void AssertOwnersAndValues()
        {
            document.Blocks.Should().Equal(before, table, after);
            before.PlainText.Should().Be("BEFORE"); after.PlainText.Should().Be("AFTER");
            table.ColumnWidthsPt.Should().Equal(90, 110); keep.RowRevision.Should().Be(RevisionKind.None);
            keep.Cells.Select(cell => cell.PlainText).Should().Equal(new[] { "KEEP_LEFT", "KEEP_RIGHT" });
            row.HeightPt.Should().Be(25); row.AllowBreakAcrossPages.Should().BeFalse(); row.Cells.Should().Equal(_cells);
            for (var index = 0; index < _cells.Length; index++)
            {
                _cells[index].Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(_paragraphs[index]);
                _paragraphs[index].Runs.Should().ContainSingle().Which.Should().BeSameAs(_runs[index]);
                _runs[index].Text.Should().Be(index == 0 ? "CHANGE_LEFT" : "CHANGE_RIGHT");
                _runs[index].Revision.Should().Be(RevisionKind.None); _runs[index].FormatRevision.Should().BeNull();
                _paragraphs[index].MarkRevision.Should().Be(RevisionKind.None);
            }
            _runs[0].Formatting.Should().Be(new RunFormatting { FontSizePt = 11, Italic = true });
            document.Styles.Should().BeEmpty();
        }
    }
    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
