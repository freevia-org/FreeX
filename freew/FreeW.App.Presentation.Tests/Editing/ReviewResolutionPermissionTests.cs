using System.Text.Json;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class ReviewResolutionPermissionTests
{
    [Fact]
    public void ResolutionOperationIsAppendedWithoutChangingExistingNumericValues()
    {
        new[] { RestrictEditingOperationKind.BodyTextEdit, RestrictEditingOperationKind.BodyTextDelete,
            RestrictEditingOperationKind.ProofingReplacement, RestrictEditingOperationKind.BodyFormatting,
            RestrictEditingOperationKind.CommentInsert, RestrictEditingOperationKind.CommentReply,
            RestrictEditingOperationKind.CommentResolve, RestrictEditingOperationKind.CommentDelete,
            RestrictEditingOperationKind.FormFieldEdit, RestrictEditingOperationKind.HistoryUndo,
            RestrictEditingOperationKind.HistoryRedo, RestrictEditingOperationKind.RevisionResolution }
            .Select(operation => (int)operation).Should().Equal(Enumerable.Range(0, 12));
    }

    [Theory]
    [InlineData(ProtectionMode.None, false, RestrictEditingBlockReason.None)]
    [InlineData(ProtectionMode.ReadOnly, false, RestrictEditingBlockReason.ReadOnly)]
    [InlineData(ProtectionMode.TrackChangesOnly, false, RestrictEditingBlockReason.TrackChangesOnly)]
    [InlineData(ProtectionMode.CommentsOnly, false, RestrictEditingBlockReason.CommentsOnly)]
    [InlineData(ProtectionMode.FillingForms, false, RestrictEditingBlockReason.FillingForms)]
    [InlineData(ProtectionMode.None, true, RestrictEditingBlockReason.MarkedAsFinal)]
    public void ResolutionHasItsOwnExplicitPolicyDecision(ProtectionMode mode, bool final, RestrictEditingBlockReason reason)
    {
        var policy = RestrictEditingEnforcementPolicy.From(new ProtectionSettings(mode), final);
        var decision = policy.DecisionFor(RestrictEditingOperationKind.RevisionResolution);
        decision.Operation.Should().Be(RestrictEditingOperationKind.RevisionResolution);
        decision.IsAllowed.Should().Be(reason == RestrictEditingBlockReason.None);
        decision.BlockReason.Should().Be(reason);
        decision.RequiresTrackedChanges.Should().BeFalse("settling existing revisions is not a new tracked edit");
        if (mode == ProtectionMode.TrackChangesOnly)
        {
            policy.DecisionFor(RestrictEditingOperationKind.BodyFormatting).IsAllowed.Should().BeTrue();
            policy.DecisionFor(RestrictEditingOperationKind.BodyFormatting).RequiresTrackedChanges.Should().BeTrue();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnprotectedQueryDoesNotRequireTrackingOnOrOff(bool tracking)
    {
        var owner = new DocumentEditingSession(); owner.Document.TrackRevisions = tracking;
        var before = owner.Commands.GetCommittedState();
        owner.Review.CanResolveRevisions.Should().BeTrue();
        owner.Document.TrackRevisions.Should().Be(tracking);
        owner.Commands.GetCommittedState().Should().Be(before);
        owner.Commands.CanUndo.Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BoundViewQueriesTheLiveCanonicalProtectionWithoutMutatingTheProjection(bool note)
    {
        var (owner, view, paragraph) = Bound(note);
        view.Review.CanResolveRevisions.Should().BeTrue();
        var revision = paragraph.ParagraphFormatRevision;
        var entry = view.Review.ListRevisions().Single();
        var target = view.Review.ResolveRevisionTarget(entry); target.Should().NotBeNull();
        var changes = 0; owner.Commands.Changed += () => changes++;
        owner.Document.Protection = new(ProtectionMode.ReadOnly);
        if (note) view.Document.Protection.Mode.Should().Be(ProtectionMode.None, "no owner notification refreshed this projection");
        var before = owner.Commands.GetCommittedState();
        view.Review.CanResolveRevisions.Should().BeFalse();
        view.Review.TryResolveRevision(target!, RevisionResolutionAction.Reject).Should().BeFalse();
        view.Review.TryResolveAllRevisions(RevisionResolutionAction.Accept).Should().BeFalse();
        paragraph.ParagraphFormatRevision.Should().BeSameAs(revision); paragraph.StyleId.Should().Be("Heading1");
        changes.Should().Be(0); owner.Commands.GetCommittedState().Should().Be(before);
        owner.Document.Protection = ProtectionSettings.Unprotected; owner.Document.MarkedAsFinal = true;
        view.Review.CanResolveRevisions.Should().BeFalse();
        owner.Document.MarkedAsFinal = false;
        view.Review.CanResolveRevisions.Should().BeTrue();
        view.Commands.DetachBinding();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RetiredBindingsFailClosedEvenWhenTheRetainedDocumentIsUnprotected(bool note, bool replaceOwner)
    {
        var (owner, view, paragraph) = Bound(note);
        var originalDocument = owner.Document;
        var originalRevision = paragraph.ParagraphFormatRevision;
        var target = view.Review.ResolveRevisionTarget(view.Review.ListRevisions().Single()); target.Should().NotBeNull();
        if (replaceOwner) owner.LoadDocument(TextDocument.CreateEmpty()); else view.Commands.DetachBinding();
        var before = JsonSerializer.Serialize((object)paragraph);
        var commands = owner.Commands; var state = commands.GetCommittedState(); var changes = 0;
        commands.Changed += () => changes++;
        var receipts = new List<DocumentCommittedTransition>();
        using var observer = commands.ObserveCommittedTransitions(receipts.Add, fault => throw fault.Exception);

        view.Review.CanResolveRevisions.Should().BeFalse();
        view.Review.TryResolveRevision(target!, RevisionResolutionAction.Reject).Should().BeFalse();
        view.Review.TryResolveAllRevisions(RevisionResolutionAction.Accept).Should().BeFalse();

        JsonSerializer.Serialize((object)paragraph).Should().Be(before);
        paragraph.ParagraphFormatRevision.Should().BeSameAs(originalRevision);
        originalDocument.Protection.Mode.Should().Be(ProtectionMode.None);
        commands.GetCommittedState().Should().Be(state); changes.Should().Be(0); receipts.Should().BeEmpty();
        commands.CanUndo.Should().BeFalse(); view.Commands.DetachBinding();
    }

    private static (DocumentEditingSession Owner, DocumentEditingSession View, Paragraph Source) Bound(bool note)
    {
        var document = new TextDocument();
        var paragraph = new Paragraph("Pending source") { StyleId = "Heading1",
            ParagraphFormatRevision = new(ParagraphFormatting.Default, "Review source", "2026-01-01T00:00:00Z")
                { PreviousStyle = new("Normal") } };
        if (note)
        {
            document.Blocks.Add(new Paragraph("Body source"));
            document.Footnotes[7] = new Footnote(7) { Content = { paragraph } };
        }
        else document.Blocks.Add(paragraph);
        var owner = new DocumentEditingSession(); owner.LoadDocument(document);
        var view = new DocumentEditingSession();
        if (note) view.BindNoteDocument(TextDocument.CreateEmpty(), owner, 7, footnote: true);
        else view.BindSharedDocument(owner);
        return (owner, view, paragraph);
    }
}
