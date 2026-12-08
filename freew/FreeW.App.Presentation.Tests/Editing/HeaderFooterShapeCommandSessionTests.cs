using Free.Shared.AppServices;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Shell;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class HeaderFooterShapeCommandSessionTests
{
    [Fact]
    public void AttachedPeersShareCanonicalShapeHistoryAfterTheOriginLeaseRetires()
    {
        var f = Create(); using var open = new OpenDocumentEditingSession(f.Document);
        var first = new DocumentEditingSession(); var peer = new DocumentEditingSession();
        using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(peer);
        var before = open.GetCommittedState(); var transitions = new List<DocumentCommittedTransition>();
        var faults = new List<DocumentCommittedObserverFault>();
        using var observe = open.ObserveCommittedTransitions(transitions.Add, faults.Add);
        first.Commands.Execute(Edit(f, "dog")); f.Paragraph.PlainText.Should().Be("dog");
        var after = open.GetCommittedState(); after.Identity.Should().NotBe(before.Identity); transitions.Should().ContainSingle();
        a.Dispose(); a.IsCurrent.Should().BeFalse(); b.IsCurrent.Should().BeTrue();
        peer.Commands.Undo().Should().BeTrue(); f.Paragraph.PlainText.Should().Be("cat"); open.GetCommittedState().Identity.Should().Be(before.Identity);
        peer.Commands.Redo().Should().BeTrue(); f.Paragraph.PlainText.Should().Be("dog"); open.GetCommittedState().Identity.Should().Be(after.Identity);
        transitions.Should().HaveCount(3); faults.Should().BeEmpty(); f.Document.Blocks.Cast<Paragraph>().Single().PlainText.Should().Be("BODY");
    }

    [Fact]
    public void RetiredViewCannotSubmitItsCapturedShapeCommandIntoAnotherAuthority()
    {
        var f = Create(); using var open = new OpenDocumentEditingSession(f.Document);
        var view = new DocumentEditingSession(); var lease = open.AttachBodyView(view);
        var commands = view.Commands; var edit = Edit(f, "dog"); lease.Dispose();
        var before = open.GetCommittedState(); Action apply = () => commands.Execute(edit);
        apply.Should().Throw<InvalidOperationException>(); f.Paragraph.PlainText.Should().Be("cat"); open.GetCommittedState().Should().Be(before);
        commands.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void RefusedShapeOwnershipDoesNotClearAPeersExistingRedo()
    {
        var f = Create(); using var open = new OpenDocumentEditingSession(f.Document);
        var first = new DocumentEditingSession(); var peer = new DocumentEditingSession();
        using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(peer);
        first.Commands.Execute(Edit(f, "dog")); peer.Commands.Undo().Should().BeTrue();
        var stale = Edit(f, "fox"); f.Anchor.Runs[0] = Run.FromShape(Shape.TextBoxWith("cat", 120, 80));
        Action apply = () => first.Commands.Execute(stale); apply.Should().Throw<InvalidOperationException>();
        first.Commands.CanRedo.Should().BeTrue(); peer.Commands.CanRedo.Should().BeTrue(); f.Paragraph.PlainText.Should().Be("cat");
    }

    [Theory]
    [InlineData("run", "readonly")] [InlineData("paragraphs", "readonly")]
    [InlineData("run", "final")] [InlineData("paragraphs", "final")]
    public void GlobalDocumentProtectionCannotAdmitShapeWritesThroughCanonicalPeers(string commandKind, string protection)
    {
        using var temporary = new TestTemporaryDirectory(nameof(HeaderFooterShapeCommandSessionTests));
        var f = Create(); using var open = new OpenDocumentEditingSession(f.Document);
        var first = new DocumentEditingSession(); var peer = new DocumentEditingSession();
        using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(peer);
        first.Commands.Execute(Edit(f, "dog")); peer.Commands.Undo().Should().BeTrue();
        if (protection == "readonly") f.Document.Protection = new(ProtectionMode.ReadOnly);
        else f.Document.MarkedAsFinal = true;
        open.RecordExternalMutation();
        var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery"));
        using var files = new OpenDocumentFileSession(open, new DocumentPersistenceWorkflow(),
            autosave: new(ports => new FreeWAutosaveSession(ports, store)));
        var target = ShapeTextSourceTarget.ForHeaderFooter(f.Document, 0, true, StoryHeaderFooterSlot.Header, 0, f.Anchor, 0);
        target.IsCurrent.Should().BeTrue("global protection is not a foreign source replacement");
        a.IsCurrent.Should().BeTrue(); b.IsCurrent.Should().BeTrue();
        var before = open.GetCommittedState(); var fileState = files.State; var saved = files.SavedIdentity;
        files.IsDirty.Should().BeFalse(); first.Commands.CanRedo.Should().BeTrue(); peer.Commands.CanRedo.Should().BeTrue();
        var paragraphs = target.Shape.TextParagraphs.ToArray(); var runs = f.Paragraph.Runs.ToArray(); var mirror = f.Anchor.Runs[0].Text;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observation = open.ObserveCommittedTransitions(transitions.Add, faults.Add);
        var changed = 0; open.Changed += OnChanged;
        try
        {
            IDocumentCommand command = commandKind == "run"
                ? new EditShapeTextParagraphCommand(target, 0, f.Paragraph,
                    StoryParagraphRunEditPlanner.PlanReplace(f.Paragraph, 0, 3, [new Run("WRONG")])!)
                : new ReplaceSourceBoundShapeTextParagraphsCommand(target, [new Paragraph("WRONG")]);
            try { first.Commands.Execute(command); } catch (InvalidOperationException) { /* Known policy refusal is allowed; source oracles remain mandatory. */ }
            target.Shape.PlainText.Should().Be("cat"); target.Shape.TextParagraphs.Should().Equal(paragraphs);
            f.Paragraph.Runs.Should().Equal(runs); f.Anchor.Runs[0].Text.Should().Be(mirror);
            target.IsCurrent.Should().BeTrue(); open.GetCommittedState().Should().Be(before);
            files.State.Should().Be(fileState); files.SavedIdentity.Should().Be(saved); files.IsDirty.Should().BeFalse();
            first.Commands.CanUndo.Should().BeFalse(); peer.Commands.CanUndo.Should().BeFalse();
            first.Commands.CanRedo.Should().BeTrue(); peer.Commands.CanRedo.Should().BeTrue();
            transitions.Should().BeEmpty(); faults.Should().BeEmpty(); changed.Should().Be(0);
            f.Document.Protection = ProtectionSettings.Unprotected; f.Document.MarkedAsFinal = false; open.RecordExternalMutation();
            peer.Commands.Redo().Should().BeTrue(); target.Shape.PlainText.Should().Be("dog", "the refused write must preserve the peer's original redo payload");
        }
        finally { open.Changed -= OnChanged; }
        void OnChanged() => changed++;
    }

    [Theory]
    [InlineData("run", "readonly")] [InlineData("paragraphs", "readonly")]
    [InlineData("run", "final")] [InlineData("paragraphs", "final")]
    public void BlockedShapeRedoPreservesCanonicalIdentityAndTheAcceptedPeerPayload(string commandKind, string protection)
    {
        using var temporary = new TestTemporaryDirectory(nameof(HeaderFooterShapeCommandSessionTests));
        var f = Create(); using var open = new OpenDocumentEditingSession(f.Document);
        var first = new DocumentEditingSession(); var peer = new DocumentEditingSession();
        using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(peer);
        var target = ShapeTextSourceTarget.ForHeaderFooter(f.Document, 0, true, StoryHeaderFooterSlot.Header, 0, f.Anchor, 0);
        IDocumentCommand accepted = commandKind == "run"
            ? Edit(f, "dog")
            : new ReplaceSourceBoundShapeTextParagraphsCommand(target, [new Paragraph("dog") { StyleId = "AcceptedStyle" }]);
        first.Commands.Execute(accepted);
        target.Shape.PlainText.Should().Be("dog", "the original command must actually be accepted before testing redo refusal");
        var acceptedPayload = Payload(); var acceptedMirror = f.Anchor.Runs[0].Text;
        peer.Commands.Undo().Should().BeTrue();
        target.Shape.PlainText.Should().Be("cat"); target.Shape.TextParagraphs.Should().ContainSingle().Which.Should().BeSameAs(f.Paragraph);
        first.Commands.CanUndo.Should().BeFalse(); peer.Commands.CanRedo.Should().BeTrue();
        if (protection == "readonly") f.Document.Protection = new(ProtectionMode.ReadOnly);
        else f.Document.MarkedAsFinal = true;
        open.RecordExternalMutation();
        var store = new AutosaveSnapshotStore(Path.Combine(temporary.Path, "recovery"));
        using var files = new OpenDocumentFileSession(open, new DocumentPersistenceWorkflow(),
            autosave: new(ports => new FreeWAutosaveSession(ports, store)));
        var before = open.GetCommittedState(); var fileState = files.State; var saved = files.SavedIdentity;
        before.Availability.Should().Be(DocumentCommittedStateAvailability.Available); before.Identity.Should().NotBeNull();
        files.IsDirty.Should().BeFalse(); saved.Should().Be(before.Identity);
        var paragraphs = target.Shape.TextParagraphs.ToArray(); var runs = f.Paragraph.Runs.ToArray();
        var mirror = f.Anchor.Runs[0].Text; var payload = Payload();
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observation = open.ObserveCommittedTransitions(transitions.Add, faults.Add);
        var changed = 0; open.Changed += OnChanged;
        try
        {
            target.IsCurrent.Should().BeTrue(); a.IsCurrent.Should().BeTrue(); b.IsCurrent.Should().BeTrue();
            bool? redone = null;
            try { redone = peer.Commands.Redo(); } catch (InvalidOperationException) { /* Refusal may throw, but cannot change source or savepoint. */ }
            redone.Should().NotBe(true);
            target.Shape.PlainText.Should().Be("cat"); target.Shape.TextParagraphs.Should().Equal(paragraphs);
            f.Paragraph.Runs.Should().Equal(runs); Payload().Should().Equal(payload); f.Anchor.Runs[0].Text.Should().Be(mirror);
            target.IsCurrent.Should().BeTrue(); open.GetCommittedState().Should().Be(before);
            files.State.Should().Be(fileState); files.SavedIdentity.Should().Be(saved); files.IsDirty.Should().BeFalse();
            first.Commands.CanUndo.Should().BeFalse(); peer.Commands.CanUndo.Should().BeFalse();
            first.Commands.CanRedo.Should().BeTrue(); peer.Commands.CanRedo.Should().BeTrue();
            transitions.Should().BeEmpty(); faults.Should().BeEmpty(); changed.Should().Be(0);
            f.Document.Protection = ProtectionSettings.Unprotected; f.Document.MarkedAsFinal = false; open.RecordExternalMutation();
            peer.Commands.Redo().Should().BeTrue(); target.Shape.PlainText.Should().Be("dog");
            Payload().Should().Equal(acceptedPayload); f.Anchor.Runs[0].Text.Should().Be(acceptedMirror);
            first.Commands.CanUndo.Should().BeTrue(); peer.Commands.CanUndo.Should().BeTrue();
            first.Commands.CanRedo.Should().BeFalse(); peer.Commands.CanRedo.Should().BeFalse();
        }
        finally { open.Changed -= OnChanged; }
        void OnChanged() => changed++;
        (string Text, string? Style, ParagraphFormatting ParagraphFormatting, RunFormatting RunFormatting,
            RevisionKind Revision, string? Author, string? Date)[] Payload() => target.Shape.TextParagraphs
            .SelectMany(paragraph => paragraph.Runs.Select(run => (run.Text, paragraph.StyleId, paragraph.Formatting,
                run.Formatting, run.Revision, run.RevisionAuthor, run.RevisionDateXml))).ToArray();
    }

    private sealed record Fixture(TextDocument Document, Paragraph Anchor, Paragraph Paragraph);
    private static Fixture Create()
    {
        var paragraph = new Paragraph("cat"); var shape = new Shape(ShapeKind.TextBox, 120, 80); shape.TextParagraphs.Add(paragraph);
        var anchor = new Paragraph(); anchor.Runs.Add(Run.FromShape(shape));
        var document = new TextDocument { Header = new HeaderFooter { Paragraphs = { anchor } } }; document.Blocks.Add(new Paragraph("BODY"));
        return new(document, anchor, paragraph);
    }
    private static EditShapeTextParagraphCommand Edit(Fixture f, string text) => new(
        ShapeTextSourceTarget.ForHeaderFooter(f.Document, 0, true, StoryHeaderFooterSlot.Header, 0, f.Anchor, 0), 0, f.Paragraph,
        StoryParagraphRunEditPlanner.PlanReplace(f.Paragraph, 0, 3, [new Run(text)])!);
}
