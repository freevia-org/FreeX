using FluentAssertions;

using FreeX.App.Presentation.Calculation;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Calculation;

public sealed class CalculationOptionsSubmissionTests
{
    [Fact]
    public void Plan_UnchangedAutomaticChoicePreservesAutomaticExceptDataTables()
    {
        var initial = new CalculationOptionsDialogState(
            AutoCalculate: true,
            IterativeCalculation: false,
            MaxCalculationIterations: null,
            MaxCalculationChange: null,
            WorkbookCalculationMode.AutomaticExceptDataTables);

        var submission = CalculationOptionsSubmissionPlanner.Plan(
            initial,
            autoCalculate: true,
            iterativeCalculation: false,
            CalculationCommandPolicy.DefaultMaxCalculationIterations,
            CalculationCommandPolicy.DefaultMaxCalculationChange);

        submission.Should().BeNull();
    }

    [Fact]
    public void Plan_IterativeOnlyEditDoesNotCollapseAutomaticExceptDataTables()
    {
        var initial = new CalculationOptionsDialogState(
            true,
            false,
            null,
            null,
            WorkbookCalculationMode.AutomaticExceptDataTables);

        var submission = CalculationOptionsSubmissionPlanner.Plan(
            initial,
            autoCalculate: true,
            iterativeCalculation: true,
            maxCalculationIterations: 50,
            maxCalculationChange: 0.01);

        submission.Should().NotBeNull();
        submission!.RequestedMode.Should().BeNull();
        submission.IterativeCalculation.Should().Be(new IterativeCalculationSubmission(true, 50, 0.01));
    }

    [Theory]
    [InlineData(true, false, WorkbookCalculationMode.Manual)]
    [InlineData(false, true, WorkbookCalculationMode.Automatic)]
    public void Plan_ChangedTwoStateChoiceRequestsExpectedMode(
        bool initialAutoCalculate,
        bool requestedAutoCalculate,
        WorkbookCalculationMode expectedMode)
    {
        var initial = new CalculationOptionsDialogState(
            initialAutoCalculate,
            false,
            null,
            null);

        var submission = CalculationOptionsSubmissionPlanner.Plan(
            initial,
            requestedAutoCalculate,
            iterativeCalculation: false,
            CalculationCommandPolicy.DefaultMaxCalculationIterations,
            CalculationCommandPolicy.DefaultMaxCalculationChange);

        submission!.RequestedMode.Should().Be(expectedMode);
        submission.IterativeCalculation.Should().BeNull();
    }

    [Fact]
    public void Coordinator_AppliesModeAndIterativeChangesThroughWorkflow()
    {
        var workbook = new Workbook("Book")
        {
            CalculationMode = WorkbookCalculationMode.AutomaticExceptDataTables,
        };
        workbook.AddSheet("Sheet1");
        var recalculationCount = 0;
        var workflow = new CalculationWorkflowSession(
            workbook,
            (command, _) =>
            {
                var result = command.Apply(new TestCommandContext(workbook));
                return new CalculationCommandExecutionResult(result.Success, result.ErrorMessage);
            },
            new CalculationRecalculationOperations(
                () => recalculationCount++,
                () => recalculationCount++,
                () => recalculationCount++,
                () => recalculationCount++));
        var submission = new CalculationOptionsSubmission(
            WorkbookCalculationMode.Manual,
            new IterativeCalculationSubmission(true, 25, 0.05));

        var outcome = CalculationOptionsSubmissionCoordinator.Apply(workflow, submission);

        outcome.Success.Should().BeTrue();
        workbook.CalculationMode.Should().Be(WorkbookCalculationMode.Manual);
        workbook.IterativeCalculation.Should().BeTrue();
        workbook.MaxCalculationIterations.Should().Be(25);
        workbook.MaxCalculationChange.Should().Be(0.05);
        recalculationCount.Should().Be(1);
    }

