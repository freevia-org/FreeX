namespace FreeW.Core.Model.Tests;

public sealed class DocumentUnprovenExternalMutationTests
{
    [Fact]
    public void PartialExternalFailureMakesTheSavedCheckpointUnavailableWithoutInventingChanged()
    {
        var (document, context, bus) = Create(); var saved = bus.GetCommittedState();
        var receipts = new List<DocumentCommittedTransition>(); var changed = 0; bus.Changed += () => changed++;
        using var subscription = bus.ObserveCommittedTransitions(receipts.Add, _ => { });
        var failure = new InvalidOperationException("Synthetic external mutator failure");
        Action mutate = () =>
        {
            try { document.Properties.Title = "Partial source"; throw failure; }
            catch { bus.RecordUnprovenExternalMutation(); throw; }
        };

        mutate.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(failure);

        document.Properties.Title.Should().Be("Partial source");
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        bus.GetCommittedState().Identity.Should().BeNull();
        receipts.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.UncertainMutation);
        receipts[0].Before.Identity.Should().Be(saved.Identity); receipts[0].After.Identity.Should().BeNull();
        changed.Should().Be(0); bus.CanUndo.Should().BeFalse(); GC.KeepAlive(context);
    }

    [Fact]
    public void TrustedRecoveryCreatesANewBarrierAndOldUndoRedoCannotResurrectSavedIdentity()
    {
        var (document, _, bus) = Create(); var saved = bus.GetCommittedState();
        bus.Execute(new InsertParagraphCommand(1, new Paragraph("History source")));
        document.Properties.Title = "Unrestored external source"; bus.RecordUnprovenExternalMutation();

        bus.Undo().Should().BeTrue();
        document.Properties.Title.Should().Be("Unrestored external source");
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        bus.GetCommittedState().Identity.Should().BeNull();
        bus.RecordExternalMutation(); var recovered = bus.GetCommittedState();
        recovered.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        recovered.Identity.Should().NotBe(saved.Identity);
        bus.Redo().Should().BeTrue(); bus.GetCommittedState().Identity.Should().BeNull();
        bus.Undo().Should().BeTrue(); bus.GetCommittedState().Identity.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PendingGroupOrScopeRefusesAnExternalFailureReport(bool quiet)
    {
        var (_, _, bus) = Create(); var saved = bus.GetCommittedState();
        var receipts = new List<DocumentCommittedTransition>();
        using var subscription = bus.ObserveCommittedTransitions(receipts.Add, _ => { });
        var scope = quiet ? bus.BeginCommandScope() : null;
        if (!quiet) bus.BeginUndoGroup();

        Action report = bus.RecordUnprovenExternalMutation;
        report.Should().Throw<InvalidOperationException>();

        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.PendingMutation);
        if (scope is not null) scope.Dispose(); else bus.AbortUndoGroup();
        receipts.Should().BeEmpty(); bus.GetCommittedState().Identity.Should().Be(saved.Identity);
    }

    [Fact]
    public void InvalidOwnerRefusalDoesNotPoisonTheRestoredUnchangedAuthority()
    {
        var (document, context, bus) = Create(); var saved = bus.GetCommittedState();
        context.Document = new TextDocument();

        Action report = bus.RecordUnprovenExternalMutation;
        report.Should().Throw<InvalidOperationException>();

        context.Document = document; bus.GetCommittedState().Identity.Should().Be(saved.Identity);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BoundFailureReportRequiresItsCurrentCanonicalBinding(bool current)
    {
        var (document, context, bus) = Create(); var saved = bus.GetCommittedState();
        var bindingCurrent = true;
        var view = DocumentCommandBus.CreateDocumentBound(bus, document, context, () => bindingCurrent);
        bindingCurrent = current;
        var receipts = new List<DocumentCommittedTransition>();
        using var subscription = bus.ObserveCommittedTransitions(receipts.Add, _ => { });

        Action report = view.RecordUnprovenExternalMutation;
        if (current)
        {
            document.Properties.Title = "Partial bound source"; report();
            bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
            receipts.Should().ContainSingle();
        }
        else
        {
            report.Should().Throw<InvalidOperationException>();
            bus.GetCommittedState().Identity.Should().Be(saved.Identity); receipts.Should().BeEmpty();
        }
    }

    private static (TextDocument Document, Context Context, DocumentCommandBus Bus) Create()
    {
        var document = new TextDocument(); document.Blocks.Add(new Paragraph("Base source"));
        var context = new Context(document); return (document, context, new DocumentCommandBus(context));
    }
    private sealed class Context(TextDocument document) : IDocumentCommandContext
    { public TextDocument Document { get; set; } = document; }
}
