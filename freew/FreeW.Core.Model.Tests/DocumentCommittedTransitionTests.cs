namespace FreeW.Core.Model.Tests;

public sealed class DocumentCommittedTransitionTests
{
    [Fact]
    public void RealHistoryAndExternalBoundariesHaveDistinctKindsAndExactPositionSnapshots()
    {
        var f = new Fixture(); var initial = f.Bus.GetCommittedState();
        using var observe = f.Observe();
        Insert(f, "A"); var applied = f.Bus.GetCommittedState();
        f.Bus.Undo(); var undone = f.Bus.GetCommittedState();
        f.Bus.Redo(); var redone = f.Bus.GetCommittedState();
        f.Document.Properties.Title = "external"; f.Bus.RecordExternalMutation();
        f.Transitions.Select(t => t.Kind).Should().Equal(DocumentCommittedTransitionKind.HistoryCommit,
            DocumentCommittedTransitionKind.Undo, DocumentCommittedTransitionKind.Redo, DocumentCommittedTransitionKind.ExternalMutation);
        f.Transitions[0].Before.Should().Be(initial); f.Transitions[0].After.Should().Be(applied);
        f.Transitions[1].Before.Should().Be(applied); f.Transitions[1].After.Should().Be(undone);
        f.Transitions[2].Before.Should().Be(undone); f.Transitions[2].After.Should().Be(redone);
        f.Transitions[3].Before.Should().Be(redone); f.Transitions[3].After.Should().Be(f.Bus.GetCommittedState());
        undone.Identity.Should().Be(initial.Identity); redone.Identity.Should().Be(applied.Identity);
        f.Faults.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANotifyingGroupKeepsItsRawRedrawsButHasOnlyOneCommittedBoundary(bool notifyEach)
    {
        var f = new Fixture(); var initial = f.Bus.GetCommittedState(); var raw = 0;
        using var observe = f.Observe(); f.Bus.Changed += () => raw++;
        f.Bus.BeginUndoGroup(notifyEach); Insert(f, "A"); Insert(f, "B");
        f.Transitions.Should().BeEmpty(); raw.Should().Be(notifyEach ? 2 : 0);
        f.Bus.CommitUndoGroup("pair");
        raw.Should().Be(notifyEach ? 3 : 1);
        f.Transitions.Should().ContainSingle().Which.Before.Should().Be(initial);
        f.Transitions[0].After.Should().Be(f.Bus.GetCommittedState());
        f.Transitions[0].Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HistoricalPendingHistoryReceiptIsNotRewrittenWhenAnEmptyGroupCloses(bool redo)
    {
        var f = new Fixture(); var initial = f.Bus.GetCommittedState(); using var observe = f.Observe();
        Insert(f, "B"); var saved = f.Bus.GetCommittedState(); if (redo) f.Bus.Undo();
        f.Transitions.Clear(); var deliveredQueries = new List<DocumentCommittedStateSnapshot>();
        using var query = f.Bus.ObserveCommittedTransitions(_ => deliveredQueries.Add(f.Bus.GetCommittedState()), _ => { });
        f.Bus.BeginUndoGroup(); if (redo) f.Bus.Redo(); else f.Bus.Undo();
        f.Transitions.Should().BeEmpty(); f.Bus.CommitUndoGroup("empty");
        var historical = f.Transitions.Should().ContainSingle().Which;
        historical.Kind.Should().Be(redo ? DocumentCommittedTransitionKind.Redo : DocumentCommittedTransitionKind.Undo);
        historical.After.Availability.Should().Be(DocumentCommittedStateAvailability.PendingMutation);
        historical.After.Identity.Should().BeNull();
        deliveredQueries.Should().ContainSingle().Which.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        deliveredQueries[0].Identity.Should().Be(redo ? saved.Identity : initial.Identity);
    }

    [Fact]
    public void TheNextOrdinaryCommandStartsFromTheStableStateAfterAnEmptyGroupsHistoricalPendingReceipt()
    {
        var f = new Fixture(); using var observe = f.Observe(); Insert(f, "A");
        f.Bus.BeginUndoGroup(); f.Bus.Undo(); f.Bus.CommitUndoGroup("empty");
        f.Transitions[^1].After.Availability.Should().Be(DocumentCommittedStateAvailability.PendingMutation);
        var settled = f.Bus.GetCommittedState(); settled.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
        f.Transitions.Clear(); Insert(f, "B");
        f.Transitions.Should().ContainSingle().Which.Before.Should().Be(settled);
    }

    [Fact]
    public void ARefusedInvalidOwnerCallCannotSeedAStaleBeforeSnapshotAfterTheOriginalContextReturns()
    {
        var original = Empty(); var context = new Context(original); var bus = new DocumentCommandBus(context);
        var before = bus.GetCommittedState(); var transitions = new List<DocumentCommittedTransition>();
        using var observe = bus.ObserveCommittedTransitions(transitions.Add, _ => { });
        context.Document = Empty(); Action refuse = bus.RecordExternalMutation;
        refuse.Should().Throw<InvalidOperationException>(); transitions.Should().BeEmpty();
        context.Document = original; bus.GetCommittedState().Should().Be(before);
        bus.Execute(new InsertParagraphCommand(0, new Paragraph("A")));
        transitions.Should().ContainSingle().Which.Before.Should().Be(before);
    }

    [Fact]
    public void NestedQuietScopesPublishOnlyTheirGenuineOuterCommit()
    {
        var f = new Fixture(); using var observe = f.Observe();
        using var outer = f.Bus.BeginCommandScope(); Insert(f, "A");
        using (var inner = f.Bus.BeginCommandScope()) { Insert(f, "B"); inner.Commit("inner"); }
        f.Transitions.Should().BeEmpty();
        outer.Commit("outer");
        f.Transitions.Should().ContainSingle();
        f.Transitions[0].After.Availability.Should().Be(DocumentCommittedStateAvailability.Available);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyAndCompletelyRestoredGesturesDoNotPublishContentMutations(bool scope)
    {
        var f = new Fixture(); using var observe = f.Observe(); var initial = f.Bus.GetCommittedState();
        f.Bus.Undo().Should().BeFalse(); f.Bus.Redo().Should().BeFalse(); f.Bus.Execute(new NoEffect());
        if (scope)
        {
            using (var empty = f.Bus.BeginCommandScope()) empty.Commit("empty").Should().BeFalse();
            using var edit = f.Bus.BeginCommandScope(); Insert(f, "A"); edit.Rollback().Should().BeEmpty();
        }
        else
        {
            f.Bus.BeginUndoGroup(); f.Bus.CommitUndoGroup("empty");
            f.Bus.BeginUndoGroup(true); Insert(f, "A"); f.Bus.RollbackUndoGroup().Should().BeEmpty();
        }
        f.Transitions.Should().BeEmpty(); f.Bus.GetCommittedState().Should().Be(initial);
    }

    [Fact]
    public void ACacheOnlyRollbackFailureAndItsRawRefreshAreNotContentMutations()
    {
        var f = new Fixture(); using var observe = f.Observe(); var initial = f.Bus.GetCommittedState();
        var marker = new InvalidOperationException("cache"); var raw = 0; f.Bus.Changed += () => raw++;
        using var edit = f.Bus.BeginCommandScope(() => throw marker);
        Action apply = () => Insert(f, "A"); apply.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(marker);
        edit.Rollback().Should().ContainSingle().Which.Should().BeSameAs(marker);
        raw.Should().Be(1); f.Transitions.Should().BeEmpty(); f.Bus.GetCommittedState().Should().Be(initial);
    }

    [Fact]
    public void AnUnscopedPartialApplyKeepsItsOriginalFailureAndPublishesOneStableUncertainty()
    {
        var f = new Fixture(); using var observe = f.Observe(); var initial = f.Bus.GetCommittedState();
        var raw = 0; f.Bus.Changed += () => raw++; var command = new FailingInsert(0) { FailApply = true };
        Action apply = () => f.Bus.Execute(command);
        apply.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(command.ApplyFailure);
        command.Reverts.Should().Be(0); raw.Should().Be(0);
        var receipt = f.Transitions.Should().ContainSingle().Which;
        receipt.Kind.Should().Be(DocumentCommittedTransitionKind.UncertainMutation);
        receipt.Before.Should().Be(initial); receipt.After.Should().Be(f.Bus.GetCommittedState());
        receipt.After.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain); receipt.After.Identity.Should().BeNull();
    }

    [Fact]
    public void AFailedUnrecordedApplyPublishesUncertaintyOnlyAfterItsEmptyScopeCloses()
    {
        var f = new Fixture(); using var observe = f.Observe(); var initial = f.Bus.GetCommittedState();
        var command = new FailingInsert(0) { FailApply = true, FailRevert = true };
        using var edit = f.Bus.BeginCommandScope();
        Action apply = () => f.Bus.Execute(command);
        apply.Should().Throw<AggregateException>().Which.InnerExceptions.Should().Equal(command.ApplyFailure, command.RevertFailure);
        f.Transitions.Should().BeEmpty(); f.Bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.PendingMutation);
        edit.Rollback().Should().BeEmpty();
        var receipt = f.Transitions.Should().ContainSingle().Which;
        receipt.Kind.Should().Be(DocumentCommittedTransitionKind.UncertainMutation);
        receipt.Before.Should().Be(initial); receipt.After.Should().Be(f.Bus.GetCommittedState());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IncompleteRollbackPublishesUncertaintyAndNotAnAcceptedCommit(bool scope)
    {
        var f = new Fixture(); using var observe = f.Observe(); var command = new FailingInsert(0) { FailRevert = true };
        if (scope)
        { using var edit = f.Bus.BeginCommandScope(); f.Bus.Execute(command); edit.Rollback().Should().ContainSingle(); }
        else
        { f.Bus.BeginUndoGroup(); f.Bus.Execute(command); f.Bus.RollbackUndoGroup().Should().ContainSingle(); }
        var receipt = f.Transitions.Should().ContainSingle().Which;
        receipt.Kind.Should().Be(DocumentCommittedTransitionKind.UncertainMutation);
        receipt.After.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASubscriberAddedByARollbackRawRefreshCannotJoinItsAlreadySettledUncertainty(bool scope)
    {
        var f = new Fixture(); using var observe = f.Observe(); var lateReceipts = new List<DocumentCommittedTransition>();
        IDisposable? late = null; var queried = new List<DocumentCommittedStateSnapshot>(); var raw = 0;
        f.Bus.Changed += () =>
        { raw++; queried.Add(f.Bus.GetCommittedState()); late = f.Bus.ObserveCommittedTransitions(lateReceipts.Add, _ => { }); };
        var command = new FailingInsert(0) { FailRevert = true };
        if (scope)
        { using var edit = f.Bus.BeginCommandScope(); f.Bus.Execute(command); edit.Rollback().Should().ContainSingle().Which.Should().BeSameAs(command.RevertFailure); }
        else
        { f.Bus.BeginUndoGroup(); f.Bus.Execute(command); f.Bus.RollbackUndoGroup().Should().ContainSingle().Which.Should().BeSameAs(command.RevertFailure); }
        raw.Should().Be(1); f.Transitions.Should().ContainSingle().Which.After.Should().Be(queried.Single());
        queried[0].Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain); lateReceipts.Should().BeEmpty(); late!.Dispose();
    }

    [Fact]
    public void ASubscriberAddedByTheRollbackCacheCallbackAlsoMissesTheSettledUncertainty()
    {
        var f = new Fixture(); using var observe = f.Observe(); var lateReceipts = new List<DocumentCommittedTransition>();
        IDisposable? late = null; var cacheCalls = 0;
        using var edit = f.Bus.BeginCommandScope(() =>
        { if (++cacheCalls == 2) { f.Bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain); late = f.Bus.ObserveCommittedTransitions(lateReceipts.Add, _ => { }); } });
        f.Bus.Execute(new FailingInsert(0) { FailRevert = true }); edit.Rollback().Should().ContainSingle();
        cacheCalls.Should().Be(2); f.Transitions.Should().ContainSingle(); lateReceipts.Should().BeEmpty(); late!.Dispose();
    }

    [Fact]
    public void UncertaintyInsideAnInnerScopeWaitsForTheEmptyOuterScopeBoundary()
    {
        var f = new Fixture(); using var observe = f.Observe();
        using var outer = f.Bus.BeginCommandScope();
        using (var inner = f.Bus.BeginCommandScope())
        { f.Bus.Execute(new FailingInsert(0) { FailRevert = true }); inner.Rollback().Should().ContainSingle(); }
        f.Transitions.Should().BeEmpty(); outer.Rollback().Should().BeEmpty();
        f.Transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.UncertainMutation);
    }

