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

    private static (TextDocument, Paragraph, DocumentEditingSession) Create()
    {
        var document = new TextDocument(); var paragraph = new Paragraph("Properties") { StyleId = "Heading1",
            ParagraphFormatRevision = new ParagraphFormatRevision(ParagraphFormatting.Default, "Review source", "2026-01-01T00:00:00Z")
                { PreviousStyle = new("Normal") } };
        document.Blocks.Add(paragraph); var session = new DocumentEditingSession(); session.LoadDocument(document);
        return (document, paragraph, session);
    }
}
