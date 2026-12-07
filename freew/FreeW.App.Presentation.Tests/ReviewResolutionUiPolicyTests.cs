using Free.Shared.Ribbon;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Panes;
using FreeW.App.Presentation.Ribbon;

namespace FreeW.App.Presentation.Tests;

public sealed class ReviewResolutionUiPolicyTests
{
    [Fact]
    public void ExistingActionAndStateConstructorsAndDeconstructionRemainCompatible()
    {
        var (session, _, _) = Create(); var entry = session.Review.ListRevisions()[0];
        Func<RevisionEntry, bool> single = _ => false; Func<bool> all = () => false;
        var actions = new ReviewingPaneMutationActions(single, single, all, all);
        var (accept, reject, acceptAll, rejectAll) = actions;
        accept.Should().BeSameAs(single); reject.Should().BeSameAs(single);
        acceptAll.Should().BeSameAs(all); rejectAll.Should().BeSameAs(all);
        var state = new ReviewingPaneViewState([entry], 0, ReviewRevisionSortOrder.Sequence);
        var (entries, selected, order) = state;
        entries.Should().ContainSingle().Which.Should().BeSameAs(entry); selected.Should().Be(0);
        order.Should().Be(ReviewRevisionSortOrder.Sequence); state.CanResolveSelected.Should().BeTrue();
        var protectedState = state with { ResolutionAllowed = false };
        protectedState.CanResolveSelected.Should().BeFalse(); protectedState.CanResolveAll.Should().BeFalse();
        protectedState.SelectedRevision.Should().BeSameAs(entry); protectedState.HasSelectedRevision.Should().BeTrue();
    }

