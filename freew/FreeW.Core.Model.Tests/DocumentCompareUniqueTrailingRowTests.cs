namespace FreeW.Core.Model.Tests;

public sealed class DocumentCompareUniqueTrailingRowTests
{
    private const string Author = "Review";
    private const string Date = "2026-01-01T00:00:00Z";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UniqueTrailingAppendOrDeletionIsARowRevisionWithBothReviewOutcomes(bool append)
    {
        var original = Document(includeLast: !append); var revised = Document(includeLast: append);
        var originalBefore = new SourceWitness(original); var revisedBefore = new SourceWitness(revised);
        Rows(original).Select(Text).Distinct(StringComparer.Ordinal).Should().HaveCount(Rows(original).Count);
        Rows(revised).Select(Text).Distinct(StringComparer.Ordinal).Should().HaveCount(Rows(revised).Count);
        Text(Rows(original)[0]).Should().Be("KEEP_ALPHA"); Text(Rows(revised)[0]).Should().Be("KEEP_ALPHA");
        var compared = DocumentCompare.Compare(original, revised, Author, Date);
        originalBefore.AssertCurrent(); revisedBefore.AssertCurrent();
        var pending = Rows(compared).ToArray();
        pending.Select(Text).Should().Equal("KEEP_ALPHA", "ADDED_BRAVO");
        pending[0].RowRevision.Should().Be(RevisionKind.None);
        pending[1].RowRevision.Should().Be(append ? RevisionKind.Inserted : RevisionKind.Deleted,
            "an unambiguous trailing row is a structural comparison change, not an unmarked revised-table clone");
        pending[1].RowRevisionAuthor.Should().Be(Author); pending[1].RowRevisionDateXml.Should().Be(Date);
        TrackChanges.HasRevisions(compared).Should().BeTrue();
        pending[0].Should().NotBeSameAs(Rows(original)[0]).And.NotBeSameAs(Rows(revised)[0]);
        var bus = new DocumentCommandBus(new Context(compared)); var before = bus.GetCommittedState();
        RevisionResolutionCoordinator.AcceptAll(bus, compared).Should().BeTrue();
        Rows(compared).Select(Text).Should().Equal(append ? ["KEEP_ALPHA", "ADDED_BRAVO"] : ["KEEP_ALPHA"]);
        Rows(compared).Should().OnlyContain(row => row.RowRevision == RevisionKind.None);
        var accepted = bus.GetCommittedState(); accepted.Identity.Should().NotBe(before.Identity);
        bus.Undo().Should().BeTrue(); Rows(compared).Should().Equal(pending);
        pending[1].RowRevision.Should().Be(append ? RevisionKind.Inserted : RevisionKind.Deleted);
        bus.GetCommittedState().Identity.Should().Be(before.Identity);
        bus.Redo().Should().BeTrue(); bus.GetCommittedState().Identity.Should().Be(accepted.Identity);
        bus.Undo().Should().BeTrue(); Rows(compared).Should().Equal(pending);
        RevisionResolutionCoordinator.RejectAll(bus, compared).Should().BeTrue();
        Rows(compared).Select(Text).Should().Equal(append ? ["KEEP_ALPHA"] : ["KEEP_ALPHA", "ADDED_BRAVO"]);
        Rows(compared).Should().OnlyContain(row => row.RowRevision == RevisionKind.None);
        bus.Undo().Should().BeTrue(); Rows(compared).Should().Equal(pending);
        pending[1].RowRevision.Should().Be(append ? RevisionKind.Inserted : RevisionKind.Deleted);
        bus.Redo().Should().BeTrue();
        Rows(compared).Select(Text).Should().Equal(append ? ["KEEP_ALPHA"] : ["KEEP_ALPHA", "ADDED_BRAVO"]);
        originalBefore.AssertCurrent(); revisedBefore.AssertCurrent();
    }

