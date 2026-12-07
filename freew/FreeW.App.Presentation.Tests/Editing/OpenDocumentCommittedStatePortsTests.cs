using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class OpenDocumentCommittedStatePortsTests
{
    [Fact]
    public void TwoViewsPublishOnceToTheCanonicalPortAndReplayItsPositions()
    {
        using var open = new OpenDocumentEditingSession(Document("base"));
        var first = new DocumentEditingSession(); var second = new DocumentEditingSession();
        using var a = open.AttachBodyView(first); using var b = open.AttachBodyView(second);
        var initial = open.GetCommittedState();
        var transitions = new List<DocumentCommittedTransition>();
        var faults = new List<DocumentCommittedObserverFault>();
        using var subscription = open.ObserveCommittedTransitions(transitions.Add, faults.Add);
        var raw = 0; open.Changed += () => raw++;

        first.Commands.Execute(new InsertParagraphCommand(1, new Paragraph("first")));
        var firstPosition = open.GetCommittedState().Identity;
        second.Commands.Execute(new InsertParagraphCommand(2, new Paragraph("second")));
        var secondPosition = open.GetCommittedState().Identity;
        second.Commands.Undo().Should().BeTrue();
        open.GetCommittedState().Identity.Should().Be(firstPosition);
        first.Commands.Redo().Should().BeTrue();

        transitions.Select(t => t.Kind).Should().Equal(
            DocumentCommittedTransitionKind.HistoryCommit, DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo);
        transitions[0].Before.Identity.Should().Be(initial.Identity);
        open.GetCommittedState().Identity.Should().Be(secondPosition);
        secondPosition.Should().NotBe(firstPosition);
        raw.Should().Be(4); faults.Should().BeEmpty();
        open.Document.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal("base", "first", "second");
    }

    [Fact]
    public void ADocumentSubscriptionSurvivesViewRetirementWithoutFollowingItsReplacement()
    {
        using var original = new OpenDocumentEditingSession(Document("original"));
        using var replacement = new OpenDocumentEditingSession(Document("replacement"));
        var first = new DocumentEditingSession(); var peer = new DocumentEditingSession();
        var a = original.AttachBodyView(first); using var b = original.AttachBodyView(peer);
        var observed = new List<DocumentCommittedTransition>();
        using var subscription = original.ObserveCommittedTransitions(observed.Add, _ => { });
        a.Dispose();
        using var other = replacement.AttachBodyView(first);

        first.Commands.Execute(new InsertParagraphCommand(1, new Paragraph("elsewhere")));
        observed.Should().BeEmpty();
        peer.Commands.Execute(new InsertParagraphCommand(1, new Paragraph("here")));
        observed.Should().ContainSingle();
        observed[0].After.Identity.Should().Be(original.GetCommittedState().Identity);
        replacement.GetCommittedState().Identity.Should().NotBe(original.GetCommittedState().Identity);
        original.Document.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal("original", "here");
        replacement.Document.Blocks.OfType<Paragraph>().Select(p => p.PlainText).Should().Equal("replacement", "elsewhere");
    }

    [Fact]
    public void ExplicitExternalMutationUsesTheCanonicalBarrierWithoutInventingAVisualPublication()
    {
        using var open = new OpenDocumentEditingSession(Document("base"));
        var before = open.GetCommittedState(); var raw = 0; open.Changed += () => raw++;
        var observed = new List<DocumentCommittedTransition>();
        using var subscription = open.ObserveCommittedTransitions(observed.Add, _ => { });

        open.Document.Blocks.Add(new Paragraph("external"));
        open.RecordExternalMutation();

        observed.Should().ContainSingle();
        observed[0].Kind.Should().Be(DocumentCommittedTransitionKind.ExternalMutation);
        observed[0].Before.Identity.Should().Be(before.Identity);
        observed[0].After.Identity.Should().Be(open.GetCommittedState().Identity).And.NotBe(before.Identity);
        open.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        raw.Should().Be(0);
    }

    [Fact]
    public void DocumentDisposalRevokesOwnedSubscriptionsEvenWhenTheirTokensAndAuthoritySurvive()
    {
        var open = new OpenDocumentEditingSession(Document("base"));
        var view = new DocumentEditingSession(); using var lease = open.AttachBodyView(view);
        var authority = view.Commands.HistoryAuthority;
        var delivered = 0;
        var subscription = open.ObserveCommittedTransitions(_ => delivered++, _ => { });
        open.Dispose();

        authority.Execute(new InsertParagraphCommand(1, new Paragraph("after disposal")));
        delivered.Should().Be(0); lease.IsCurrent.Should().BeFalse();
        Action query = () => open.GetCommittedState();
        Action report = () => open.RecordExternalMutation();
        Action observe = () => open.ObserveCommittedTransitions(_ => { }, _ => { });
        query.Should().Throw<ObjectDisposedException>();
        report.Should().Throw<ObjectDisposedException>();
        observe.Should().Throw<ObjectDisposedException>();
        subscription.Dispose(); subscription.Dispose(); open.Dispose();
    }

    private static TextDocument Document(string text)
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph(text)); return document;
    }
}
