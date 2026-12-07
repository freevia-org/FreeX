using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class ParagraphPropertiesStandaloneReviewHistoryOwnerTests
{
    [Theory]
    [InlineData(false, "slot")]
    [InlineData(true, "slot")]
    [InlineData(false, "cell")]
    [InlineData(true, "cell")]
    [InlineData(false, "alias")]
    [InlineData(true, "alias")]
    [InlineData(false, "foreign-document")]
    [InlineData(true, "foreign-document")]
    public void UndoRefusesChangedOriginalOwnerBeforeRestoringAnyParagraphState(bool accept, string mutation)
    {
        var f = new Fixture(); f.Resolve(accept);
        f.Paragraph.ParagraphFormatRevision.Should().BeNull();
        f.Commands.CanUndo.Should().BeTrue(); f.Commands.CanRedo.Should().BeFalse();
        f.Move(mutation);
        var source = new SourceState(f); var committed = f.Commands.GetCommittedState();
        var changes = 0; var receipts = new List<DocumentCommittedTransition>();
        f.Commands.Changed += () => changes++;
        using var observer = f.Commands.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);
        Action undo = () => { f.Commands.Undo(); };

        undo.Should().Throw<InvalidOperationException>("Undo must refuse the admitted pPr owner after a raw ownership change");

        source.AssertUnchanged(f); changes.Should().Be(0); receipts.Should().BeEmpty();
        f.Commands.CanUndo.Should().BeTrue(); f.Commands.CanRedo.Should().BeFalse();
        f.Commands.GetCommittedState().Should().Be(committed,
            "a proved pre-source refusal must preserve history metadata rather than poison an unchanged source");
    }

    [Theory]
    [InlineData(false, "slot")]
    [InlineData(true, "slot")]
    [InlineData(false, "cell")]
    [InlineData(true, "cell")]
    [InlineData(false, "alias")]
    [InlineData(true, "alias")]
    [InlineData(false, "foreign-document")]
    [InlineData(true, "foreign-document")]
    [InlineData(false, "equal-revision")]
    [InlineData(true, "equal-revision")]
    public void RedoRefusesChangedOriginalOwnerOrEqualDataRevisionBeforeNoOpHistoryAdvance(bool accept, string mutation)
    {
        var f = new Fixture(); f.Resolve(accept); f.Commands.Undo().Should().BeTrue();
        f.Paragraph.ParagraphFormatRevision.Should().BeSameAs(f.OriginalRevision);
        f.Commands.CanUndo.Should().BeFalse(); f.Commands.CanRedo.Should().BeTrue();
        if (mutation == "equal-revision")
        {
            f.Paragraph.ParagraphFormatRevision = f.OriginalRevision with { };
            f.Paragraph.ParagraphFormatRevision.Should().NotBeSameAs(f.OriginalRevision);
        }
        else f.Move(mutation);
        var source = new SourceState(f); var committed = f.Commands.GetCommittedState();
        var changes = 0; var receipts = new List<DocumentCommittedTransition>();
        f.Commands.Changed += () => changes++;
        using var observer = f.Commands.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);
        Action redo = () => { f.Commands.Redo(); };

        redo.Should().Throw<InvalidOperationException>("a stale pPr Redo must refuse before an apparent no-op is counted as a history transition");

        source.AssertUnchanged(f); changes.Should().Be(0); receipts.Should().BeEmpty();
        f.Commands.CanUndo.Should().BeFalse(); f.Commands.CanRedo.Should().BeTrue();
        f.Commands.GetCommittedState().Should().Be(committed);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ExactOwnerRestorationAfterRefusalAllowsRetryAndKeepsUnrelatedParagraphEdit(bool accept, bool redo)
    {
        var f = new Fixture(); f.Resolve(accept);
        if (redo) f.Commands.Undo().Should().BeTrue();
        var committed = f.Commands.GetCommittedState(); f.Move("cell");
        var source = new SourceState(f); var changes = 0;
        f.Commands.Changed += () => changes++;
        Action replay = () => { if (redo) f.Commands.Redo(); else f.Commands.Undo(); };
        replay.Should().Throw<InvalidOperationException>(); source.AssertUnchanged(f);
        changes.Should().Be(0); f.Commands.GetCommittedState().Should().Be(committed);

        f.RestoreCellOwner();
        var unrelated = f.Other.Formatting with { SpaceBeforePt = 41, SpaceBeforeIsSet = true };
        f.Other.Formatting = unrelated;
        (redo ? f.Commands.Redo() : f.Commands.Undo()).Should().BeTrue();

        changes.Should().Be(1); f.Document.Blocks[0].Should().BeSameAs(f.Paragraph);
        f.Other.Formatting.Should().BeSameAs(unrelated); f.Other.PlainText.Should().Be("Unrelated source");
        f.AssertParagraph(resolved: redo, accept: accept);
        (redo ? f.Commands.Undo() : f.Commands.Redo()).Should().BeTrue();
        f.AssertParagraph(resolved: !redo, accept: accept); f.Other.Formatting.Should().BeSameAs(unrelated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrelatedParagraphValueChangeDoesNotPreventValidStandaloneUndoRedo(bool accept)
    {
        var f = new Fixture(); f.Resolve(accept);
        var unrelated = f.Other.Formatting with { SpaceBeforePt = 41, SpaceBeforeIsSet = true };
        f.Other.Formatting = unrelated;
        f.Commands.Undo().Should().BeTrue(); f.AssertParagraph(resolved: false, accept: accept);
        f.Commands.Redo().Should().BeTrue(); f.AssertParagraph(resolved: true, accept: accept);
        f.Other.Formatting.Should().BeSameAs(unrelated); f.Other.PlainText.Should().Be("Unrelated source");
    }

    private sealed class Fixture
    {
        internal readonly TextDocument Document = new();
        internal readonly TextDocument Foreign = new();
        internal readonly Paragraph Paragraph;
        internal readonly Paragraph Other = new("Unrelated source");
        internal readonly Paragraph CellSentinel = new("Cell source");
        internal readonly Paragraph ForeignSentinel = new("Foreign source");
        internal readonly Table BodyTable = Table.Create(1, 1);
        internal readonly ParagraphFormatting Current;
        internal readonly ParagraphFormatting Previous;
        internal readonly ParagraphFormatRevision OriginalRevision;
        internal readonly Run Run;
        internal readonly RunFormatting RawRun;
        internal readonly FormatRevision RunRevision;
        internal readonly DocumentCommandBus Commands;
        private readonly DocumentEditingSession _session;

        internal Fixture()
        {
            Previous = ParagraphFormatting.Default with { TabStops = new List<TabStop> { new(18) } };
            Current = Previous with { SpaceAfterPt = 24, SpaceAfterIsSet = true, TabStops = new List<TabStop> { new(36) } };
            OriginalRevision = new(Previous, "Review source", "2026-01-01T00:00:00Z") { PreviousStyle = new("Normal") };
            Paragraph = new("Review source") { StyleId = "Heading1", Formatting = Current,
                ParagraphFormatRevision = OriginalRevision, MarkRevision = RevisionKind.Inserted,
                MarkRevisionAuthor = "Mark source", MarkRevisionDateXml = "2026-01-02T00:00:00Z" };
            Run = Paragraph.Runs.Single(); RawRun = Run.Formatting;
            Run.Revision = RevisionKind.Deleted; Run.RevisionAuthor = "Run source";
            RunRevision = new(RawRun, "Run format source", "2026-01-03T00:00:00Z"); Run.FormatRevision = RunRevision;
            BodyTable.Rows[0].Cells[0].Paragraphs.Clear(); BodyTable.Rows[0].Cells[0].Paragraphs.Add(CellSentinel);
            Document.Blocks.Add(Paragraph); Document.Blocks.Add(Other); Document.Blocks.Add(BodyTable);
            Foreign.Blocks.Add(ForeignSentinel);
            _session = new DocumentEditingSession(); _session.LoadDocument(Document); Commands = _session.Commands;
        }

        internal void Resolve(bool accept)
        {
            var entry = _session.Review.ListRevisions().Single(item => ReferenceEquals(item.Paragraph, Paragraph)
                && item.Target == RevisionEntryTarget.ParagraphProperties);
            var target = _session.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
            _session.Review.TryResolveRevision(target!, accept ? RevisionResolutionAction.Accept : RevisionResolutionAction.Reject)
                .Should().BeTrue();
            AssertParagraph(resolved: true, accept: accept);
            Commands.CanUndo.Should().BeTrue(); Commands.CanRedo.Should().BeFalse();
        }

        internal void Move(string mutation)
        {
            switch (mutation)
            {
                case "slot": Document.Blocks[0] = Other; Document.Blocks[1] = Paragraph; break;
                case "cell":
                    Document.Blocks[0] = new Paragraph("Replacement source");
                    BodyTable.Rows[0].Cells[0].Paragraphs.Clear(); BodyTable.Rows[0].Cells[0].Paragraphs.Add(Paragraph); break;
                case "alias": Document.Blocks.Add(Paragraph); break;
                case "foreign-document":
                    Document.Blocks[0] = new Paragraph("Replacement source"); Foreign.Blocks.Add(Paragraph); break;
                default: throw new ArgumentOutOfRangeException(nameof(mutation));
            }
        }
        internal void RestoreCellOwner()
        {
            BodyTable.Rows[0].Cells[0].Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(Paragraph);
            BodyTable.Rows[0].Cells[0].Paragraphs.Clear(); BodyTable.Rows[0].Cells[0].Paragraphs.Add(CellSentinel);
            Document.Blocks[0] = Paragraph;
        }
        internal void AssertParagraph(bool resolved, bool accept)
        {
            Paragraph.StyleId.Should().Be(resolved && !accept ? "Normal" : "Heading1");
            Paragraph.Formatting.Should().BeSameAs(resolved && !accept ? Previous : Current);
            Paragraph.ParagraphFormatRevision.Should().BeSameAs(resolved ? null : OriginalRevision);
            Paragraph.MarkRevision.Should().Be(RevisionKind.Inserted); Paragraph.MarkRevisionAuthor.Should().Be("Mark source");
            Paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(Run);
            Run.Text.Should().Be("Review source"); Run.Formatting.Should().BeSameAs(RawRun);
            Run.Revision.Should().Be(RevisionKind.Deleted); Run.FormatRevision.Should().BeSameAs(RunRevision);
        }
    }

    private sealed class SourceState
    {
        private readonly Block[] _blocks;
        private readonly Block[] _foreignBlocks;
        private readonly Paragraph[] _cell;
        private readonly TableRow _row;
        private readonly TableCell _cellOwner;
        private readonly string? _style;
        private readonly ParagraphFormatting _formatting;
        private readonly ParagraphFormatRevision? _revision;
        private readonly ParagraphFormatting _otherFormatting;
        private readonly TabStop[] _currentTabs;
        private readonly TabStop[] _previousTabs;
        private readonly Run[] _runs;
        private readonly RunFormatting[] _runFormatting;
        private readonly RevisionKind[] _runRevisions;
        private readonly FormatRevision?[] _runFormatRevisions;
        internal SourceState(Fixture f)
        {
            _blocks = f.Document.Blocks.ToArray(); _foreignBlocks = f.Foreign.Blocks.ToArray();
            _row = f.BodyTable.Rows.Single(); _cellOwner = _row.Cells.Single(); _cell = _cellOwner.Paragraphs.ToArray();
            _style = f.Paragraph.StyleId; _formatting = f.Paragraph.Formatting; _revision = f.Paragraph.ParagraphFormatRevision;
            _currentTabs = f.Paragraph.Formatting.TabStops.ToArray();
            _previousTabs = f.OriginalRevision.PreviousParagraphFormatting.TabStops.ToArray();
            _otherFormatting = f.Other.Formatting; _runs = f.Paragraph.Runs.ToArray();
            _runFormatting = _runs.Select(run => run.Formatting).ToArray();
            _runRevisions = _runs.Select(run => run.Revision).ToArray();
            _runFormatRevisions = _runs.Select(run => run.FormatRevision).ToArray();
        }
        internal void AssertUnchanged(Fixture f)
        {
            SameObjects(f.Document.Blocks, _blocks); SameObjects(f.Foreign.Blocks, _foreignBlocks);
            f.BodyTable.Rows.Should().ContainSingle().Which.Should().BeSameAs(_row);
            _row.Cells.Should().ContainSingle().Which.Should().BeSameAs(_cellOwner);
            SameObjects(_cellOwner.Paragraphs, _cell); SameObjects(f.Paragraph.Runs, _runs);
            f.Paragraph.StyleId.Should().Be(_style); f.Paragraph.Formatting.Should().BeSameAs(_formatting);
            f.Paragraph.ParagraphFormatRevision.Should().BeSameAs(_revision); f.Other.Formatting.Should().BeSameAs(_otherFormatting);
            f.Paragraph.Formatting.TabStops.Should().Equal(_currentTabs);
            f.OriginalRevision.PreviousParagraphFormatting.TabStops.Should().Equal(_previousTabs);
            f.Paragraph.MarkRevision.Should().Be(RevisionKind.Inserted); f.Paragraph.MarkRevisionAuthor.Should().Be("Mark source");
            f.Paragraph.MarkRevisionDateXml.Should().Be("2026-01-02T00:00:00Z");
            for (var i = 0; i < _runs.Length; i++)
            {
                _runs[i].Text.Should().Be("Review source"); _runs[i].Formatting.Should().BeSameAs(_runFormatting[i]);
                _runs[i].Revision.Should().Be(_runRevisions[i]); _runs[i].FormatRevision.Should().BeSameAs(_runFormatRevisions[i]);
            }
            f.CellSentinel.PlainText.Should().Be("Cell source"); f.ForeignSentinel.PlainText.Should().Be("Foreign source");
        }
        private static void SameObjects<T>(IEnumerable<T> actual, IReadOnlyList<T> expected) where T : class
        {
            var items = actual.ToArray(); items.Should().HaveCount(expected.Count);
            for (var i = 0; i < items.Length; i++) items[i].Should().BeSameAs(expected[i]);
        }
    }

}
