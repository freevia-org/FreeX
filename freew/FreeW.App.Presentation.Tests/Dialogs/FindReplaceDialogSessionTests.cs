using Free.Shared.AppServices;
using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class FindReplaceDialogSessionTests
{
    [Fact]
    public void SetInput_NormalizesWildcardOptionsAndPlansOptionEnablement()
    {
        var session = new FindReplaceDialogSession(new RecordingCommandHost());

        var state = session.SetInput(
            "f*x",
            "wolf",
            matchCase: true,
            wholeWord: true,
            useWildcards: true);

        state.Query.Should().Be("f*x");
        state.Replacement.Should().Be("wolf");
        state.Options.Should().Be(new FindReplaceSearchOptions(
            MatchCase: true,
            WholeWord: false,
            UseWildcards: true));
        state.WholeWordEnabled.Should().BeFalse();
    }

    [Fact]
    public void MissingQuery_ReportsValidationWithoutInvokingCommandHost()
    {
        var host = new RecordingCommandHost();
        var session = new FindReplaceDialogSession(host);
        session.SetInput(null, "wolf", false, false, false);

        session.FindNext().StatusText.Should().Be(FindReplaceDialogPlanner.SearchTermRequiredMessage);
        session.ReplaceNext().StatusText.Should().Be(FindReplaceDialogPlanner.SearchTermRequiredMessage);
        session.ReplaceAll().StatusText.Should().Be(FindReplaceDialogPlanner.SearchTermRequiredMessage);

        host.FindRequest.Should().BeNull();
        host.ReplaceRequest.Should().BeNull();
        host.ReplaceAllRequest.Should().BeNull();
    }

    [Fact]
    public void FindAndReplace_RouteNormalizedRequestsAndOwnStatusTransitions()
    {
        var host = new RecordingCommandHost
        {
            FindResult = false,
            ReplaceResult = true,
        };
        var session = new FindReplaceDialogSession(host);
        session.SetInput("fox", "wolf", true, true, false);

        session.FindNext().StatusText.Should().Be("\"fox\" not found.");
        host.FindRequest.Should().Be(new FindReplaceSearchRequest(
            "fox",
            new FindReplaceSearchOptions(MatchCase: true, WholeWord: true, UseWildcards: false)));

        session.ReplaceNext().StatusText.Should().BeEmpty();
        host.ReplaceRequest.Should().Be(new FindReplaceReplaceRequest(
            "fox",
            "wolf",
            new FindReplaceSearchOptions(MatchCase: true, WholeWord: true, UseWildcards: false)));
    }

    [Fact]
    public void ReplaceRequests_CarryTheHostsClipboardProvider_AndFindRequestsDoNot()
    {
        var host = new RecordingCommandHost { ReplaceResult = true, ReplaceAllResult = new FindReplaceAllExecutionResult(1) };
        var session = new FindReplaceDialogSession(host, clipboardText: () => "clip");
        session.SetInput("fox", "[^c]", false, false, false);

        session.ReplaceNext();
        host.ReplaceRequest!.ClipboardText.Should().NotBeNull();
        FindReplaceDialogPlanner.PlanReplacement(host.ReplaceRequest, "fox").Text.Should().Be("[clip]");

        session.ReplaceAll();
        FindReplaceDialogPlanner.PlanReplacement(host.ReplaceAllRequest!, "fox").Text.Should().Be("[clip]");
    }

    [Fact]
    public void ReplaceRequests_WithoutAClipboardProvider_LeaveTheCodeLiteral()
    {
        var host = new RecordingCommandHost { ReplaceResult = true };
        var session = new FindReplaceDialogSession(host);
        session.SetInput("fox", "[^c]", false, false, false);

        session.ReplaceNext();

        FindReplaceDialogPlanner.PlanReplacement(host.ReplaceRequest!, "fox").Text.Should().Be("[^c]");
    }

    [Fact]
    public void Commands_UseInjectedPolicyTextForValidationAndResults()
    {
        var host = new RecordingCommandHost
        {
            FindResult = false,
            ReplaceAllResult = new FindReplaceAllExecutionResult(2),
        };
        var text = new FindReplacePolicyTextSpec(
            "search required",
            "no matches",
            "no replacements",
            "missing {0}",
            "match {0}/{1}",
            "changed {0} item{1}",
            "made {0} replacements");
        var session = new FindReplaceDialogSession(host, policyText: text);

        session.FindNext().StatusText.Should().Be("search required");
        session.SetInput("fox", "wolf", false, false, false);
        session.FindNext().StatusText.Should().Be("missing fox");
        session.ReplaceAll().StatusText.Should().Be("changed 2 items");
    }

    [Fact]
    public void Execute_AppliesTheInputSchemaAndDispatchesTheSharedAction()
    {
        var host = new RecordingCommandHost { ReplaceResult = true };
        var session = new FindReplaceDialogSession(host);

        var state = session.Execute(
            FindReplaceDialogActionKind.Replace,
            new FindReplaceDialogInput(
                "f*x",
                "wolf",
                MatchCase: true,
                WholeWord: true,
                UseWildcards: true));

        state.Options.WholeWord.Should().BeFalse();
        host.ReplaceRequest.Should().Be(new FindReplaceReplaceRequest(
            "f*x",
            "wolf",
            new FindReplaceSearchOptions(MatchCase: true, WholeWord: false, UseWildcards: true)));
    }

    [Fact]
    public void ReplaceAll_ComposesSelectionAwareStatusFromHostResult()
    {
        var host = new RecordingCommandHost
        {
            ReplaceAllResult = new FindReplaceAllExecutionResult(2, InSelection: true),
        };
        var session = new FindReplaceDialogSession(host, FindReplaceOpenMode.Replace);
        session.SetInput("fox", "wolf", false, false, false);

        var state = session.ReplaceAll();

        state.OpenMode.Should().Be(FindReplaceOpenMode.Replace);
        state.StatusText.Should().Be("Replaced 2 occurrences in selection.");
        host.ReplaceAllRequest.Should().Be(new FindReplaceReplaceRequest(
            "fox",
            "wolf",
            new FindReplaceSearchOptions()));
    }

    [Fact]
    public void ActivationAndExternalStatus_RemainPartOfSessionState()
    {
        var session = new FindReplaceDialogSession(new RecordingCommandHost());

        session.ActivateFor(FindReplaceOpenMode.Replace).OpenMode
            .Should().Be(FindReplaceOpenMode.Replace);
        session.SetStatus("Jumped to Document end.").StatusText
            .Should().Be("Jumped to Document end.");
    }

    [Fact]
    public void SpecialInsertionClampsTheCaretAndReturnsTheProjectedTextAndCaret()
    {
        var session = new FindReplaceDialogSession(new RecordingCommandHost());

        session.PlanSpecialInsertion("abc", caretIndex: 99, "^p")
            .Should().Be(new FindReplaceTextInsertionPlan("abc^p", 5));
        session.PlanSpecialInsertion(null, caretIndex: -4, "?")
            .Should().Be(new FindReplaceTextInsertionPlan("?", 1));
    }

    [Fact]
    public void GoToProjectionOwnsSelectionFallbackAndStatusTransition()
    {
        var document = TextDocument.CreateEmpty();
        var session = new FindReplaceDialogSession(new RecordingCommandHost());

        var targets = session.BuildGoToTargets(document, previousSelectedIndex: 99);
        var execution = session.PlanGoTo(targets.Targets[1], document.Blocks.Count);

        targets.SelectedIndex.Should().Be(0);
        targets.Targets.Select(target => target.Kind).Take(2).Should().Equal(
            FindReplaceGoToTargetKind.DocumentStart,
            FindReplaceGoToTargetKind.DocumentEnd);
        execution.Should().NotBeNull();
        execution!.Kind.Should().Be(FindReplaceGoToTargetKind.DocumentEnd);
        session.State.StatusText.Should().Be(execution.StatusText);
    }

    [Fact]
    public void PreviousActionCarriesFullFindCriteriaWithoutResolvingReplacementClipboard()
    {
        var host = new RecordingCommandHost { FindResult = true }; var reads = 0;
        var session = new FindReplaceDialogSession(host, clipboardText: () => { reads++; return "clipboard"; });
        var format = new FindFormat { Bold = true }; session.SetFormat(FindReplaceDialogFieldKind.Find, format);
        var state = session.Execute(FindReplaceDialogActionKind.FindPrevious,
            new FindReplaceDialogInput("TOKEN", "^c", false, true, false));
        host.PreviousRequest.Should().Be(new FindReplaceSearchRequest("TOKEN", new FindReplaceSearchOptions(false, true, false), format));
        host.FindRequest.Should().BeNull(); host.ReplaceRequest.Should().BeNull(); reads.Should().Be(0);
        state.StatusText.Should().NotBeNullOrWhiteSpace();
    }

    private sealed class RecordingCommandHost : IFindReplaceDialogCommandHost
    {
        public bool FindResult { get; init; }

        public bool ReplaceResult { get; init; }

        public FindReplaceAllExecutionResult ReplaceAllResult { get; init; }

        public FindReplaceSearchRequest? FindRequest { get; private set; }
        public FindReplaceSearchRequest? PreviousRequest { get; private set; }

        public FindReplaceReplaceRequest? ReplaceRequest { get; private set; }

        public FindReplaceReplaceRequest? ReplaceAllRequest { get; private set; }

        public bool FindNext(FindReplaceSearchRequest request)
        {
            FindRequest = request;
            return FindResult;
        }

        public bool FindPrevious(FindReplaceSearchRequest request)
        {
            PreviousRequest = request;
            return FindResult;
        }

        public bool ReplaceNext(FindReplaceReplaceRequest request)
        {
            ReplaceRequest = request;
            return ReplaceResult;
        }

        public FindReplaceAllExecutionResult ReplaceAll(FindReplaceReplaceRequest request)
        {
            ReplaceAllRequest = request;
            return ReplaceAllResult;
        }
    }
}
