using FreeW.App.Presentation.Editing;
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
        var after = open.GetCommittedState(); after.Identity.Should().NotBeSameAs(before.Identity); transitions.Should().ContainSingle();
        a.Dispose(); a.IsCurrent.Should().BeFalse(); b.IsCurrent.Should().BeTrue();
        peer.Commands.Undo().Should().BeTrue(); f.Paragraph.PlainText.Should().Be("cat"); open.GetCommittedState().Identity.Should().BeSameAs(before.Identity);
        peer.Commands.Redo().Should().BeTrue(); f.Paragraph.PlainText.Should().Be("dog"); open.GetCommittedState().Identity.Should().BeSameAs(after.Identity);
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
