namespace FreeW.Core.Model.Tests;

public sealed class ShapeTextAdmissionFailureProofTests
{
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public void DirectShapeRedoPureProtectionRefusalPreservesItsKnownPosition(bool paragraphs, bool markedFinal)
    {
        var f = ShapeTextFixture.Create(); var context = new ShapeTextFixture.Context(f.Document);
        var bus = new DocumentCommandBus(context); var target = f.Capture();
        bus.Execute(Create(f, paragraphs)); var acceptedText = f.Shape.PlainText; var acceptedMirror = f.Run.Text;
        var acceptedPayload = Payload(f.Shape); bus.Undo().Should().BeTrue();
        f.Text.PlainText.Should().Be("cat");
        Protect(f.Document, markedFinal); bus.RecordExternalMutation();
        var before = bus.GetCommittedState(); before.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        var originalParagraphs = f.Shape.TextParagraphs.ToArray(); var originalRuns = f.Text.Runs.ToArray(); var mirror = f.Run.Text;
        var transitions = new List<DocumentCommittedTransition>(); var faults = new List<DocumentCommittedObserverFault>();
        using var observe = bus.ObserveCommittedTransitions(transitions.Add, faults.Add); var changed = 0; bus.Changed += () => changed++;
        Action redo = () => bus.Redo(); redo.Should().Throw<InvalidOperationException>();
        f.Text.PlainText.Should().Be("cat"); f.Shape.TextParagraphs.Should().Equal(originalParagraphs); f.Text.Runs.Should().Equal(originalRuns);
        f.Run.Text.Should().Be(mirror); target.IsCurrent.Should().BeTrue(); bus.GetCommittedState().Should().Be(before);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue(); transitions.Should().BeEmpty(); faults.Should().BeEmpty(); changed.Should().Be(0);
        f.Document.Protection = ProtectionSettings.Unprotected; f.Document.MarkedAsFinal = false; bus.RecordExternalMutation();
        bus.Redo().Should().BeTrue(); f.Shape.PlainText.Should().Be(acceptedText); f.Run.Text.Should().Be(acceptedMirror);
        Payload(f.Shape).Should().Equal(acceptedPayload); bus.CanUndo.Should().BeTrue(); bus.CanRedo.Should().BeFalse();
    }

    [Theory]
    [InlineData(false, false)] [InlineData(true, false)]
    [InlineData(false, true)] [InlineData(true, true)]
    public void APreviousPureRefusalCannotCertifyALaterForeignMirrorFailure(bool paragraphs, bool bound)
    {
        var f = ShapeTextFixture.Create(); var context = new ShapeTextFixture.Context(f.Document);
        var owner = new DocumentCommandBus(context);
        var bus = bound ? DocumentCommandBus.CreateDocumentBound(owner, f.Document, context) : owner;
        try
        {
            bus.Execute(Create(f, paragraphs)); bus.Undo().Should().BeTrue();
            Protect(f.Document, markedFinal: false); owner.RecordExternalMutation(); var protectedState = owner.GetCommittedState();
            Action refused = () => bus.Redo(); refused.Should().Throw<InvalidOperationException>();
            owner.GetCommittedState().Should().Be(protectedState); bus.CanRedo.Should().BeTrue();
            f.Document.Protection = ProtectionSettings.Unprotected; f.Run.Text = "foreign mirror"; owner.RecordExternalMutation();
            owner.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
            Action stale = () => bus.Redo(); stale.Should().Throw<InvalidOperationException>();
            owner.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain,
                "the preceding protection refusal cannot leak a no-write proof into an unrelated ownership failure");
            owner.GetCommittedState().Identity.Should().BeNull(); f.Run.Text.Should().Be("foreign mirror"); f.Text.PlainText.Should().Be("cat");
            bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        }
        finally { if (bound) bus.DetachBinding(); }
    }

    [Fact]
    public void BoundWrapperDoesNotTrustAnArbitraryChildsPublicNoWriteClaim()
    {
        var f = ShapeTextFixture.Create(); var context = new ShapeTextFixture.Context(f.Document);
        var owner = new DocumentCommandBus(context); var view = DocumentCommandBus.CreateDocumentBound(owner, f.Document, context);
        try
        {
            owner.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
            var command = new UntrustedProofFailure(f.Text); Action execute = () => view.Execute(command);
            execute.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(command.Failure);
            f.Text.PlainText.Should().Be("uncompensated"); command.InverseCalls.Should().Be(1);
            owner.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
            owner.GetCommittedState().Identity.Should().BeNull(); owner.CanUndo.Should().BeFalse(); owner.CanRedo.Should().BeFalse();
        }
        finally { view.DetachBinding(); }
    }

    private static IDocumentCommand Create(ShapeTextFixture f, bool paragraphs) => paragraphs
        ? new ReplaceSourceBoundShapeTextParagraphsCommand(f.Capture(), [new Paragraph("dog") { StyleId = "AcceptedStyle" }])
        : new EditShapeTextParagraphCommand(f.Capture(), 1, f.Text,
            StoryParagraphRunEditPlanner.PlanReplace(f.Text, 0, 3, [new Run("dog")])!);
    private static void Protect(TextDocument document, bool markedFinal)
    {
        if (markedFinal) document.MarkedAsFinal = true;
        else document.Protection = new(ProtectionMode.ReadOnly);
    }
    private static (string Text, string? Style, ParagraphFormatting ParagraphFormatting, RunFormatting RunFormatting,
        RevisionKind Revision, string? Author, string? Date)[] Payload(Shape shape) => shape.TextParagraphs
        .SelectMany(paragraph => paragraph.Runs.Select(run => (run.Text, paragraph.StyleId, paragraph.Formatting,
            run.Formatting, run.Revision, run.RevisionAuthor, run.RevisionDateXml))).ToArray();
    private sealed class UntrustedProofFailure(Paragraph source) : IDocumentCommand
    {
        public string Label => "untrusted proof";
        public InvalidOperationException Failure { get; } = new("arbitrary child failure");
        public int InverseCalls { get; private set; }
        // An external public command can claim this name, but cannot implement the assembly's
        // internal trusted proof interface. Its failed inverse must still make state uncertain.
        public bool LastFailureLeftSourceUnchanged => true;
        public void Apply(IDocumentCommandContext context) { source.Runs[0].Text = "uncompensated"; throw Failure; }
        public void Revert(IDocumentCommandContext context) => InverseCalls++;
    }
}
