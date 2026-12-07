using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Panes;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class SelectiveParagraphReviewSessionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ActualSessionStyleRevisionCanBeResolvedWithFocusedUndoRedo(bool accept)
    {
        var (document, paragraph, session) = Create(pending: false); document.TrackRevisions = true; document.DoNotTrackFormatting = false;
        paragraph.StyleId = "Normal"; var raw = paragraph.Formatting; var run = paragraph.Runs.Single();
        session.Commands.Execute(new SetParagraphStyleCommand(0, "Heading1"));
        var revision = paragraph.ParagraphFormatRevision; revision.Should().NotBeNull();
        var entry = ParagraphEntry(session, paragraph);
        var target = session.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        target!.TopLevelBlockIndex.Should().Be(0);
        session.Review.TryResolveRevision(target, accept ? RevisionResolutionAction.Accept : RevisionResolutionAction.Reject).Should().BeTrue();
        paragraph.StyleId.Should().Be(accept ? "Heading1" : "Normal"); paragraph.ParagraphFormatRevision.Should().BeNull();
        paragraph.Formatting.Should().BeSameAs(raw); paragraph.Runs.Single().Should().BeSameAs(run);
        session.Commands.Undo().Should().BeTrue(); paragraph.StyleId.Should().Be("Heading1"); paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
        session.Commands.Redo().Should().BeTrue(); paragraph.StyleId.Should().Be(accept ? "Heading1" : "Normal");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OriginalTargetRefusesEqualMetadataReplacementOrDocumentRebinding(bool rebind)
    {
        var (document, paragraph, session) = Create(); var entry = ParagraphEntry(session, paragraph);
        var target = session.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull(); var old = paragraph.ParagraphFormatRevision;
        if (rebind)
        { var foreign = new TextDocument(); foreign.Blocks.Add(paragraph); session.LoadDocument(foreign); }
        else paragraph.ParagraphFormatRevision = old! with { };
        var current = paragraph.ParagraphFormatRevision; var notifications = 0; session.Changed += () => notifications++;
        session.Review.TryResolveRevision(target!, RevisionResolutionAction.Reject).Should().BeFalse();
        session.Review.ResolveRevisionTarget(entry).Should().BeNull();
        paragraph.StyleId.Should().Be("Heading1"); paragraph.ParagraphFormatRevision.Should().BeSameAs(current);
        session.Commands.CanUndo.Should().BeFalse(); session.Commands.CanRedo.Should().BeFalse(); notifications.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CachedPaneRowCannotResolveReplacementAtItsOldIndex(bool moveToOtherParagraph)
    {
        var (document, paragraph, session) = Create(); var entry = ParagraphEntry(session, paragraph);
        var pane = Pane(session); var state = pane.Refresh().State; state.Entries.Should().ContainSingle();
        pane.SelectIndex(0); var original = paragraph.ParagraphFormatRevision!;
        Paragraph affected;
        if (moveToOtherParagraph)
        {
            paragraph.ParagraphFormatRevision = null; affected = new Paragraph("Other") { StyleId = "Heading1",
                ParagraphFormatRevision = original with { } }; document.Blocks.Add(affected);
        }
        else { affected = paragraph; paragraph.ParagraphFormatRevision = original with { }; }
        var replacement = affected.ParagraphFormatRevision;
        var result = pane.Reject(entry);
        result.MutationApplied.Should().BeFalse(); affected.StyleId.Should().Be("Heading1");
        affected.ParagraphFormatRevision.Should().BeSameAs(replacement); session.Commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void PaneKeepsMarkAndPropertiesRowsSeparateAndOnlyResolvesTheSelectedProperties()
    {
        var (document, paragraph, session) = Create(); paragraph.MarkRevision = RevisionKind.Inserted;
        var entry = ParagraphEntry(session, paragraph); var revision = paragraph.ParagraphFormatRevision;
        var pane = Pane(session); var state = pane.Refresh().State;
        state.Entries.Where(item => item.Run is null).Select(item => item.Kind)
            .Should().BeEquivalentTo(new[] { RevisionEntryKind.Insertion, RevisionEntryKind.Formatting });
        var propertiesIndex = state.Entries.Select((item, index) => (item, index)).Single(x => x.item.Kind == RevisionEntryKind.Formatting).index;
        pane.SelectIndex(propertiesIndex); pane.RejectSelected().MutationApplied.Should().BeTrue();
        paragraph.StyleId.Should().Be("Normal"); paragraph.ParagraphFormatRevision.Should().BeNull();
        paragraph.MarkRevision.Should().Be(RevisionKind.Inserted); document.Blocks.Should().ContainSingle();
        pane.State.Entries.Should().ContainSingle().Which.Kind.Should().Be(RevisionEntryKind.Insertion);
        session.Commands.Undo().Should().BeTrue(); paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
        paragraph.MarkRevision.Should().Be(RevisionKind.Inserted);
    }

    [Fact]
    public void UnrelatedParagraphRevisionDoesNotAuthorizeAFallbackOrInvalidateTheOriginalRow()
    {
        var (document, paragraph, session) = Create(); var entry = ParagraphEntry(session, paragraph); var pane = Pane(session);
        pane.Refresh(); pane.SelectIndex(0);
        var other = new Paragraph("Unrelated"); document.Blocks.Add(other); document.TrackRevisions = true; document.DoNotTrackFormatting = false;
        session.Commands.Execute(new SetParagraphFormattingCommand(1, other.Formatting with { SpaceAfterPt = 30, SpaceAfterIsSet = true }));
        var otherRevision = other.ParagraphFormatRevision; otherRevision.Should().NotBeNull();
        pane.Reject(entry).MutationApplied.Should().BeTrue(); paragraph.StyleId.Should().Be("Normal");
        paragraph.ParagraphFormatRevision.Should().BeNull(); other.ParagraphFormatRevision.Should().BeSameAs(otherRevision);
        other.Formatting.SpaceAfterPt.Should().Be(30);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManualRunAndMarkEntriesKeepTheirSevenFieldPaneCompatibility(bool mark)
    {
        var (document, paragraph, session) = Create(pending: false); var run = paragraph.Runs.Single();
        if (mark) paragraph.MarkRevision = RevisionKind.Inserted; else run.Revision = RevisionKind.Inserted;
        var entry = new RevisionEntry(0, RevisionEntryKind.Insertion, null, null,
            mark ? FormattingMarks.Pilcrow.ToString() : run.Text, paragraph, mark ? null : run);
        var (index, kind, author, date, text, owner, selectedRun) = entry;
        index.Should().Be(0); kind.Should().Be(RevisionEntryKind.Insertion); owner.Should().BeSameAs(paragraph);
        selectedRun.Should().BeSameAs(mark ? null : run); author.Should().BeNull(); date.Should().BeNull(); text.Should().NotBeEmpty();
        var pane = Pane(session); pane.Refresh(); pane.Accept(entry).MutationApplied.Should().BeTrue();
        (mark ? paragraph.MarkRevision : run.Revision).Should().Be(RevisionKind.None);
        session.Commands.Undo().Should().BeTrue(); (mark ? paragraph.MarkRevision : run.Revision).Should().Be(RevisionKind.Inserted);
    }

    private static RevisionEntry ParagraphEntry(DocumentEditingSession session, Paragraph paragraph)
    {
        var matches = session.Review.ListRevisions().Where(entry => ReferenceEquals(entry.Paragraph, paragraph)
            && entry.Kind == RevisionEntryKind.Formatting && entry.Run is null).ToArray();
        matches.Should().ContainSingle("the production Review session must surface the paragraph-properties entry before target or pane operations are exercised");
        return matches[0];
    }
    private static ReviewingPaneSession Pane(DocumentEditingSession session) => new(
        session.Review.ListRevisions,
        new ReviewingPaneMutationActions(
            entry => session.Review.ResolveRevisionTarget(entry) is { } target && session.Review.TryResolveRevision(target, RevisionResolutionAction.Accept),
            entry => session.Review.ResolveRevisionTarget(entry) is { } target && session.Review.TryResolveRevision(target, RevisionResolutionAction.Reject),
            () => session.Review.TryResolveAllRevisions(RevisionResolutionAction.Accept),
            () => session.Review.TryResolveAllRevisions(RevisionResolutionAction.Reject)));
    private static (TextDocument, Paragraph, DocumentEditingSession) Create(bool pending = true)
    {
        var document = new TextDocument(); var original = ParagraphFormatting.Default;
        var paragraph = new Paragraph("Review paragraph") { StyleId = "Heading1",
            Formatting = original with { SpaceAfterPt = 24, SpaceAfterIsSet = true } };
        if (pending) paragraph.ParagraphFormatRevision = new ParagraphFormatRevision(original, "Review source", "2026-01-01T00:00:00Z")
            { PreviousStyle = new("Normal") };
        document.Blocks.Add(paragraph); var session = new DocumentEditingSession(() => "Review source"); session.LoadDocument(document);
        return (document, paragraph, session);
    }
}