    [Fact]
    public void Plan_UnchangedMultiThreadedSettingsSubmitNothing()
    {
        var workbook = new Workbook("Book") { ConcurrentManualThreadCount = 6 };
        var initial = CalculationOptionsDialogState.FromWorkbook(workbook);
        initial.ConcurrentCalculation.Should().BeTrue();
        initial.ConcurrentManualThreadCount.Should().Be(6);

        CalculationOptionsSubmissionPlanner.Plan(
                initial,
                autoCalculate: true,
                iterativeCalculation: false,
                CalculationCommandPolicy.DefaultMaxCalculationIterations,
                CalculationCommandPolicy.DefaultMaxCalculationChange,
                concurrentCalculation: true,
                concurrentManualThreadCount: 6)
            .Should().BeNull();

        // The five-argument overload keeps whatever the dialog opened with.
        CalculationOptionsSubmissionPlanner.Plan(
                initial,
                autoCalculate: true,
                iterativeCalculation: false,
                CalculationCommandPolicy.DefaultMaxCalculationIterations,
                CalculationCommandPolicy.DefaultMaxCalculationChange)
            .Should().BeNull();
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, 2)]
    [InlineData(false, 8)]
    public void Plan_ChangedMultiThreadedSettingsAreSubmittedAlone(bool enabled, int? threads)
    {
        var initial = CalculationOptionsDialogState.FromWorkbook(new Workbook("Book"));

        var submission = CalculationOptionsSubmissionPlanner.Plan(
            initial,
            autoCalculate: true,
            iterativeCalculation: false,
            CalculationCommandPolicy.DefaultMaxCalculationIterations,
            CalculationCommandPolicy.DefaultMaxCalculationChange,
            enabled,
            threads);

        submission.Should().NotBeNull();
        submission!.RequestedMode.Should().BeNull();
        submission.IterativeCalculation.Should().BeNull();
        submission.ConcurrentCalculation.Should().Be(new ConcurrentCalculationSubmission(enabled, threads));
    }

    [Fact]
    public void Coordinator_AppliesMultiThreadedSettingsUndoablyWithoutRecalculating()
    {
        var workbook = new Workbook("Book");
        workbook.AddSheet("Sheet1");
        var recalculationCount = 0;
        IWorkbookCommand? executed = null;
        var workflow = new CalculationWorkflowSession(
            workbook,
            (command, _) =>
            {
                executed = command;
                var result = command.Apply(new TestCommandContext(workbook));
                return new CalculationCommandExecutionResult(result.Success, result.ErrorMessage);
            },
            new CalculationRecalculationOperations(
                () => recalculationCount++,
                () => recalculationCount++,
                () => recalculationCount++,
                () => recalculationCount++));

        var outcome = CalculationOptionsSubmissionCoordinator.Apply(
            workflow,
            new CalculationOptionsSubmission(null, null, new ConcurrentCalculationSubmission(false, 3)));

        outcome.Success.Should().BeTrue();
        outcome.ConcurrentOutcome.Should().NotBeNull();
        workbook.ConcurrentCalculation.Should().BeFalse();
        workbook.ConcurrentManualThreadCount.Should().Be(3);
        recalculationCount.Should().Be(0, "the thread setting changes speed, never results");

        executed.Should().BeOfType<SetConcurrentCalculationOptionsCommand>();
        executed!.Revert(new TestCommandContext(workbook));
        workbook.ConcurrentCalculation.Should().BeTrue();
        workbook.ConcurrentManualThreadCount.Should().BeNull();
    }

    [Fact]
    public void Command_RejectsThreadCountsExcelDoesNotAccept()
    {
        var workbook = new Workbook("Book");
        new SetConcurrentCalculationOptionsCommand(true, 0).Apply(new TestCommandContext(workbook)).Success.Should().BeFalse();
        new SetConcurrentCalculationOptionsCommand(true, 1025).Apply(new TestCommandContext(workbook)).Success.Should().BeFalse();
        workbook.ConcurrentManualThreadCount.Should().BeNull();
    }

    [Theory]
    [InlineData("4", true, 4)]
    [InlineData(" 1024 ", true, 1024)]
    [InlineData("0", false, 0)]
    [InlineData("1025", false, 0)]
    [InlineData("2.5", false, 0)]
    [InlineData("", false, 0)]
    public void ThreadCountParser_AcceptsWholeNumbersFromOneTo1024(string text, bool valid, int expected)
    {
        CalculationOptionsInputParser.TryParseThreadCount(text, out var threads).Should().Be(valid);
        threads.Should().Be(expected);
    }

    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) => Workbook.GetSheet(sheetId)!;
    }
}
