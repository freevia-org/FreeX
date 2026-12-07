using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Panes;
using FreeW.App.Presentation.Ribbon;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class ParagraphPropertiesPaneIdentityTests
{
    [Fact]
    public void AnOriginalRowStillSelectsItsSameSourceAfterFreshPaneEnumeration()
    {
        var (document, paragraph, session) = Create();
        var pane = new ReviewingPaneSession(session.Review.ListRevisions, new ReviewingPaneMutationActions(
            entry => session.Review.ResolveRevisionTarget(entry) is { } target && session.Review.TryResolveRevision(target, RevisionResolutionAction.Accept),
            entry => session.Review.ResolveRevisionTarget(entry) is { } target && session.Review.TryResolveRevision(target, RevisionResolutionAction.Reject),
            () => session.Review.TryResolveAllRevisions(RevisionResolutionAction.Accept),
            () => session.Review.TryResolveAllRevisions(RevisionResolutionAction.Reject)));
        var old = pane.Refresh().State.Entries.Single(); var fresh = pane.Refresh().State.Entries.Single();
        old.Should().NotBeSameAs(fresh); RevisionList.IsSameTarget(old, fresh).Should().BeTrue();
        pane.Reject(old).MutationApplied.Should().BeTrue(); paragraph.StyleId.Should().Be("Normal");
        paragraph.ParagraphFormatRevision.Should().BeNull(); session.Commands.CanUndo.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExistingFormattingStatusAndBalloonFiltersApplyToParagraphProperties(bool showFormatting)
    {
        var (document, paragraph, _) = Create(); paragraph.MarkRevision = RevisionKind.Inserted;
        var policy = ReviewDisplayPolicy.Default with { ShowFormatting = showFormatting };
        var status = ReviewWorkflowStatusPlanner.Build(document, policy, false);
        status.FormattingCount.Should().Be(1); status.InsertionCount.Should().Be(1); status.RevisionCount.Should().Be(2);
        status.VisibleReviewItemCount.Should().Be(showFormatting ? 2 : 1);
        var sources = ReviewBalloonLayoutPlanner.BuildSources(document, policy);
        sources.Count(source => source.Kind == ReviewBalloonKind.Formatting).Should().Be(showFormatting ? 1 : 0);
        sources.Count(source => source.Kind == ReviewBalloonKind.Insertion).Should().Be(1);
        var entry = RevisionList.Enumerate(document).Single(row => row.Target == RevisionEntryTarget.ParagraphProperties);
        ReviewingPaneRowPlanner.Build(entry).KindLabel.Should().Be("Formatting");
    }

    [Fact]
    public void OriginalDecisionResolvesItsSamePropertiesAfterAnEarlierRevisionShiftsItsOrdinal()
    {
        var (document, paragraph, session) = Create(); var earlier = new Paragraph("Earlier");
        document.Blocks.Insert(0, earlier); // The canonical target slot is fixed BEFORE capture.
        var entry = session.Review.ListRevisions().Single();
        var target = session.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        target!.TopLevelBlockIndex.Should().Be(1); target.Entry.Should().BeSameAs(entry);
        var original = paragraph.ParagraphFormatRevision;
        document.TrackRevisions = true; document.DoNotTrackFormatting = false;
        session.Commands.Execute(new SetParagraphFormattingCommand(0, earlier.Formatting with { SpaceAfterPt = 30, SpaceAfterIsSet = true }));
        var earlierRevision = earlier.ParagraphFormatRevision; earlierRevision.Should().NotBeNull();
        document.Blocks[1].Should().BeSameAs(paragraph); target.IsCurrent(document).Should().BeTrue();
        session.Review.TryResolveRevision(target, RevisionResolutionAction.Reject).Should().BeTrue();
        paragraph.StyleId.Should().Be("Normal"); paragraph.ParagraphFormatRevision.Should().BeNull();
        earlier.ParagraphFormatRevision.Should().BeSameAs(earlierRevision); earlier.Formatting.SpaceAfterPt.Should().Be(30);
        session.Commands.Undo().Should().BeTrue(); paragraph.ParagraphFormatRevision.Should().BeSameAs(original);
        paragraph.StyleId.Should().Be("Heading1"); earlier.ParagraphFormatRevision.Should().BeSameAs(earlierRevision);
        session.Commands.Redo().Should().BeTrue(); paragraph.StyleId.Should().Be("Normal");
        paragraph.ParagraphFormatRevision.Should().BeNull(); earlier.ParagraphFormatRevision.Should().BeSameAs(earlierRevision);
    }

    [Fact]
    public void RefreshedPaneResolvesOnlyItsOriginalRowAfterAnEarlierParagraphGainsARevision()
    {
        var (document, paragraph, session) = Create(); var earlier = new Paragraph("Earlier"); document.Blocks.Insert(0, earlier);
        var pane = new ReviewingPaneSession(session.Review.ListRevisions, new ReviewingPaneMutationActions(
            entry => session.Review.ResolveRevisionTarget(entry) is { } target && session.Review.TryResolveRevision(target, RevisionResolutionAction.Accept),
            entry => session.Review.ResolveRevisionTarget(entry) is { } target && session.Review.TryResolveRevision(target, RevisionResolutionAction.Reject),
            () => session.Review.TryResolveAllRevisions(RevisionResolutionAction.Accept),
            () => session.Review.TryResolveAllRevisions(RevisionResolutionAction.Reject)));
        var old = pane.Refresh().State.Entries.Single(); var original = paragraph.ParagraphFormatRevision;
        document.TrackRevisions = true; document.DoNotTrackFormatting = false;
        session.Commands.Execute(new SetParagraphFormattingCommand(0, earlier.Formatting with { SpaceAfterPt = 30, SpaceAfterIsSet = true }));
        var earlierRevision = earlier.ParagraphFormatRevision; earlierRevision.Should().NotBeNull();
        pane.Refresh().State.Entries.Should().HaveCount(2); document.Blocks[1].Should().BeSameAs(paragraph);
        pane.Reject(old).MutationApplied.Should().BeTrue(); paragraph.StyleId.Should().Be("Normal");
        paragraph.ParagraphFormatRevision.Should().BeNull(); earlier.ParagraphFormatRevision.Should().BeSameAs(earlierRevision);
        pane.State.Entries.Should().ContainSingle().Which.Paragraph.Should().BeSameAs(earlier);
        session.Commands.Undo().Should().BeTrue(); paragraph.ParagraphFormatRevision.Should().BeSameAs(original);
        earlier.ParagraphFormatRevision.Should().BeSameAs(earlierRevision);
        session.Commands.Redo().Should().BeTrue(); paragraph.ParagraphFormatRevision.Should().BeNull();
        earlier.ParagraphFormatRevision.Should().BeSameAs(earlierRevision); earlier.Formatting.SpaceAfterPt.Should().Be(30);
    }

    private static (TextDocument, Paragraph, DocumentEditingSession) Create()
    {
        var document = new TextDocument(); var paragraph = new Paragraph("Properties") { StyleId = "Heading1",
            ParagraphFormatRevision = new ParagraphFormatRevision(ParagraphFormatting.Default, "Review source", "2026-01-01T00:00:00Z")
                { PreviousStyle = new("Normal") } };
        document.Blocks.Add(paragraph); var session = new DocumentEditingSession(); session.LoadDocument(document);
        return (document, paragraph, session);
    }
}
