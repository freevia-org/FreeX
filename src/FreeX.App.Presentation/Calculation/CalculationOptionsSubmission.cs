using FreeX.Core.Model;

namespace FreeX.App.Presentation.Calculation;

/// <summary>
/// Calculation state captured when an Options dialog opens. The two-state dialog projection keeps
/// the exact workbook mode so AutomaticExceptDataTables is not collapsed when the user leaves the
/// Automatic/Manual choice unchanged.
/// </summary>
public sealed record CalculationOptionsDialogState(
    bool AutoCalculate,
    bool IterativeCalculation,
    int? MaxCalculationIterations,
    double? MaxCalculationChange,
    WorkbookCalculationMode CalculationMode,
    bool ConcurrentCalculation = true,
    int? ConcurrentManualThreadCount = null)
{
    public CalculationOptionsDialogState(
        bool AutoCalculate,
        bool IterativeCalculation,
        int? MaxCalculationIterations,
        double? MaxCalculationChange)
        : this(
            AutoCalculate,
            IterativeCalculation,
            MaxCalculationIterations,
            MaxCalculationChange,
            AutoCalculate ? WorkbookCalculationMode.Automatic : WorkbookCalculationMode.Manual)
    {
    }

    public static CalculationOptionsDialogState FromWorkbook(Workbook workbook)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        return new CalculationOptionsDialogState(
            workbook.CalculationMode != WorkbookCalculationMode.Manual,
            workbook.IterativeCalculation,
            workbook.MaxCalculationIterations,
            workbook.MaxCalculationChange,
            workbook.CalculationMode,
            workbook.ConcurrentCalculation,
            workbook.ConcurrentManualThreadCount);
    }

    public static CalculationOptionsDialogState FromAppDefault(bool autoCalculate) => new(
        autoCalculate,
        IterativeCalculation: false,
        MaxCalculationIterations: null,
        MaxCalculationChange: null,
        autoCalculate ? WorkbookCalculationMode.Automatic : WorkbookCalculationMode.Manual);
}

public sealed record IterativeCalculationSubmission(
    bool Enabled,
    int MaxIterations,
    double MaxChange);

/// <summary>Excel's "Enable multi-threaded calculation" and thread count (null = all processors).</summary>
public sealed record ConcurrentCalculationSubmission(
    bool Enabled,
    int? ManualThreadCount);

public sealed record CalculationOptionsSubmission(
    WorkbookCalculationMode? RequestedMode,
    IterativeCalculationSubmission? IterativeCalculation,
    ConcurrentCalculationSubmission? ConcurrentCalculation = null);

public static class CalculationOptionsSubmissionPlanner
{
    public static CalculationOptionsSubmission? Plan(
        CalculationOptionsDialogState initial,
        bool autoCalculate,
        bool iterativeCalculation,
        int maxCalculationIterations,
        double maxCalculationChange)
    {
        ArgumentNullException.ThrowIfNull(initial);
        return Plan(
            initial,
            autoCalculate,
            iterativeCalculation,
            maxCalculationIterations,
            maxCalculationChange,
            initial.ConcurrentCalculation,
            initial.ConcurrentManualThreadCount);
    }

    /// <param name="concurrentManualThreadCount">The "Manually" thread count, or null for "Use all processors on this computer".</param>
    public static CalculationOptionsSubmission? Plan(
        CalculationOptionsDialogState initial,
        bool autoCalculate,
        bool iterativeCalculation,
        int maxCalculationIterations,
        double maxCalculationChange,
        bool concurrentCalculation,
        int? concurrentManualThreadCount)
    {
        ArgumentNullException.ThrowIfNull(initial);

        WorkbookCalculationMode? requestedMode = initial.AutoCalculate == autoCalculate
            ? null
            : autoCalculate
                ? WorkbookCalculationMode.Automatic
                : WorkbookCalculationMode.Manual;

        var iterativeChanged =
            initial.IterativeCalculation != iterativeCalculation ||
            (initial.MaxCalculationIterations ?? CalculationCommandPolicy.DefaultMaxCalculationIterations) !=
            maxCalculationIterations ||
            (initial.MaxCalculationChange ?? CalculationCommandPolicy.DefaultMaxCalculationChange) !=
            maxCalculationChange;

        var iterativeSubmission = iterativeChanged
            ? new IterativeCalculationSubmission(
                iterativeCalculation,
                maxCalculationIterations,
                maxCalculationChange)
            : null;

        var concurrentSubmission =
            initial.ConcurrentCalculation != concurrentCalculation ||
            initial.ConcurrentManualThreadCount != concurrentManualThreadCount
                ? new ConcurrentCalculationSubmission(concurrentCalculation, concurrentManualThreadCount)
                : null;

        return requestedMode is null && iterativeSubmission is null && concurrentSubmission is null
            ? null
            : new CalculationOptionsSubmission(requestedMode, iterativeSubmission, concurrentSubmission);
    }
}

public sealed record CalculationOptionsSubmissionOutcome(
    CalculationWorkflowOutcome? ModeOutcome,
    IterativeCalculationWorkflowOutcome? IterativeOutcome,
    IterativeCalculationWorkflowOutcome? ConcurrentOutcome = null)
{
    public bool Success =>
        ModeOutcome?.Success != false &&
        IterativeOutcome?.Success != false &&
        ConcurrentOutcome?.Success != false;
}

/// <summary>
/// Executes an Options-dialog calculation submission through the shared calculation workflow.
/// Renderers retain responsibility for presenting status/errors and refreshing native controls.
/// </summary>
public static class CalculationOptionsSubmissionCoordinator
{
    public static CalculationOptionsSubmissionOutcome Apply(
        CalculationWorkflowSession workflow,
        CalculationOptionsSubmission? submission)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        if (submission is null)
            return new CalculationOptionsSubmissionOutcome(null, null);

        CalculationWorkflowOutcome? modeOutcome = null;
        if (submission.RequestedMode is { } requestedMode)
        {
            modeOutcome = workflow.ChangeMode(requestedMode);
            if (!modeOutcome.Success)
                return new CalculationOptionsSubmissionOutcome(modeOutcome, null);
        }

        IterativeCalculationWorkflowOutcome? iterativeOutcome = null;
        if (submission.IterativeCalculation is { } iterative)
        {
            iterativeOutcome = workflow.ChangeIterativeCalculation(
                iterative.Enabled,
                iterative.MaxIterations,
                iterative.MaxChange);
        }

        IterativeCalculationWorkflowOutcome? concurrentOutcome = null;
        if (submission.ConcurrentCalculation is { } concurrent)
            concurrentOutcome = workflow.ChangeConcurrentCalculation(concurrent.Enabled, concurrent.ManualThreadCount);

        return new CalculationOptionsSubmissionOutcome(modeOutcome, iterativeOutcome, concurrentOutcome);
    }
}