    [Fact]
    public void IdenticalUniqueOrderedRowsStayUnmarkedAndDetached()
    {
        var original = Document(true); var revised = Document(true);
        var originalBefore = new SourceWitness(original); var revisedBefore = new SourceWitness(revised);
        var compared = DocumentCompare.Compare(original, revised, Author, Date);
        Rows(compared).Select(Text).Should().Equal("KEEP_ALPHA", "ADDED_BRAVO");
        TrackChanges.HasRevisions(compared).Should().BeFalse();
        for (var index = 0; index < 2; index++)
        {
            Rows(compared)[index].Should().NotBeSameAs(Rows(original)[index]).And.NotBeSameAs(Rows(revised)[index]);
            Rows(compared)[index].Cells[0].Paragraphs[0].Runs[0].Should()
                .NotBeSameAs(Rows(original)[index].Cells[0].Paragraphs[0].Runs[0]);
        }
        var bus = new DocumentCommandBus(new Context(compared)); var before = bus.GetCommittedState();
        RevisionResolutionCoordinator.AcceptAll(bus, compared).Should().BeFalse();
        RevisionResolutionCoordinator.RejectAll(bus, compared).Should().BeFalse(); bus.CanUndo.Should().BeFalse();
        bus.GetCommittedState().Identity.Should().Be(before.Identity);
        originalBefore.AssertCurrent(); revisedBefore.AssertCurrent();
    }

    private static TextDocument Document(bool includeLast)
    {
        var document = new TextDocument(); var table = Table.Create(includeLast ? 2 : 1, 1);
        table.ColumnWidthsPt.Add(180);
        for (var index = 0; index < table.Rows.Count; index++)
        {
            table.Rows[index].HeightPt = index == 0 ? 20 : 27;
            table.Rows[index].Cells[0] = new TableCell(index == 0 ? "KEEP_ALPHA" : "ADDED_BRAVO");
            table.Rows[index].Cells[0].Paragraphs[0].Runs[0].Formatting = new RunFormatting
                { FontSizePt = 11, Italic = index != 0, ColorHex = index == 0 ? "#112233" : "#445566" };
        }
        document.Blocks.Add(table); return document;
    }
    private static List<TableRow> Rows(TextDocument document) => document.Blocks.OfType<Table>().Single().Rows;
    private static string Text(TableRow row) => row.Cells.Single().Paragraphs.Single().PlainText;
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document => document; }
    private sealed class SourceWitness
    {
        private readonly TextDocument _document;
        private readonly Table _table;
        private readonly TableRow[] _rows;
        private readonly TableCell[] _cells;
        private readonly Paragraph[] _paragraphs;
        private readonly Run[] _runs;
        private readonly string[] _texts;
        private readonly RunFormatting[] _formatting;
        private readonly double?[] _heights;
        private readonly double[] _widths;
        public SourceWitness(TextDocument document)
        {
            _document = document; _table = document.Blocks.OfType<Table>().Single(); _rows = _table.Rows.ToArray();
            _cells = _rows.Select(row => row.Cells.Single()).ToArray(); _paragraphs = _cells.Select(cell => cell.Paragraphs.Single()).ToArray();
            _runs = _paragraphs.Select(p => p.Runs.Single()).ToArray(); _texts = _runs.Select(run => run.Text).ToArray();
            _formatting = _runs.Select(run => run.Formatting).ToArray(); _heights = _rows.Select(row => row.HeightPt).ToArray();
            _widths = _table.ColumnWidthsPt.ToArray();
        }
        public void AssertCurrent()
        {
            _document.Blocks.Should().ContainSingle().Which.Should().BeSameAs(_table); _table.Rows.Should().Equal(_rows);
            _table.ColumnWidthsPt.Should().Equal(_widths);
            for (var index = 0; index < _rows.Length; index++)
            {
                _rows[index].Cells.Should().ContainSingle().Which.Should().BeSameAs(_cells[index]);
                _rows[index].HeightPt.Should().Be(_heights[index]); _rows[index].RowRevision.Should().Be(RevisionKind.None);
                _rows[index].RowRevisionAuthor.Should().BeNull(); _rows[index].RowRevisionDateXml.Should().BeNull();
                _cells[index].Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(_paragraphs[index]);
                _paragraphs[index].Runs.Should().ContainSingle().Which.Should().BeSameAs(_runs[index]);
                _runs[index].Text.Should().Be(_texts[index]); _runs[index].Formatting.Should().BeSameAs(_formatting[index]);
                _runs[index].Revision.Should().Be(RevisionKind.None); _runs[index].FormatRevision.Should().BeNull();
            }
        }
    }
}
