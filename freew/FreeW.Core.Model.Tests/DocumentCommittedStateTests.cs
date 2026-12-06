namespace FreeW.Core.Model.Tests;

public sealed class DocumentCommittedStateTests
{
    [Fact]
    public void ConstructionDoesNotReadTheModelAndInvalidQueriesDoNotPoisonItsFirstValidIdentity()
    {
        var context = new Context { ThrowOnRead = true };
        var bus = new DocumentCommandBus(context);
        context.Reads.Should().Be(0);
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.InvalidOwner);
        context.ThrowOnRead = false;
        var first = Available(bus);
        first.ChangeSequence.Should().Be(0);
        bus.GetCommittedState().Should().Be(first);
    }

    [Fact]
    public void AQueryCannotRetargetTheAuthorityAndTheUnchangedOriginalSourceCanReturn()
    {
        var (context, bus) = New();
        var initial = Available(bus);
        var source = context.Document;
        context.Document = Empty();
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.InvalidOwner);
        context.Document = source;
        Available(bus).Should().Be(initial);
        context.ThrowOnRead = true;
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.InvalidOwner);
        context.ThrowOnRead = false;
        Available(bus).Should().Be(initial);
    }

    [Fact]
    public void SeparateAuthoritiesOverTheSameModelNeverAlias()
    {
        var context = new Context();
        Position(new(context)).Should().NotBe(Position(new(context)));
    }

    [Fact]
    public void RealCommandsUndoAndRedoReturnTheSavedPositionWithoutReusingTheChangeSequence()
    {
        var (context, bus) = New();
        var initial = Available(bus);
        Insert(context, bus, "A");
        var saved = Available(bus);
        saved.Identity.Should().NotBe(initial.Identity);
        Insert(context, bus, "B");
        var edited = Available(bus);
        edited.Identity.Should().NotBe(saved.Identity);
        bus.Undo().Should().BeTrue();
        var back = Available(bus);
        back.Identity.Should().Be(saved.Identity);
        back.ChangeSequence.Should().BeGreaterThan(edited.ChangeSequence);
        bus.Undo().Should().BeTrue();
        Position(bus).Should().Be(initial.Identity!.Value);
        bus.Redo().Should().BeTrue();
        Position(bus).Should().Be(saved.Identity!.Value);
        context.Document.PlainText.Should().Be("A");
    }

    [Fact]
    public void ABranchedRedoReplacementAtTheSameDepthGetsADifferentPosition()
    {
        var (context, bus) = New();
        Insert(context, bus, "A");
        Insert(context, bus, "saved B");
        var saved = Position(bus);
        bus.Undo();
        Insert(context, bus, "new C");
        Position(bus).Should().NotBe(saved);
        bus.CanRedo.Should().BeFalse();
        bus.Undo();
        bus.Redo();
        Position(bus).Should().NotBe(saved);
    }

    [Fact]
    public void HistoryInterleavedWithANonemptyGroupCannotReuseAnUnrelatedKnownPosition()
    {
        var (context, bus) = New(); context.Document.Blocks.Add(new Paragraph("A"));
        var original = Available(bus); var redraws = 0; bus.Changed += () => redraws++;
        var rebuilds = new List<string>();
        IDocumentCommand Replace(string text) => new ReplaceParagraphRunsCommand(0, paragraph =>
        { rebuilds.Add(text); paragraph.Runs.Clear(); paragraph.Runs.Add(new Run(text)); });
        bus.Execute(Replace("B")); var savedB = Available(bus);
        bus.BeginUndoGroup(); bus.Execute(Replace("C"));
        bus.Undo().Should().BeTrue(); context.Document.PlainText.Should().Be("A");
        bus.CommitUndoGroup("C captured B");
        bus.Undo().Should().BeTrue(); context.Document.PlainText.Should().Be("B");
        rebuilds.Should().Equal("B", "C"); redraws.Should().Be(4);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        var state = bus.GetCommittedState();
        state.Identity.Should().NotBe(original.Identity, "B cannot be certified as the original A position");
        state.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain,
            "the group inverse restored B, so the prior A position is not proof of this source");
        state.Identity.Should().BeNull();
        bus.Redo().Should().BeTrue(); context.Document.PlainText.Should().Be("C");
        bus.GetCommittedState().Identity.Should().BeNull();
        original.Identity.Should().NotBe(savedB.Identity);
    }

    [Fact]
    public void SuccessfulRedoInterleavedWithAppliedGroupWorkAlsoInvalidatesPositionProof()
    {
        var (context, bus) = New(); context.Document.Blocks.Add(new Paragraph("A"));
        IDocumentCommand Replace(string text) => new ReplaceParagraphRunsCommand(0, paragraph =>
        { paragraph.Runs.Clear(); paragraph.Runs.Add(new Run(text)); });
        bus.Execute(Replace("B")); var savedB = Available(bus); bus.Undo();
        bus.BeginUndoGroup(); bus.Execute(Replace("C"));
        bus.Redo().Should().BeTrue(); context.Document.PlainText.Should().Be("B");
        bus.CommitUndoGroup("C captured A"); bus.Undo().Should().BeTrue();
        context.Document.PlainText.Should().Be("A");
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        bus.GetCommittedState().Identity.Should().BeNull();
        bus.GetCommittedState().Identity.Should().NotBe(savedB.Identity);
    }

    [Fact]
    public void AProvenHistoryAdmissionRefusalInsideAppliedGroupWorkDoesNotInvalidateItsGoodInverse()
    {
        var (context, bus) = New(); context.Document.Blocks.Add(new Paragraph("A")); var current = true;
        var view = DocumentCommandBus.CreateDocumentBound(bus, context.Document, context, () => current);
        IDocumentCommand Replace(string text) => new ReplaceParagraphRunsCommand(0, paragraph =>
        { paragraph.Runs.Clear(); paragraph.Runs.Add(new Run(text)); });
        view.Execute(Replace("B")); var savedB = Available(bus);
        bus.BeginUndoGroup(); bus.Execute(Replace("C")); current = false;
        Action refused = () => bus.Undo(); refused.Should().Throw<InvalidOperationException>();
        current = true; bus.CommitUndoGroup("C captured B"); bus.Undo();
        context.Document.PlainText.Should().Be("B"); Available(bus).Identity.Should().Be(savedB.Identity);
    }

    [Fact]
    public void SaturatedSequenceCannotCertifyAChangedPositionWhenAnInitiallyEmptyGroupRollsBack()
    {
        var (context, bus) = New(); context.Document.Blocks.Add(new Paragraph("A"));
        var rebuilds = new List<string>(); var raw = 0; bus.Changed += () => raw++;
        IDocumentCommand Replace(string text) => new ReplaceParagraphRunsCommand(0, paragraph =>
        { rebuilds.Add(text); paragraph.Runs.Clear(); paragraph.Runs.Add(new Run(text)); });
        bus.Execute(Replace("B"));
        typeof(DocumentCommandBus).GetField("_committedChangeSequence", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(bus, long.MaxValue);
        var savedB = Available(bus);
        bus.BeginUndoGroup(); bus.Undo(); context.Document.PlainText.Should().Be("A");
        bus.Execute(Replace("C")); bus.RollbackUndoGroup().Should().BeEmpty();
        context.Document.PlainText.Should().Be("A"); rebuilds.Should().Equal("B", "C"); raw.Should().Be(2);
        bus.CanUndo.Should().BeFalse(); bus.CanRedo.Should().BeTrue();
        var final = bus.GetCommittedState();
        final.Identity.Should().NotBe(savedB.Identity, "A is not the saved B position even when both sequence counters saturate");
        final.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain); final.ChangeSequence.Should().Be(long.MaxValue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UndoingTheRetainedHistoryToEmptyPreservesTheTrueTrimmedFloor(bool byteBudget)
    {
        var (context, bus) = New();
        var initial = Position(bus);
        var count = byteBudget ? 3 : 201;
        for (var index = 0; index < count; index++)
        {
            IDocumentCommand command = new InsertParagraphCommand(context.Document.Blocks.Count, new Paragraph(index.ToString()));
            if (byteBudget) command = new SizedCommand(command, 30 * 1024 * 1024);
            bus.Execute(command);
        }
        while (bus.Undo()) { }
        context.Document.Blocks.Should().NotBeEmpty("evicted commands are no longer undoable");
        Position(bus).Should().NotBe(initial, "an empty retained stack is not necessarily the original document");
    }

    [Fact]
    public void MetadataUsesTheExistingByteBudgetAndOneOversizedNewestEntryIsStillRetained()
    {
        var (context, bus) = New();
        var initial = Position(bus);
        bus.Execute(new SizedCommand(new InsertParagraphCommand(0, new Paragraph("A")), 25 * 1024 * 1024));
        bus.Execute(new SizedCommand(new InsertParagraphCommand(1, new Paragraph("B")), 25 * 1024 * 1024));
        bus.Undo();
        bus.CanUndo.Should().BeFalse("the additional identity payload must participate in the existing budget");
        Position(bus).Should().NotBe(initial);

        var (otherContext, other) = New();
        var original = Position(other);
        other.Execute(new SizedCommand(new InsertParagraphCommand(0, new Paragraph("large")), int.MaxValue));
        other.CanUndo.Should().BeTrue("saturating byte accounting must retain the newest oversized entry");
        other.Undo();
        Position(other).Should().Be(original);
        otherContext.Document.Blocks.Should().BeEmpty();
    }

    [Fact]
    public void NoEffectAndEmptyHistoryTransitionsPreserveIdentitySequenceAndRedo()
    {
        var (context, bus) = New();
        Insert(context, bus, "A"); bus.Undo();
        var before = Available(bus);
        bus.Execute(new NoEffect());
        bus.Undo().Should().BeFalse();
        Available(bus).Should().Be(before);
        bus.CanRedo.Should().BeTrue();
    }

    [Fact]
    public void AHasEffectRefusalIsBeforeSourceMutationAndKeepsTheKnownIdentity()
    {
        var (_, bus) = New();
        var before = Available(bus);
        var failure = new InvalidOperationException("pre-source refusal");
        Action execute = () => bus.Execute(new NoEffect(failure));
        execute.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(failure);
        Available(bus).Should().Be(before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GroupedEditsHaveOneIdentityTransitionRegardlessOfIntermediateRedraws(bool notifyEach)
    {
        var (context, bus) = New();
        var initial = Available(bus); var redraws = 0;
        bus.Changed += () => redraws++;
        bus.BeginUndoGroup(notifyEach);
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.PendingMutation);
        Insert(context, bus, "A"); Insert(context, bus, "B");
        bus.GetCommittedState().Identity.Should().BeNull();
        redraws.Should().Be(notifyEach ? 2 : 0);
        bus.CommitUndoGroup("group");
        Available(bus).ChangeSequence.Should().Be(initial.ChangeSequence + 1);
        Position(bus).Should().NotBe(initial.Identity!.Value);
        redraws.Should().Be(notifyEach ? 3 : 1);
        bus.Undo(); Position(bus).Should().Be(initial.Identity.Value);
    }

    [Fact]
    public void NestedQuietScopesPublishOnlyTheGenuineOuterHistoryPosition()
    {
        var (context, bus) = New(); var initial = Available(bus);
        using (var outer = bus.BeginCommandScope())
        {
            Insert(context, bus, "A");
            using (var inner = bus.BeginCommandScope()) { Insert(context, bus, "B"); inner.Commit("inner"); }
            bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.PendingMutation);
            outer.Commit("outer");
        }
        Available(bus).ChangeSequence.Should().Be(initial.ChangeSequence + 1);
        bus.Undo(); Position(bus).Should().Be(initial.Identity!.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACompleteGroupOrScopeRollbackPreservesTheOriginalIdentity(bool scope)
    {
        var (context, bus) = New(); var initial = Available(bus);
        if (scope)
        {
            using var edit = bus.BeginCommandScope();
            Insert(context, bus, "A"); Insert(context, bus, "B");
            edit.Rollback().Should().BeEmpty();
        }
        else
        {
            bus.BeginUndoGroup(notifyOnEachExecute: true);
            Insert(context, bus, "A"); Insert(context, bus, "B");
            bus.RollbackUndoGroup().Should().BeEmpty();
        }
        context.Document.Blocks.Should().BeEmpty();
        Available(bus).Should().Be(initial);
    }

    [Fact]
    public void CallbackOnlyRollbackFailuresDoNotBecomeModelResidue()
    {
        var (context, bus) = New(); var initial = Available(bus);
        var failure = new InvalidOperationException("cache callback");
        using var edit = bus.BeginCommandScope(() => throw failure);
        Action execute = () => Insert(context, bus, "A");
        execute.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(failure);
        edit.Rollback().Should().ContainSingle().Which.Should().BeSameAs(failure);
        context.Document.Blocks.Should().BeEmpty();
        Available(bus).Should().Be(initial);
    }

    [Fact]
    public void DecoratorFailureWithSuccessfulSourceRollbackKeepsTheKnownIdentity()
    {
        var (context, bus) = New(); var initial = Available(bus);
        using var edit = bus.BeginCommandScope(); Insert(context, bus, "A");
        Action commit = () => edit.Commit("bad decorator", _ => throw new InvalidOperationException("decorate"));
        commit.Should().Throw<InvalidOperationException>();
        Available(bus).Should().Be(initial);
    }

    [Fact]
    public void AnObserverFailureCannotUncommitTheAcceptedPosition()
    {
        var (context, bus) = New(); var initial = Available(bus);
        var failure = new InvalidOperationException("observer");
        Action observe = () => throw failure; bus.Changed += observe;
        using var edit = bus.BeginCommandScope(); Insert(context, bus, "A");
        Action commit = () => edit.Commit("accepted");
        commit.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(failure);
        edit.IsCommitted.Should().BeTrue();
        var accepted = Available(bus);
        accepted.Identity.Should().NotBe(initial.Identity);
        accepted.ChangeSequence.Should().Be(initial.ChangeSequence + 1);
        bus.Changed -= observe; bus.Undo();
        Position(bus).Should().Be(initial.Identity!.Value);
    }

    [Fact]
    public void ChangedReentrancySeesAStableCommittedPositionBeforeStartingAnIndependentEdit()
    {
        var (context, bus) = New(); var initial = Available(bus);
        var seen = new List<DocumentCommittedStateSnapshot>();
        bus.Changed += () =>
        {
            seen.Add(Available(bus));
            if (seen.Count == 1) Insert(context, bus, "B");
        };
        Insert(context, bus, "A");
        seen.Should().HaveCount(2);
        seen[0].ChangeSequence.Should().Be(initial.ChangeSequence + 1);
        seen[1].ChangeSequence.Should().Be(initial.ChangeSequence + 2);
        seen[0].Identity.Should().NotBe(seen[1].Identity);
        bus.Undo(); Position(bus).Should().Be(seen[0].Identity!.Value);
    }

    [Fact]
    public void SourceApplyAndHistoryBookkeepingAreNotStableSnapshotBoundaries()
    {
        var (_, bus) = New(); var observations = new List<DocumentCommittedStateAvailability>();
        var command = new FaultCommand(new InsertParagraphCommand(0, new Paragraph("A")))
        { OnApply = () => observations.Add(bus.GetCommittedState().Availability),
          OnEstimate = () => observations.Add(bus.GetCommittedState().Availability) };
        bus.Execute(command);
        observations.Should().NotBeEmpty().And.OnlyContain(state => state == DocumentCommittedStateAvailability.PendingMutation);
        Available(bus).ChangeSequence.Should().Be(1);
    }

    [Fact]
    public void AnOpaqueUnscopedPartialApplyIsUnavailableWithoutChangingLegacyCompensationBehavior()
    {
        var (context, bus) = New(); var initial = Available(bus);
        var command = new FaultCommand(new InsertParagraphCommand(0, new Paragraph("residue"))) { FailApply = true };
        Action execute = () => bus.Execute(command);
        execute.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(command.Failure);
        command.Reverts.Should().Be(0, "this phase does not invent compensation for legacy unscoped Apply failures");
        context.Document.Blocks.Should().ContainSingle(); bus.CanUndo.Should().BeFalse();
        var state = bus.GetCommittedState();
        state.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain); state.Identity.Should().BeNull();
        state.ChangeSequence.Should().BeGreaterThan(initial.ChangeSequence);
    }

    [Fact]
    public void AScopedFailedApplyWithSuccessfulCompensationDoesNotPoisonTheRestoredSource()
    {
        var (context, bus) = New(); var initial = Available(bus);
        var command = new FaultCommand(new InsertParagraphCommand(0, new Paragraph("A"))) { FailApply = true };
        using var edit = bus.BeginCommandScope();
        Action execute = () => bus.Execute(command);
        execute.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(command.Failure);
        edit.Rollback().Should().BeEmpty();
        context.Document.Blocks.Should().BeEmpty(); Available(bus).Should().Be(initial);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CompensationOnAReplacedContextCannotCertifyTheChangedOriginalSource(bool composite)
    {
        var (context, bus) = New(); var original = context.Document; var before = Available(bus);
        var replacement = Empty(); var command = new SwapContextAfterWrite(context, replacement);
        using var edit = composite ? null : bus.BeginCommandScope();
        Action execute = () => bus.Execute(composite ? new CompositeDocumentCommand("swap", [command]) : command);
        execute.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(command.Failure);
        command.Reverts.Should().Be(1, "metadata must not add another compensation call");
        original.PlainText.Should().Be("residue");
        edit?.Rollback().Should().BeEmpty();
        context.Document = original;
        var state = bus.GetCommittedState();
        state.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        state.Identity.Should().BeNull(); state.ChangeSequence.Should().BeGreaterThan(before.ChangeSequence);
        bus.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void ACompositeWhoseOwnCompensationSucceededRetainsTheOriginalKnownState()
    {
        var (context, bus) = New(); var initial = Available(bus);
        var second = new FaultCommand(new InsertParagraphCommand(1, new Paragraph("B"))) { FailApply = true };
        Action execute = () => bus.Execute(new CompositeDocumentCommand("composite",
            [new InsertParagraphCommand(0, new Paragraph("A")), second]));
        execute.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(second.Failure);
        context.Document.Blocks.Should().BeEmpty(); Available(bus).Should().Be(initial);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IncompleteSourceRollbackIsUncertain(bool scope)
    {
        var (_, bus) = New(); var before = Available(bus);
        var command = new FaultCommand(new InsertParagraphCommand(0, new Paragraph("A"))) { FailRevertBefore = true };
        IReadOnlyList<Exception> failures;
        if (scope)
        {
            using var edit = bus.BeginCommandScope(); bus.Execute(command); failures = edit.Rollback();
        }
        else
        { bus.BeginUndoGroup(); bus.Execute(command); failures = bus.RollbackUndoGroup(); }
        failures.Should().ContainSingle();
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        bus.GetCommittedState().ChangeSequence.Should().BeGreaterThan(before.ChangeSequence);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedUndoOrRedoKeepsLegacyStackPlacementButDoesNotOfferAFalseIdentity(bool redo)
    {
        var (_, bus) = New(); var command = new FaultCommand(new InsertParagraphCommand(0, new Paragraph("A")));
        bus.Execute(command);
        if (redo) { bus.Undo(); command.FailApply = true; }
        else command.FailRevert = true;
        Action transition = () => { if (redo) bus.Redo(); else bus.Undo(); };
        transition.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(command.Failure);
        bus.CanUndo.Should().Be(!redo); bus.CanRedo.Should().Be(redo);
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
    }

    [Fact]
    public void AlreadyAppliedSourceWithFailedHistorySizingCannotOfferAnUnchangedSavepoint()
    {
        var (context, bus) = New(); Available(bus);
        var command = new FaultCommand(new InsertParagraphCommand(0, new Paragraph("A"))) { FailEstimate = true };
        Action execute = () => bus.Execute(command);
        execute.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(command.Failure);
        context.Document.Blocks.Should().ContainSingle(); bus.CanUndo.Should().BeFalse();
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
    }

    [Fact]
    public void ExplicitExternalMutationCreatesABarrierAndNeverReinstallsOldHistoryIdentities()
    {
        var (context, bus) = New(); var initial = Available(bus);
        Insert(context, bus, "A"); var saved = Position(bus);
        context.Document.Properties.Title = "accepted external change";
        var redraws = 0; bus.Changed += () => redraws++;
        bus.RecordExternalMutation(); var external = Available(bus);
        external.Identity.Should().NotBe(saved); external.ChangeSequence.Should().Be(2);
        redraws.Should().Be(0, "the explicit port does not replace legacy host refresh notifications");
        bus.Undo();
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        bus.Redo();
        bus.GetCommittedState().Identity.Should().BeNull("old edges cannot silently reinstall pre-barrier positions");
        context.Document.Properties.Title.Should().Be("accepted external change");
        bus.RecordExternalMutation(); var checkpoint = Available(bus);
        Insert(context, bus, "B"); bus.Undo(); Position(bus).Should().Be(checkpoint.Identity!.Value);
        Position(bus).Should().NotBe(initial.Identity!.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExternalAttestationRefusesAnOpenGroupOrScope(bool scope)
    {
        var (_, bus) = New(); var before = Available(bus);
        if (scope)
        { using var edit = bus.BeginCommandScope(); Action attest = bus.RecordExternalMutation; attest.Should().Throw<InvalidOperationException>(); }
        else
        { bus.BeginUndoGroup(); Action attest = bus.RecordExternalMutation; attest.Should().Throw<InvalidOperationException>(); bus.RollbackUndoGroup(); }
        Available(bus).Should().Be(before);
    }

    [Fact]
    public void AbortingAppliedWorkWithoutRollbackIsNotAStableUnchangedSource()
    {
        var (context, bus) = New(); var before = Available(bus);
        bus.BeginUndoGroup(); Insert(context, bus, "untracked"); bus.AbortUndoGroup();
        context.Document.Blocks.Should().ContainSingle(); bus.CanUndo.Should().BeFalse();
        bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
        bus.GetCommittedState().ChangeSequence.Should().BeGreaterThan(before.ChangeSequence);
    }

    [Fact]
    public void AScopedAbortedGroupCanStillCompletelyRestoreItsSource()
    {
        var (context, bus) = New(); var before = Available(bus);
        using var edit = bus.BeginCommandScope();
        bus.BeginUndoGroup(); Insert(context, bus, "A"); bus.AbortUndoGroup();
        edit.Rollback().Should().BeEmpty();
        context.Document.Blocks.Should().BeEmpty(); Available(bus).Should().Be(before);
    }

    [Fact]
    public void BoundViewsQueryTheCanonicalIdentityAndStaleQueriesOrRefusalsCannotPoisonIt()
    {
        var (context, owner) = New(); var current = true;
        var view = DocumentCommandBus.CreateDocumentBound(owner, context.Document, context, () => current);
        Available(view).Should().Be(Available(owner));
        Insert(context, view, "A"); Available(view).Should().Be(Available(owner));
        var before = Available(owner); current = false;
        view.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.InvalidOwner);
        Action execute = () => view.Execute(new InsertParagraphCommand(1, new Paragraph("refused")));
        execute.Should().Throw<InvalidOperationException>(); Available(owner).Should().Be(before);
        current = true; Available(view).Should().Be(before);
        view.DetachBinding();
        view.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.InvalidOwner);
        Available(owner).Should().Be(before);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void BoundHistoryAdmissionRefusalPreservesItsKnownPositionAndCanReplayWhenOwnerReturns(bool note, bool redo)
    {
        var (context, owner) = New(); var current = true;
        Context viewContext;
        DocumentCommandBus view;
        if (note)
        {
            context.Document.Footnotes[47] = new Footnote(47);
            viewContext = new Context();
            view = DocumentCommandBus.CreateNoteBound(owner, context.Document, 47, true, viewContext, () => current);
        }
        else
        {
            viewContext = context;
            view = DocumentCommandBus.CreateDocumentBound(owner, context.Document, viewContext, () => current);
        }
        var initial = Position(owner);
        Insert(viewContext, view, "accepted");
        var accepted = Position(owner);
        if (redo) owner.Undo();
        var before = Available(owner);
        current = false;
        Action transition = () => { if (redo) owner.Redo(); else owner.Undo(); };
        transition.Should().Throw<InvalidOperationException>();
        Available(owner).Should().Be(before, "this wrapper's own admission guard refused before source delegation");
        owner.CanUndo.Should().Be(!redo); owner.CanRedo.Should().Be(redo);
        current = true;
        if (redo) owner.Redo().Should().BeTrue(); else owner.Undo().Should().BeTrue();
        Position(owner).Should().Be(redo ? accepted : initial);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BoundInnerPartialFailureDoesNotInheritAnEarlierAdmissionRefusalProof(bool note)
    {
        var (context, owner) = New(); var current = true;
        Context viewContext;
        DocumentCommandBus view;
        if (note)
        {
            context.Document.Footnotes[47] = new Footnote(47);
            viewContext = new Context();
            view = DocumentCommandBus.CreateNoteBound(owner, context.Document, 47, true, viewContext, () => current);
        }
        else
        {
            viewContext = context;
            view = DocumentCommandBus.CreateDocumentBound(owner, context.Document, viewContext, () => current);
        }
        var command = new FaultCommand(new InsertParagraphCommand(viewContext.Document.Blocks.Count, new Paragraph("A")));
        view.Execute(command);
        current = false;
        Action refuse = () => owner.Undo(); refuse.Should().Throw<InvalidOperationException>();
        current = true; command.FailRevert = true;
        Action partiallyRevert = () => owner.Undo();
        partiallyRevert.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(command.Failure);
        owner.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain,
            "same exception type and a prior refusal do not prove this invocation made no source writes");
        owner.CanUndo.Should().BeTrue(); owner.CanRedo.Should().BeFalse();
    }

    private static DocumentCommittedStateSnapshot Available(DocumentCommandBus bus)
    {
        var state = bus.GetCommittedState();
        state.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        state.Identity.Should().NotBeNull();
        state.Identity!.Value.AuthorityId.Should().NotBe(Guid.Empty);
        state.Identity.Value.PositionId.Should().NotBe(Guid.Empty);
        return state;
    }
    private static DocumentStateIdentity Position(DocumentCommandBus bus) => Available(bus).Identity!.Value;
    private static TextDocument Empty() { var doc = TextDocument.CreateEmpty(); doc.Blocks.Clear(); return doc; }
    private static (Context Context, DocumentCommandBus Bus) New() { var context = new Context(); return (context, new(context)); }
    private static void Insert(Context context, DocumentCommandBus bus, string text) =>
        bus.Execute(new InsertParagraphCommand(context.Document.Blocks.Count, new Paragraph(text)));

    private sealed class Context : IDocumentCommandContext
    {
        private TextDocument _document = Empty();
        public int Reads { get; private set; }
        public bool ThrowOnRead { get; set; }
        public TextDocument Document
        {
            get { Reads++; if (ThrowOnRead) throw new InvalidOperationException("model not ready"); return _document; }
            set => _document = value;
        }
    }
    private sealed class NoEffect(Exception? failure = null) : IDocumentCommand
    {
        public string Label => "No effect";
        public bool HasEffect(IDocumentCommandContext context) => failure is null ? false : throw failure;
        public void Apply(IDocumentCommandContext context) => throw new InvalidOperationException("must not apply");
        public void Revert(IDocumentCommandContext context) => throw new InvalidOperationException("must not revert");
    }
    private sealed class SizedCommand(IDocumentCommand inner, int bytes) : IDocumentCommand
    {
        public string Label => inner.Label;
        public int EstimatedBytes => bytes;
        public void Apply(IDocumentCommandContext context) => inner.Apply(context);
        public void Revert(IDocumentCommandContext context) => inner.Revert(context);
    }
    private sealed class FaultCommand(IDocumentCommand inner) : IDocumentCommand
    {
        public InvalidOperationException Failure { get; } = new("source fault");
        public bool FailApply { get; set; }
        public bool FailRevert { get; set; }
        public bool FailRevertBefore { get; set; }
        public bool FailEstimate { get; set; }
        public Action? OnApply { get; init; }
        public Action? OnEstimate { get; init; }
        public int Reverts { get; private set; }
        public string Label => inner.Label;
        public int EstimatedBytes { get { OnEstimate?.Invoke(); if (FailEstimate) throw Failure; return inner.EstimatedBytes; } }
        public void Apply(IDocumentCommandContext context) { OnApply?.Invoke(); inner.Apply(context); if (FailApply) throw Failure; }
        public void Revert(IDocumentCommandContext context)
        { Reverts++; if (FailRevertBefore) throw Failure; inner.Revert(context); if (FailRevert) throw Failure; }
    }
    private sealed class SwapContextAfterWrite(Context context, TextDocument replacement) : IDocumentCommand
    {
        public InvalidOperationException Failure { get; } = new("source changed then context replaced");
        public int Reverts { get; private set; }
        public string Label => "Swap after source write";
        public void Apply(IDocumentCommandContext unused)
        {
            new InsertParagraphCommand(context.Document.Blocks.Count, new Paragraph("residue")).Apply(context);
            context.Document = replacement;
            throw Failure;
        }
        public void Revert(IDocumentCommandContext target)
        {
            Reverts++;
            target.Document.Should().BeSameAs(replacement);
            // Legacy compensation can return normally on B without restoring its earlier write to A.
        }
    }
}