    [Fact]
    public void ProtectedPaneSelectionAndWrappingNavigationKeepTheOriginalRow()
    {
        var (session, properties, _) = Create(); var pane = Pane(session);
        pane.Refresh(); var original = pane.SelectIndex(0).NavigateToRevision; original.Should().NotBeNull();
        original!.Target.Should().Be(RevisionEntryTarget.ParagraphProperties);
        session.Document.Protection = new(ProtectionMode.ReadOnly);
        var locked = pane.Refresh().State;
        locked.SelectedRevision.Should().NotBeNull();
        RevisionList.IsSameTarget(locked.SelectedRevision!, original).Should().BeTrue();
        locked.CanResolveSelected.Should().BeFalse(); locked.CanResolveAll.Should().BeFalse();
        pane.Step(1).NavigateToRevision.Should().NotBeNull();
        var wrapped = pane.Step(1).NavigateToRevision; wrapped.Should().NotBeNull();
        RevisionList.IsSameTarget(wrapped!, original).Should().BeTrue();
        pane.RejectSelected().MutationApplied.Should().BeFalse();
        properties.ParagraphFormatRevision.Should().NotBeNull(); session.Commands.CanUndo.Should().BeFalse();
        session.Document.Protection = ProtectionSettings.Unprotected;
        pane.Refresh().State.CanResolveSelected.Should().BeTrue();
        pane.Accept(original).MutationApplied.Should().BeTrue();
        properties.ParagraphFormatRevision.Should().BeNull();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CachedEnabledPaneCannotInvokeResolutionAfterTheLivePolicyLocks(bool bulk)
    {
        var (session, properties, _) = Create(); var calls = 0;
        var pane = Pane(session, () => calls++); pane.Refresh().State.CanResolveSelected.Should().BeTrue();
        session.Document.MarkedAsFinal = true;
        var result = bulk ? pane.AcceptAll() : pane.AcceptSelected();
        result.MutationApplied.Should().BeFalse(); calls.Should().Be(0);
        result.State.SelectedRevision.Should().NotBeNull(); result.State.ResolutionAllowed.Should().BeFalse();
        properties.ParagraphFormatRevision.Should().NotBeNull(); session.Commands.CanUndo.Should().BeFalse();
        session.Document.MarkedAsFinal = false; pane.Refresh();
        (bulk ? pane.AcceptAll() : pane.AcceptSelected()).MutationApplied.Should().BeTrue(); calls.Should().Be(1);
        properties.ParagraphFormatRevision.Should().BeNull();
    }

    [Fact]
    public void SelectedRibbonStateAndDirectExecutionShareTheLivePolicyButNavigationRemainsAvailable()
    {
        var (session, properties, _) = Create(); var pane = Pane(session); pane.Refresh();
        var bindings = new FreeWRibbonCommandBindingPorts(); var navigation = 0;
        ReviewChangeRibbonWorkflow.Register(bindings, new ReviewChangeRibbonPorts(
            () => navigation++, () => navigation++, () => pane.AcceptSelected(), () => pane.RejectSelected())
        { CanResolveRevisions = () => session.Review.CanResolveRevisions });
        var accept = Command(bindings, "freew.accept-change"); var reject = Command(bindings, "freew.reject-change");
        State(accept).IsEnabled.Should().BeTrue();
        session.Document.Protection = new(ProtectionMode.TrackChangesOnly);
        State(accept).IsEnabled.Should().BeFalse(); State(reject).IsEnabled.Should().BeFalse();
        accept.Execute(RibbonCommandContext.Empty); reject.Execute(RibbonCommandContext.Empty);
        properties.ParagraphFormatRevision.Should().NotBeNull(); session.Commands.CanUndo.Should().BeFalse();
        var route = FreeWRibbonCommandWorkflow.Routes.Single(item => item.Action == FreeWRibbonCommandAction.NextChange);
        Command(bindings, route.CommandId).Execute(RibbonCommandContext.Empty); navigation.Should().Be(1);
        session.Document.Protection = ProtectionSettings.Unprotected;
        State(accept).IsEnabled.Should().BeTrue(); accept.Execute(RibbonCommandContext.Empty);
        properties.ParagraphFormatRevision.Should().BeNull(); session.Commands.CanUndo.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BulkRibbonChecksBeforeAndAfterPreparationAndNeverReportsAMockedMutation(bool lockedBefore)
    {
        var (session, properties, _) = Create(); var registry = new RibbonCommandRegistry();
        var prepares = 0; var calls = 0; var lockDuringPrepare = true;
        var ports = TrackingBindings(() =>
        {
            prepares++;
            if (lockDuringPrepare) session.Document.Protection = new(ProtectionMode.ReadOnly);
        }, () => { calls++; session.Review.TryResolveAllRevisions(RevisionResolutionAction.Accept).Should().BeTrue(); },
            () => session.Review.CanResolveRevisions);
        ReviewTrackingRibbonWorkflow.Register(registry, ports);
        var accept = Command(registry, "freew.accept-all");
        if (lockedBefore) session.Document.Protection = new(ProtectionMode.ReadOnly);
        State(accept).IsEnabled.Should().Be(!lockedBefore);
        accept.Execute(RibbonCommandContext.Empty);
        prepares.Should().Be(lockedBefore ? 0 : 1); calls.Should().Be(0);
        properties.ParagraphFormatRevision.Should().NotBeNull(); session.Commands.CanUndo.Should().BeFalse();
        session.Document.Protection = ProtectionSettings.Unprotected; lockDuringPrepare = false;
        State(accept).IsEnabled.Should().BeTrue(); accept.Execute(RibbonCommandContext.Empty);
        calls.Should().Be(1); properties.ParagraphFormatRevision.Should().BeNull();
    }

    private static ReviewTrackingCommandBindings TrackingBindings(Action prepare, Action resolve, Func<bool> allowed) => new(
        PrepareExecution: prepare, IsTrackChangesEnabled: () => false, HasSelection: () => false,
        ToggleTrackChanges: () => { }, MarkSelectionAsInsertion: () => { },
        IsTrackFormattingEnabled: () => true, ToggleTrackFormatting: () => { },
        GetDisplayForReview: () => ReviewDisplayMode.AllMarkup, ApplyDisplayForReview: _ => { },
        ShowMarkupInsertionsAndDeletions: () => true, ApplyShowMarkupInsertionsAndDeletions: _ => { },
        ShowMarkupComments: () => true, ApplyShowMarkupComments: _ => { },
        ShowMarkupFormatting: () => true, ApplyShowMarkupFormatting: _ => { },
        AcceptAllRevisions: resolve, RejectAllRevisions: resolve) { CanResolveRevisions = allowed };

    private static ReviewingPaneSession Pane(DocumentEditingSession session, Action? invoked = null)
    {
        bool Resolve(RevisionEntry entry, RevisionResolutionAction action)
        {
            invoked?.Invoke();
            return session.Review.ResolveRevisionTarget(entry) is { } target && session.Review.TryResolveRevision(target, action);
        }
        bool ResolveAll(RevisionResolutionAction action)
        {
            invoked?.Invoke(); return session.Review.TryResolveAllRevisions(action);
        }
        return new ReviewingPaneSession(session.Review.ListRevisions, new ReviewingPaneMutationActions(
            entry => Resolve(entry, RevisionResolutionAction.Accept), entry => Resolve(entry, RevisionResolutionAction.Reject),
            () => ResolveAll(RevisionResolutionAction.Accept), () => ResolveAll(RevisionResolutionAction.Reject))
        { CanResolveRevisions = () => session.Review.CanResolveRevisions });
    }

    // The local helpers below are data-only test ports into the actual portable session.
    private static (DocumentEditingSession Session, Paragraph Properties, Paragraph Mark) Create()
    {
        var document = new TextDocument();
        var properties = new Paragraph("Properties") { StyleId = "Heading1",
            ParagraphFormatRevision = new(ParagraphFormatting.Default, "Review source", "2026-01-01T00:00:00Z")
                { PreviousStyle = new("Normal") } };
        var mark = new Paragraph("Mark") { MarkRevision = RevisionKind.Inserted };
        document.Blocks.Add(properties); document.Blocks.Add(mark);
        var session = new DocumentEditingSession(); session.LoadDocument(document); return (session, properties, mark);
    }

    private static IRibbonCommand Command(IRibbonCommandRegistry registry, RibbonCommandId id)
    {
        registry.TryGet(id, out var command).Should().BeTrue(); return command!;
    }
    private static RibbonCommandState State(IRibbonCommand command) =>
        command.Should().BeAssignableTo<IRibbonStatefulCommand>().Which.GetState();
}