    [Fact]
    public void AnAcceptedButUncertainGroupCommitIsOneHistoryBoundaryRatherThanTwoAcceptedEdits()
    {
        var f = new Fixture(); using var observe = f.Observe(); f.Bus.BeginUndoGroup(); Insert(f, "A");
        var failed = new FailingInsert(1) { FailApply = true };
        Action apply = () => f.Bus.Execute(failed); apply.Should().Throw<InvalidOperationException>();
        f.Transitions.Should().BeEmpty(); f.Bus.CommitUndoGroup("accepted earlier command");
        var receipt = f.Transitions.Should().ContainSingle().Which;
        receipt.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
        receipt.After.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
    }

    [Fact]
    public void AbortAndFailedUndoAreUncertaintyBoundariesWithoutManufacturedHistoryAcceptance()
    {
        var f = new Fixture(); using var observe = f.Observe();
        f.Bus.BeginUndoGroup(); Insert(f, "untracked"); f.Bus.AbortUndoGroup();
        f.Transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.UncertainMutation);
        f.Bus.RecordExternalMutation(); var command = new FailingInsert(1); f.Bus.Execute(command);
        f.Transitions.Clear(); command.FailRevert = true;
        Action undo = () => f.Bus.Undo(); undo.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(command.RevertFailure);
        f.Bus.CanUndo.Should().BeTrue(); f.Bus.CanRedo.Should().BeFalse();
        f.Transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.UncertainMutation);
    }

    [Fact]
    public void ExistingChangedReentrancyFinishesBeforeReceiptsAndKeepsTheirCanonicalOrder()
    {
        var f = new Fixture(); var trace = new List<string>(); var raw = 0;
        f.Bus.Changed += () => { var index = ++raw; trace.Add($"raw{index}start"); if (index == 1) Insert(f, "B"); trace.Add($"raw{index}end"); };
        using var a = f.Bus.ObserveCommittedTransitions(t => trace.Add($"a{t.After.ChangeSequence}"), _ => throw new InvalidOperationException("unexpected"));
        using var b = f.Bus.ObserveCommittedTransitions(t => trace.Add($"b{t.After.ChangeSequence}"), _ => throw new InvalidOperationException("unexpected"));
        Insert(f, "A");
        trace.Should().Equal("raw1start", "raw2start", "raw2end", "raw1end", "a1", "b1", "a2", "b2");
    }

    [Fact]
    public void AReceiptObserversReentrantEditQueuesBAfterEveryActiveAObserver()
    {
        var f = new Fixture(); var trace = new List<string>(); var laterLiveSource = false;
        using var a = f.Bus.ObserveCommittedTransitions(t => { trace.Add($"a{t.After.ChangeSequence}"); if (t.After.ChangeSequence == 1) Insert(f, "B"); }, _ => { });
        using var b = f.Bus.ObserveCommittedTransitions(t => { trace.Add($"b{t.After.ChangeSequence}"); if (t.After.ChangeSequence == 1) laterLiveSource = f.Bus.GetCommittedState().Identity != t.After.Identity; }, _ => { });
        Insert(f, "A");
        trace.Should().Equal("a1", "b1", "a2", "b2"); laterLiveSource.Should().BeTrue();
    }

    [Fact]
    public void ASubscriberAddedDuringRawChangedDoesNotReceiveTheAlreadyAcceptedReceipt()
    {
        var f = new Fixture(); var early = new List<DocumentCommittedTransition>(); var late = new List<DocumentCommittedTransition>();
        using var first = f.Bus.ObserveCommittedTransitions(early.Add, _ => { }); IDisposable? added = null;
        DocumentCommittedStateSnapshot subscribedAt = default; var raw = 0;
        f.Bus.Changed += () =>
        {
            if (++raw != 1) return;
            added = f.Bus.ObserveCommittedTransitions(late.Add, _ => { }); subscribedAt = f.Bus.GetCommittedState(); Insert(f, "B");
        };
        Insert(f, "A");
        early.Count.Should().Be(2); late.Should().ContainSingle().Which.Should().BeSameAs(early[1]);
        early[0].After.Should().Be(subscribedAt); late[0].Before.Should().Be(subscribedAt); added!.Dispose();
    }

    [Fact]
    public void SubscribersAddedDuringDeliveryReceiveOnlyBoundariesAcceptedAfterTheirSubscription()
    {
        var f = new Fixture(); var beforeB = new List<DocumentCommittedTransition>(); var afterB = new List<DocumentCommittedTransition>();
        IDisposable? beforeToken = null, afterToken = null;
        using var first = f.Bus.ObserveCommittedTransitions(t =>
        {
            if (t.After.ChangeSequence != 1) return;
            beforeToken = f.Bus.ObserveCommittedTransitions(beforeB.Add, _ => { }); Insert(f, "B");
        }, _ => { });
        using var second = f.Bus.ObserveCommittedTransitions(t =>
        { if (t.After.ChangeSequence == 1) afterToken = f.Bus.ObserveCommittedTransitions(afterB.Add, _ => { }); }, _ => { });
        Insert(f, "A");
        beforeB.Should().ContainSingle().Which.After.ChangeSequence.Should().Be(2); afterB.Should().BeEmpty();
        beforeToken!.Dispose(); afterToken!.Dispose();
    }

    [Fact]
    public void SaturatedChangeSequenceDoesNotHideAcceptedOrUncertainBoundaries()
    {
        var f = new Fixture();
        typeof(DocumentCommandBus).GetField("_committedChangeSequence", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(f.Bus, long.MaxValue);
        using var observe = f.Observe(); var initial = f.Bus.GetCommittedState();
        Insert(f, "A"); Insert(f, "B");
        var failed = new FailingInsert(2) { FailApply = true };
        Action apply = () => f.Bus.Execute(failed); apply.Should().Throw<InvalidOperationException>();
        f.Transitions.Count.Should().Be(3);
        f.Transitions.Should().OnlyContain(t => t.Before.ChangeSequence == long.MaxValue && t.After.ChangeSequence == long.MaxValue);
        f.Transitions[0].Before.Should().Be(initial);
        f.Transitions[0].After.Identity.Should().NotBe(f.Transitions[1].After.Identity);
        f.Transitions[2].Kind.Should().Be(DocumentCommittedTransitionKind.UncertainMutation);
        f.Transitions[2].Before.Should().Be(f.Transitions[1].After); f.Transitions[2].After.Identity.Should().BeNull();
        f.Transitions[2].After.Availability.Should().Be(DocumentCommittedStateAvailability.Uncertain);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NewObserverAndFaultReporterFailuresNeverReplaceTheExistingChangedFailure(bool failRaw)
    {
        var f = new Fixture(); var rawFailure = new InvalidOperationException("legacy Changed");
        var observerFailure = new InvalidOperationException("new observer"); var reported = new List<DocumentCommittedObserverFault>(); var healthy = new List<DocumentCommittedTransition>();
        f.Bus.Changed += () => { if (failRaw) throw rawFailure; };
        using var bad = f.Bus.ObserveCommittedTransitions(_ => throw observerFailure, fault => { reported.Add(fault); throw new InvalidOperationException("reporter"); });
        using var good = f.Bus.ObserveCommittedTransitions(healthy.Add, _ => { });
        Action execute = () => Insert(f, "A");
        if (failRaw) execute.Should().Throw<InvalidOperationException>().Which.Should().BeSameAs(rawFailure); else execute.Should().NotThrow();
        healthy.Should().ContainSingle(); reported.Should().ContainSingle().Which.Exception.Should().BeSameAs(observerFailure);
        reported[0].Transition.Should().BeSameAs(healthy[0]); f.Bus.CanUndo.Should().BeTrue();
        f.Bus.GetCommittedState().Availability.Should().Be(DocumentCommittedStateAvailability.Available);
    }

    [Fact]
    public void DisposingASubscriptionSkipsItsRemainingInFlightCallbackAndLaterReceipts()
    {
        var f = new Fixture(); var first = 0; var second = 0; IDisposable? later = null;
        using var earlier = f.Bus.ObserveCommittedTransitions(_ => { first++; later!.Dispose(); }, _ => { });
        later = f.Bus.ObserveCommittedTransitions(_ => second++, _ => { });
        Insert(f, "A"); Insert(f, "B");
        first.Should().Be(2); second.Should().Be(0); later.Dispose();
    }

    [Fact]
    public void ACanonicalTokenFromABoundViewDoesNotRetargetOrEchoViewNotifications()
    {
        var f = new Fixture(); var current = true; var viewContext = new Context(f.Document);
        var view = DocumentCommandBus.CreateDocumentBound(f.Bus, f.Document, viewContext, () => current);
        using var token = view.ObserveCommittedTransitions(f.Transitions.Add, f.Faults.Add);
        view.Execute(new InsertParagraphCommand(0, new Paragraph("A"))); f.Transitions.Should().ContainSingle();
        current = false; Action refused = () => f.Bus.Undo(); refused.Should().Throw<InvalidOperationException>();
        f.Transitions.Should().ContainSingle(); current = true; f.Bus.Undo();
        f.Transitions.Count.Should().Be(2); view.DetachBinding(); viewContext.Document = Empty();
        f.Bus.Redo(); f.Transitions.Count.Should().Be(3);
        token.Dispose(); Insert(f, "B"); f.Transitions.Count.Should().Be(3);
        f.Faults.Should().BeEmpty();
    }

    [Fact]
    public void NoteAndBodyEditsPublishThroughOneCanonicalAuthorityWithoutVisualEchoes()
    {
        var f = new Fixture(); f.Document.Footnotes[47] = new Footnote(47);
        var projection = Empty(); var note = DocumentCommandBus.CreateNoteBound(f.Bus, f.Document, 47, true, new Context(projection));
        using var observe = f.Observe();
        note.Execute(new InsertParagraphCommand(projection.Blocks.Count, new Paragraph("note")));
        f.Transitions.Should().ContainSingle(); Insert(f, "body");
        f.Transitions.Count.Should().Be(2); note.DetachBinding(); f.Bus.Undo();
        f.Transitions.Count.Should().Be(3);
        f.Transitions.Select(t => t.After.Identity!.Value.AuthorityId).Distinct().Should().ContainSingle();
    }

    [Fact]
    public void ReceiptProductionDoesNotQueryAdditionalCommandPropertiesOrChangeTheirExistingCounts()
    {
        var f = new Fixture(); using var observe = f.Observe(); var command = new PropertySensitiveInsert();
        Action apply = () => f.Bus.Execute(command); apply.Should().NotThrow();
        command.LabelReads.Should().Be(1); command.SizeReads.Should().Be(1); command.KindReads.Should().Be(0);
        f.Transitions.Should().ContainSingle().Which.Kind.Should().Be(DocumentCommittedTransitionKind.HistoryCommit);
    }

    [Fact]
    public void SubscriptionAndPureQueriesNeverPublishOrChangeTheCurrentIdentity()
    {
        var f = new Fixture(); var before = f.Bus.GetCommittedState(); using var observe = f.Observe();
        for (var index = 0; index < 3; index++) f.Bus.GetCommittedState().Should().Be(before);
        f.Transitions.Should().BeEmpty(); observe.Dispose(); Insert(f, "A"); f.Transitions.Should().BeEmpty();
    }

    private static void Insert(Fixture f, string text) => f.Bus.Execute(new InsertParagraphCommand(f.Document.Blocks.Count, new Paragraph(text)));
    private static TextDocument Empty() { var doc = TextDocument.CreateEmpty(); doc.Blocks.Clear(); return doc; }
    private sealed class Context(TextDocument document) : IDocumentCommandContext { public TextDocument Document { get; set; } = document; }
    private sealed class Fixture
    {
        public TextDocument Document { get; } = Empty();
        public DocumentCommandBus Bus { get; }
        public List<DocumentCommittedTransition> Transitions { get; } = [];
        public List<DocumentCommittedObserverFault> Faults { get; } = [];
        public Fixture() { Bus = new(new Context(Document)); }
        public IDisposable Observe() => Bus.ObserveCommittedTransitions(Transitions.Add, Faults.Add);
    }
    private sealed class NoEffect : IDocumentCommand
    {
        public string Label => "none";
        public bool HasEffect(IDocumentCommandContext context) => false;
        public void Apply(IDocumentCommandContext context) => throw new InvalidOperationException("unreachable");
        public void Revert(IDocumentCommandContext context) => throw new InvalidOperationException("unreachable");
    }
    private sealed class FailingInsert(int index) : IDocumentCommand
    {
        private readonly InsertParagraphCommand _insert = new(index, new Paragraph("source"));
        public InvalidOperationException ApplyFailure { get; } = new("source Apply");
        public InvalidOperationException RevertFailure { get; } = new("source Revert");
        public bool FailApply { get; set; }
        public bool FailRevert { get; set; }
        public int Reverts { get; private set; }
        public string Label => "insert";
        public void Apply(IDocumentCommandContext context) { _insert.Apply(context); if (FailApply) throw ApplyFailure; }
        public void Revert(IDocumentCommandContext context) { Reverts++; if (FailRevert) throw RevertFailure; _insert.Revert(context); }
    }
    private sealed class PropertySensitiveInsert : IDocumentCommand
    {
        private readonly InsertParagraphCommand _insert = new(0, new Paragraph("A"));
        public int LabelReads { get; private set; }
        public int SizeReads { get; private set; }
        public int KindReads { get; private set; }
        public string Label { get { LabelReads++; return "insert"; } }
        public int EstimatedBytes { get { SizeReads++; return 256; } }
        public DocumentCommandMutationKind MutationKind { get { KindReads++; throw new InvalidOperationException("not a publication getter"); } }
        public void Apply(IDocumentCommandContext context) => _insert.Apply(context);
        public void Revert(IDocumentCommandContext context) => _insert.Revert(context);
    }
}
