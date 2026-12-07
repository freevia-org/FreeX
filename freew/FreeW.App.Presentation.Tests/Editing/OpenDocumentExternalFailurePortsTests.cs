using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class OpenDocumentExternalFailurePortsTests
{
    [Fact]
    public void FailureReportUsesTheAuthorityWithoutInventingAVisualPublication()
    {
        using var open = new OpenDocumentEditingSession(Document());
        var view = new DocumentEditingSession(); using var lease = open.AttachBodyView(view);
        var receipts = new List<DocumentCommittedTransition>(); var changed = 0; open.Changed += () => changed++;
        using var subscription = open.ObserveCommittedTransitions(receipts.Add, _ => { });
        open.Document.Properties.Title = "Partial source";

        open.RecordUnprovenExternalMutation();

        view.Commands.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        open.GetCommittedState().Identity.Should().BeNull();
        receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.UncertainMutation);
        changed.Should().Be(0);
    }

    [Fact]
    public void RetiredViewCannotReportAFailureAgainstItsFormerAuthority()
    {
        using var open = new OpenDocumentEditingSession(Document());
        var view = new DocumentEditingSession(); var lease = open.AttachBodyView(view);
        var saved = open.GetCommittedState(); var old = view.Commands; lease.Dispose();

        Action report = old.RecordUnprovenExternalMutation;
        report.Should().Throw<InvalidOperationException>();

        open.GetCommittedState().Identity.Should().Be(saved.Identity);
    }

    [Fact]
    public void DisposedFacadeRejectsExternalFailureReports()
    {
        var open = new OpenDocumentEditingSession(Document()); open.Dispose();
        Action report = open.RecordUnprovenExternalMutation;
        report.Should().Throw<ObjectDisposedException>();
    }

    private static TextDocument Document()
    { var document = new TextDocument(); document.Blocks.Add(new Paragraph("Source")); return document; }
}
