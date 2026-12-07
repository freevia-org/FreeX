using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class ParagraphPropertiesRecordedReviewGroupStageTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RecordedInsertSiblingRestoresTheOriginalOwnerBeforePropertiesUndoAndMovesItAfterRedo(bool accept)
    {
        var document = new TextDocument();
        var previous = ParagraphFormatting.Default with { SpaceAfterPt = 6, SpaceAfterIsSet = true };
        var current = previous with { SpaceAfterPt = 24, SpaceAfterIsSet = true };
        var revision = new ParagraphFormatRevision(previous, "Review source", "2026-01-01T00:00:00Z")
            { PreviousStyle = new("Normal") };
        var paragraph = new Paragraph("Review source") { StyleId = "Heading1", Formatting = current,
            ParagraphFormatRevision = revision };
        var run = paragraph.Runs.Single(); var runFormat = run.Formatting;
        var other = new Paragraph("Unrelated source"); var inserted = new Paragraph("Inserted before owner");
        document.Blocks.Add(paragraph); document.Blocks.Add(other);
        var session = new DocumentEditingSession(); session.LoadDocument(document); var commands = session.Commands;
        var entry = session.Review.ListRevisions().Single(item => item.Target == RevisionEntryTarget.ParagraphProperties);
        var before = commands.GetCommittedState(); var changes = 0;
        var receipts = new List<DocumentCommittedTransition>();
        commands.Changed += () => changes++;
        using var observer = commands.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);
        using (var scope = commands.BeginCommandScope())
        {
            var target = session.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
            session.Review.TryResolveRevision(target!, accept ? RevisionResolutionAction.Accept : RevisionResolutionAction.Reject)
                .Should().BeTrue();
            paragraph.ParagraphFormatRevision.Should().BeNull();
            paragraph.StyleId.Should().Be(accept ? "Heading1" : "Normal");
            commands.Execute(new InsertParagraphCommand(0, inserted));
            document.Blocks[0].Should().BeSameAs(inserted); document.Blocks[1].Should().BeSameAs(paragraph);
            // Its body address is different at the final group boundary. Only the recorded
            // reverse sequence can make this original pPr owner valid again before restoration.
            scope.Commit("Resolve paragraph and insert sibling").Should().BeTrue();
        }
        var after = commands.GetCommittedState();
        changes.Should().Be(1); receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        commands.CanUndo.Should().BeTrue(); commands.CanRedo.Should().BeFalse();

        commands.Undo().Should().BeTrue();
        document.Blocks.Should().HaveCount(2); document.Blocks[0].Should().BeSameAs(paragraph);
        document.Blocks[1].Should().BeSameAs(other); paragraph.StyleId.Should().Be("Heading1");
        paragraph.Formatting.Should().BeSameAs(current); paragraph.ParagraphFormatRevision.Should().BeSameAs(revision);
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run); run.Formatting.Should().BeSameAs(runFormat);
        commands.CanUndo.Should().BeFalse(); commands.CanRedo.Should().BeTrue();
        commands.GetCommittedState().Identity.Should().Be(before.Identity);

        commands.Redo().Should().BeTrue();
        document.Blocks.Should().HaveCount(3); document.Blocks[0].Should().BeSameAs(inserted);
        document.Blocks[1].Should().BeSameAs(paragraph); document.Blocks[2].Should().BeSameAs(other);
        paragraph.StyleId.Should().Be(accept ? "Heading1" : "Normal");
        paragraph.Formatting.Should().BeSameAs(accept ? current : previous); paragraph.ParagraphFormatRevision.Should().BeNull();
        paragraph.Runs.Should().ContainSingle().Which.Should().BeSameAs(run); run.Formatting.Should().BeSameAs(runFormat);
        run.Text.Should().Be("Review source"); other.PlainText.Should().Be("Unrelated source");
        commands.GetCommittedState().Identity.Should().Be(after.Identity);
        changes.Should().Be(3); receipts.Select(receipt => receipt.Kind).Should().Equal(
            DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
    }

}
