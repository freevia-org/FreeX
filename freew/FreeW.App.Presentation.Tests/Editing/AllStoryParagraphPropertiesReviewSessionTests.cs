using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Panes;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class AllStoryParagraphPropertiesReviewSessionTests
{
    [Theory]
    [InlineData("cell", true)]
    [InlineData("nested", false)]
    [InlineData("header", true)]
    [InlineData("ordered-footer", false)]
    [InlineData("footnote", false)]
    [InlineData("ordered-endnote", true)]
    [InlineData("shape", false)]
    [InlineData("group", true)]
    public void ExplicitPortableReviewTargetResolvesTheOriginalNonbodyOwnerWithUndoRedo(string surface, bool accept)
    {
        var f = Fixture.Create(surface); f.Validate(); var entry = PropertiesEntry(f);
        var target = f.Session.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        var run = f.Source.Runs[0]; var rawRun = run.Formatting;
        f.Session.Review.TryResolveRevision(target!, accept ? RevisionResolutionAction.Accept : RevisionResolutionAction.Reject).Should().BeTrue();
        AssertResolved(f, true, accept);
        f.Source.Runs[0].Should().BeSameAs(run); run.Formatting.Should().BeSameAs(rawRun);
        f.Session.Commands.Undo().Should().BeTrue(); AssertResolved(f, false, accept);
        f.Session.Commands.Redo().Should().BeTrue(); AssertResolved(f, true, accept);
        f.Source.Runs[0].Should().BeSameAs(run); run.Formatting.Should().BeSameAs(rawRun);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CachedPaneSelectionMatchesFreshCanonicalSharedPartWitnesses(bool ordered)
    {
        var f = Fixture.Create(ordered ? "ordered-footer" : "header");
        var story = f.Document.Footer ?? f.Document.Header!;
        // One Word header part can be shared by same-role default/even header routes.
        f.Document.Footer = null; f.Document.Header = story; f.Document.EvenHeader = story;
        f.Validate(); var original = PropertiesEntry(f); var pane = Pane(f.Session);
        var state = pane.Refresh().State;
        state.Entries.Count(entry => entry.Target == RevisionEntryTarget.ParagraphProperties).Should().Be(1);
        state.Entries.Count(entry => entry.Target != RevisionEntryTarget.ParagraphProperties).Should().Be(6);
        var index = state.Entries.Select((entry, ordinal) => (entry, ordinal))
            .Single(pair => pair.entry.Target == RevisionEntryTarget.ParagraphProperties).ordinal;
        pane.SelectIndex(index); pane.Refresh();
        RevisionList.IsSameTarget(original, pane.State.SelectedRevision!).Should().BeTrue();
        pane.Reject(original).MutationApplied.Should().BeTrue(); AssertResolved(f, true, false);
        f.Session.Commands.Undo().Should().BeTrue(); AssertResolved(f, false, false);
        f.Document.Header.Should().BeSameAs(story); f.Document.EvenHeader.Should().BeSameAs(story);
    }

    [Theory]
    [InlineData("footnote")]
    [InlineData("group")]
    public void CachedSessionAndPaneTargetsRefuseAReplacedCanonicalNoteOrShapeAnchor(string surface)
    {
        var f = Fixture.Create(surface); f.Validate(); var entry = PropertiesEntry(f);
        var target = f.Session.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        var pane = Pane(f.Session); pane.Refresh();
        var restore = f.ReplaceOwner(); var state = new SourceState(f); var changed = 0;
        f.Session.Changed += () => changed++;
        f.Session.Review.TryResolveRevision(target!, RevisionResolutionAction.Reject).Should().BeFalse();
        pane.Reject(entry).MutationApplied.Should().BeFalse(); state.AssertUnchanged(f);
        changed.Should().Be(0); f.Session.Commands.CanUndo.Should().BeFalse(); f.Session.Commands.CanRedo.Should().BeFalse();
        restore(); f.Session.Review.TryResolveRevision(target!, RevisionResolutionAction.Reject).Should().BeTrue();
        AssertResolved(f, true, false);
    }

    [Theory]
    [InlineData("ordered-endnote", false)]
    [InlineData("group", true)]
    public void StandaloneReviewHistoryRejectsTheWrongOwnerWithoutConsumingTheEntry(string surface, bool redo)
    {
        var f = Fixture.Create(surface); f.Validate(); var entry = PropertiesEntry(f);
        var target = f.Session.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        f.Session.Review.TryResolveRevision(target!, RevisionResolutionAction.Reject).Should().BeTrue();
        if (redo) f.Session.Commands.Undo().Should().BeTrue();
        var restore = f.ReplaceOwner(); var state = new SourceState(f); var before = f.Session.Commands.GetCommittedState();
        var changed = 0; var receipts = new List<DocumentCommittedTransition>(); f.Session.Changed += () => changed++;
        using var observation = f.Session.Commands.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);
        Action replay = () => { if (redo) f.Session.Commands.Redo(); else f.Session.Commands.Undo(); };
        replay.Should().Throw<InvalidOperationException>(); state.AssertUnchanged(f); changed.Should().Be(0); receipts.Should().BeEmpty();
        f.Session.Commands.CanUndo.Should().Be(!redo); f.Session.Commands.CanRedo.Should().Be(redo);
        f.Session.Commands.GetCommittedState().Should().Be(before);
        restore(); (redo ? f.Session.Commands.Redo() : f.Session.Commands.Undo()).Should().BeTrue();
        AssertResolved(f, redo, false);
    }

    [Fact]
    public void PortableBulkReviewSettlesGroupedRunMarkAndPropertiesWithOriginalGraphUndoRedo()
    {
        var f = Fixture.Create("group"); f.Validate(); PropertiesEntry(f);
        var source = new SourceState(f); var run = f.Source.Runs[0]; var rawRun = run.Formatting;
        var markAuthor = f.Source.MarkRevisionAuthor; var markDate = f.Source.MarkRevisionDateXml;
        var runAuthor = run.RevisionAuthor; var runDate = run.RevisionDateXml;
        var blocks = f.Document.Blocks.ToArray(); var body = (Paragraph)blocks[0]; var bodyRuns = body.Runs.ToArray();
        var carrier = (Paragraph)blocks[1]; var carrierRuns = carrier.Runs.ToArray(); var anchor = carrierRuns[1];
        var outer = anchor.DrawingGroup!; var outerChildren = outer.Children.Cast<object>().ToArray();
        var inner = (DrawingGroup)outerChildren[0]; var innerChildren = inner.Children.Cast<object>().ToArray();
        var shape = (Shape)innerChildren[0]; var shapeParagraphs = shape.TextParagraphs.ToArray();
        var before = f.Session.Commands.GetCommittedState().Identity;

        f.Session.Review.TryResolveAllRevisions(RevisionResolutionAction.Reject).Should().BeTrue();
        AssertFullResolution();
        var accepted = f.Session.Commands.GetCommittedState().Identity; accepted.Should().NotBe(before);
        f.Session.Commands.CanUndo.Should().BeTrue(); f.Session.Commands.CanRedo.Should().BeFalse();

        f.Session.Commands.Undo().Should().BeTrue();
        source.AssertUnchanged(f); AssertResolved(f, false, false); AssertPhysicalGraph();
        run.Formatting.Should().BeSameAs(rawRun);
        run.RevisionAuthor.Should().Be(runAuthor); run.RevisionDateXml.Should().Be(runDate);
        f.Source.MarkRevisionAuthor.Should().Be(markAuthor); f.Source.MarkRevisionDateXml.Should().Be(markDate);
        f.Session.Commands.GetCommittedState().Identity.Should().Be(before);
        f.Session.Commands.CanUndo.Should().BeFalse(); f.Session.Commands.CanRedo.Should().BeTrue();

        f.Session.Commands.Redo().Should().BeTrue(); AssertFullResolution();
        f.Session.Commands.GetCommittedState().Identity.Should().Be(accepted);
        f.Session.Commands.CanUndo.Should().BeTrue(); f.Session.Commands.CanRedo.Should().BeFalse();

        void AssertFullResolution()
        {
            f.Source.StyleId.Should().Be("Prior"); f.Source.Formatting.Should().BeSameAs(f.Previous);
            f.Source.ParagraphFormatRevision.Should().BeNull();
            f.Source.MarkRevision.Should().Be(RevisionKind.None);
            f.Source.MarkRevisionAuthor.Should().BeNull(); f.Source.MarkRevisionDateXml.Should().BeNull();
            f.Source.Runs.Should().ContainSingle().Which.Should().BeSameAs(run);
            run.Text.Should().Be("same literal"); run.Revision.Should().Be(RevisionKind.None);
            run.RevisionAuthor.Should().BeNull(); run.RevisionDateXml.Should().BeNull();
            run.FormatRevision.Should().BeNull(); run.Formatting.Should().BeSameAs(f.RunRevision.PreviousFormatting);
            anchor.Text.Should().BeEmpty(); AssertPhysicalGraph();
            f.Session.Review.ListRevisions().Should().BeEmpty(); TrackChanges.HasRevisions(f.Document).Should().BeFalse();
        }
        void AssertPhysicalGraph()
        {
            f.Document.Blocks.Should().Equal(blocks, (a, b) => ReferenceEquals(a, b));
            body.Runs.Should().Equal(bodyRuns, (a, b) => ReferenceEquals(a, b)); body.PlainText.Should().Be("BODY TRAP");
            carrier.Runs.Should().Equal(carrierRuns, (a, b) => ReferenceEquals(a, b));
            anchor.DrawingGroup.Should().BeSameAs(outer);
            outer.Children.Cast<object>().Should().Equal(outerChildren, (a, b) => ReferenceEquals(a, b));
            inner.Children.Cast<object>().Should().Equal(innerChildren, (a, b) => ReferenceEquals(a, b));
            shape.TextParagraphs.Should().Equal(shapeParagraphs, (a, b) => ReferenceEquals(a, b));
        }
    }

    private static RevisionEntry PropertiesEntry(Fixture f)
    {
        var entries = f.Session.Review.ListRevisions().Where(entry => entry.Target == RevisionEntryTarget.ParagraphProperties
            && ReferenceEquals(entry.Paragraph, f.Source)).ToArray();
        entries.Should().ContainSingle("the canonical nonbody pPr row must exist before target/pane/history behavior is exercised");
        return entries[0];
    }
    private static ReviewingPaneSession Pane(DocumentEditingSession session) => new(session.Review.ListRevisions,
        new(entry => session.Review.ResolveRevisionTarget(entry) is { } target && session.Review.TryResolveRevision(target, RevisionResolutionAction.Accept),
            entry => session.Review.ResolveRevisionTarget(entry) is { } target && session.Review.TryResolveRevision(target, RevisionResolutionAction.Reject),
            () => session.Review.TryResolveAllRevisions(RevisionResolutionAction.Accept),
            () => session.Review.TryResolveAllRevisions(RevisionResolutionAction.Reject)));
    private static void AssertResolved(Fixture f, bool resolved, bool accept)
    {
        f.Source.StyleId.Should().Be(resolved && !accept ? "Prior" : "Current");
        f.Source.Formatting.Should().BeSameAs(resolved && !accept ? f.Previous : f.Current);
        f.Source.ParagraphFormatRevision.Should().BeSameAs(resolved ? null : f.Revision);
        f.Source.MarkRevision.Should().Be(RevisionKind.Inserted); f.Source.Runs[0].Revision.Should().Be(RevisionKind.Deleted);
        f.Source.Runs[0].FormatRevision.Should().BeSameAs(f.RunRevision); f.Source.Runs[0].Text.Should().Be("same literal");
        ((Paragraph)f.Document.Blocks[0]).Runs[0].Text.Should().Be("BODY TRAP");
    }
    private static Table Cell(Paragraph source, bool nested = false)
    {
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        if (!nested) cell.Paragraphs.Add(source);
        else { cell.Paragraphs.Add(new Paragraph("before")); cell.Paragraphs.Add(new Paragraph("after")); cell.NestedTables.Add(Cell(source)); cell.NestedTableParagraphOffsets.Add(1); }
        return table;
    }
    private sealed class Fixture
    {
        internal required TextDocument Document;
        internal required Paragraph Source;
        internal required DocumentEditingSession Session;
        internal required ParagraphFormatRevision Revision;
        internal required FormatRevision RunRevision;
        internal required ParagraphFormatting Current;
        internal ParagraphFormatting Previous => Revision.PreviousParagraphFormatting;
        internal Action Validate = () => { };
        internal Func<Action> ReplaceOwner = () => throw new InvalidOperationException("No replacement defined for this fixture.");
        internal static Fixture Create(string surface)
        {
            var document = new TextDocument(); document.Blocks.Add(new Paragraph("BODY TRAP"));
            document.Styles["Prior"] = new DocumentStyle { Id = "Prior", Name = "Prior" };
            document.Styles["Current"] = new DocumentStyle { Id = "Current", Name = "Current" };
            var current = ParagraphFormatting.Default with { SpaceAfterPt = 24, SpaceAfterIsSet = true };
            var revision = new ParagraphFormatRevision(ParagraphFormatting.Default, "Review source", "2026-01-01T00:00:00Z") { PreviousStyle = new("Prior") };
            var runRevision = new FormatRevision(RunFormatting.Default, "Run source", "2026-01-02T00:00:00Z");
            var source = new Paragraph("same literal") { StyleId = "Current", Formatting = current,
                ParagraphFormatRevision = revision, MarkRevision = RevisionKind.Inserted };
            source.Runs[0].Revision = RevisionKind.Deleted; source.Runs[0].FormatRevision = runRevision;
            var session = new DocumentEditingSession();
            var f = new Fixture { Document = document, Source = source, Session = session, Revision = revision, RunRevision = runRevision, Current = current };
            if (surface is "cell" or "nested")
            {
                var table = Cell(source, surface == "nested"); document.Blocks.Add(table);
                var owner = surface == "nested" ? ParagraphFormattingTarget.ForCellPath(document, 1, [(0, 0, 0)], 0, 0, 0, source)
                    : ParagraphFormattingTarget.ForCell(document, 1, 0, 0, 0, source);
                f.Validate = () => owner.IsCurrent.Should().BeTrue();
            }
            else if (surface is "header" or "ordered-footer")
            {
                var story = surface == "header" ? new HeaderFooter { Paragraphs = { source } } : HeaderFooter.FromOrderedBlocks([Cell(source)]);
                if (surface == "header") document.Header = story; else document.Footer = story;
                f.Validate = () => { HeaderFooter.ValidateOrderedDocumentOwnership(document); story.EnsureValidStructure(); };
            }
            else if (surface == "footnote")
            {
                var note = new Footnote(7) { Content = { source } }; document.Footnotes[7] = note;
                ((Paragraph)document.Blocks[0]).Runs.Add(Run.FootnoteReference(7));
                f.Validate = () => NoteStoryOwner.Capture(document, 7, true).ParagraphAddress(source).IsCurrent.Should().BeTrue();
                f.ReplaceOwner = () => { document.Footnotes[7] = new Footnote(7) { Content = { source } }; return () => document.Footnotes[7] = note; };
            }
            else if (surface == "ordered-endnote")
            {
                var root = Cell(source); var note = Endnote.FromOrderedBlocks(7, [root]); document.Endnotes[7] = note;
                ((Paragraph)document.Blocks[0]).Runs.Add(Run.EndnoteReference(7));
                f.Validate = () => { note.EnsureValidStructure(); NoteStoryOwner.Capture(document, 7, false).ParagraphAddress(source).IsCurrent.Should().BeTrue(); };
                f.ReplaceOwner = () => { document.Endnotes[7] = Endnote.FromOrderedBlocks(7, [root]); return () => document.Endnotes[7] = note; };
            }
            else
            {
                var shape = new Shape(ShapeKind.TextBox, 100, 50); shape.TextParagraphs.Add(source);
                var inner = new DrawingGroup(); inner.Children.Add(shape); var outer = new DrawingGroup(); outer.Children.Add(inner);
                var anchor = surface == "shape" ? Run.FromShape(shape) : Run.FromDrawingGroup(outer);
                var host = new Paragraph("Shape carrier"); host.Runs.Add(anchor); document.Blocks.Add(host);
                f.Validate = () => document.Blocks[1].Should().BeSameAs(host);
                f.ReplaceOwner = () =>
                {
                    var copy = DocumentModelCloner.CloneRun(anchor, RevisionClonePolicy.Preserve);
                    anchor.Shape = copy.Shape; anchor.DrawingGroup = copy.DrawingGroup;
                    return () => { anchor.Shape = surface == "shape" ? shape : null; anchor.DrawingGroup = surface == "group" ? outer : null; };
                };
            }
            session.LoadDocument(document); return f;
        }
    }
    private sealed class SourceState
    {
        private readonly Block[] _blocks;
        private readonly KeyValuePair<int, Footnote>[] _footnotes;
        private readonly KeyValuePair<int, Endnote>[] _endnotes;
        private readonly string? _style;
        private readonly ParagraphFormatting _formatting;
        private readonly ParagraphFormatRevision? _revision;
        private readonly Run[] _runs;
        internal SourceState(Fixture f)
        { _blocks = f.Document.Blocks.ToArray(); _footnotes = f.Document.Footnotes.ToArray(); _endnotes = f.Document.Endnotes.ToArray();
            _style = f.Source.StyleId; _formatting = f.Source.Formatting; _revision = f.Source.ParagraphFormatRevision; _runs = f.Source.Runs.ToArray(); }
        internal void AssertUnchanged(Fixture f)
        {
            f.Document.Blocks.Should().Equal(_blocks, (a, b) => ReferenceEquals(a, b));
            f.Document.Footnotes.ToArray().Should().Equal(_footnotes, (a, b) => a.Key == b.Key && ReferenceEquals(a.Value, b.Value));
            f.Document.Endnotes.ToArray().Should().Equal(_endnotes, (a, b) => a.Key == b.Key && ReferenceEquals(a.Value, b.Value));
            f.Source.StyleId.Should().Be(_style); f.Source.Formatting.Should().BeSameAs(_formatting); f.Source.ParagraphFormatRevision.Should().BeSameAs(_revision);
            f.Source.Runs.Should().Equal(_runs, (a, b) => ReferenceEquals(a, b));
            f.Source.Runs[0].Revision.Should().Be(RevisionKind.Deleted); f.Source.Runs[0].FormatRevision.Should().BeSameAs(f.RunRevision);
            ((Paragraph)f.Document.Blocks[0]).Runs[0].Text.Should().Be("BODY TRAP");
        }
    }
}
