using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

public sealed record PageLayoutCommandExecutionPlan(
    IWorkbookCommand Command,
    string CommandLabel,
    PageLayoutCommandStatusPlan? Status = null,
    string? SuccessStatusText = null,
    string? FailureStatusText = null);

public sealed record PageSetupCommandExecutionPlan(
    PageLayoutCommandExecutionPlan Execution,
    PageSetupDialogFollowUpAction FollowUpAction);

public sealed record PageSetupCommandExecutionBuildResult(
    PageSetupCommandExecutionPlan? Plan,
    PageSetupSubmissionValidation? Validation)
{
    public bool Success => Plan is not null;

    public static PageSetupCommandExecutionBuildResult Ok(PageSetupCommandExecutionPlan plan) =>
        new(plan, null);

    public static PageSetupCommandExecutionBuildResult Fail(PageSetupSubmissionValidation validation) =>
        new(null, validation);
}

/// <summary>
/// Owns the target-sheet set and portable command composition for Page Layout actions. Platform hosts
/// remain responsible for native controls, dialogs, command execution, and visual refreshes.
/// </summary>
public sealed class PageLayoutCommandSession
{
    private readonly IReadOnlyList<SheetId> _targetSheetIds;

    public PageLayoutCommandSession(IEnumerable<SheetId> targetSheetIds)
    {
        ArgumentNullException.ThrowIfNull(targetSheetIds);

        _targetSheetIds = targetSheetIds.Distinct().ToArray();
        if (_targetSheetIds.Count == 0)
            throw new ArgumentException("At least one target sheet is required.", nameof(targetSheetIds));
    }

    public IReadOnlyList<SheetId> TargetSheetIds => _targetSheetIds;

    public PageLayoutCommandExecutionPlan PlanMargins(WorksheetPageMargins margins) =>
        PlanForTargets(
            PageLayoutRibbonActionPlanner.PageMarginsCommandLabel,
            sheetId => PageLayoutRibbonCommandPlanner.BuildMarginsCommand(sheetId, margins),
            PageLayoutStatusPlanner.PageSetupSubmission);

    public PageLayoutCommandExecutionPlan PlanMarginsPreset(PageLayoutMarginPreset preset)
    {
        var presetPlan = PageLayoutRibbonActionPlanner.PlanMarginsPreset(preset);
        return PlanForTargets(
            presetPlan.CommandLabel,
            sheetId => PageLayoutRibbonCommandPlanner.BuildMarginsCommand(
                sheetId,
                presetPlan.Value,
                presetPlan.HeaderMargin,
                presetPlan.FooterMargin),
            PageLayoutStatusPlanner.ForPreset(presetPlan));
    }

    public PageLayoutCommandExecutionPlan PlanOrientationPreset(PageLayoutOrientationPreset preset)
    {
        var presetPlan = PageLayoutRibbonActionPlanner.PlanOrientationPreset(preset);
        return PlanForTargets(
            presetPlan.CommandLabel,
            sheetId => PageLayoutRibbonCommandPlanner.BuildOrientationCommand(sheetId, presetPlan.Value),
            PageLayoutStatusPlanner.ForPreset(presetPlan));
    }

    public PageLayoutCommandExecutionPlan PlanPaperSizePreset(PageLayoutPaperSizePreset preset)
    {
        var presetPlan = PageLayoutRibbonActionPlanner.PlanPaperSizePreset(preset);
        return PlanForTargets(
            presetPlan.CommandLabel,
            sheetId => PageLayoutRibbonCommandPlanner.BuildPaperSizeCommand(sheetId, presetPlan.Value),
            PageLayoutStatusPlanner.ForPreset(presetPlan));
    }

    public PageLayoutCommandExecutionPlan PlanSetPrintArea(GridRange range) =>
        PlanForTargets(
            PageLayoutRibbonActionPlanner.PrintAreaCommandLabel,
            sheetId => PageLayoutRibbonCommandPlanner.BuildSetPrintAreaCommand(sheetId, range),
            PageLayoutStatusPlanner.PrintAreaSet);

    public PageLayoutCommandExecutionPlan PlanSetPrintAreas(IReadOnlyList<GridRange> ranges)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        var snapshot = ranges.ToArray();
        return PlanForTargets(
            PageLayoutRibbonActionPlanner.PrintAreaCommandLabel,
            sheetId => PageSetupCommandFactory.BuildPrintAreasCommand(sheetId, snapshot),
            PageLayoutStatusPlanner.PrintAreaSet);
    }

    public PageLayoutCommandExecutionPlan PlanClearPrintArea() =>
        PlanForTargets(
            PageLayoutRibbonActionPlanner.PrintAreaCommandLabel,
            PageLayoutRibbonCommandPlanner.BuildClearPrintAreaCommand,
            PageLayoutStatusPlanner.PrintAreaClear);

    public PageLayoutCommandExecutionPlan PlanSetBackground(WorksheetBackgroundImage background)
    {
        ArgumentNullException.ThrowIfNull(background);

        return PlanForTargets(
            PageLayoutRibbonActionPlanner.BackgroundCommandLabel,
            sheetId => PageLayoutRibbonCommandPlanner.BuildSetBackgroundCommand(sheetId, background),
            PageLayoutStatusPlanner.BackgroundSet);
    }

    public PageLayoutCommandExecutionPlan PlanClearBackground() =>
        PlanForTargets(
            PageLayoutRibbonActionPlanner.ClearBackgroundCommandLabel,
            PageLayoutRibbonCommandPlanner.BuildClearBackgroundCommand,
            PageLayoutStatusPlanner.BackgroundClear);

    public PageLayoutCommandExecutionPlan PlanScaleToFit(
        WorksheetScaleToFit scaleToFit,
        string? successStatusText = null) =>
        PlanForTargets(
            PageLayoutRibbonActionPlanner.ScaleToFitCommandLabel,
            sheetId => PageLayoutRibbonCommandPlanner.BuildScaleToFitCommand(sheetId, scaleToFit),
            successStatusText: successStatusText,
            failureStatusText: "Scale to fit failed.");

    public PageLayoutScaleCommitPlan PlanScaleCommit(
        PageLayoutScaleField field,
        WorksheetScaleToFit current,
        string text) =>
        PageLayoutRibbonPolicyPlanner.PlanScaleCommit(field, current, text);

    public PageLayoutCommandExecutionPlan PlanPageBreakAction(
        PageBreakMenuAction action,
        GridRange selection,
        IEnumerable<uint> currentRowBreaks,
        IEnumerable<uint> currentColumnBreaks)
    {
        var actionPlan = PageLayoutRibbonCommandPlanner.PlanPageBreakAction(
            action,
            selection,
            currentRowBreaks,
            currentColumnBreaks);
        return PlanPageBreaks(actionPlan, actionPlan.Status);
    }

    public PageLayoutCommandExecutionPlan PlanPageBreaks(
        IReadOnlyList<uint> rowBreaks,
        IReadOnlyList<uint> columnBreaks,
        string? successStatusText = null) =>
        PlanForTargets(
            PageLayoutRibbonActionPlanner.PageBreaksCommandLabel,
            sheetId => PageLayoutRibbonCommandPlanner.BuildPageBreaksCommand(sheetId, rowBreaks, columnBreaks),
            PageLayoutStatusPlanner.PageBreaks,
            successStatusText: successStatusText);

    public PageLayoutCommandExecutionPlan PlanPageBreaks(
        PageBreakActionPlan plan,
        string? successStatusText = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return PlanPageBreaks(plan.RowBreaks, plan.ColumnBreaks, successStatusText);
    }

    public PageLayoutCommandExecutionPlan PlanPageBreaks(PageBreakSelectionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return PlanPageBreaks(plan.RowBreaks, plan.ColumnBreaks);
    }

    public PageLayoutCommandExecutionPlan PlanMovePageBreak(
        PageBreakAxis axis,
        uint originalIndex,
        uint? newIndex,
        IEnumerable<uint> currentRowBreaks,
        IEnumerable<uint> currentColumnBreaks) =>
        PlanPageBreaks(PageBreakSelectionPlanner.Move(
            axis,
            originalIndex,
            newIndex,
            currentRowBreaks,
            currentColumnBreaks));

    public PageSetupCommandExecutionBuildResult TryPlanPageSetup(
        Sheet sourceSheet,
        PageSetupDialogFields fields,
        PageSetupDialogAction requestedAction = PageSetupDialogAction.Ok)
    {
        ArgumentNullException.ThrowIfNull(sourceSheet);
        ArgumentNullException.ThrowIfNull(fields);

        var submissionBuild = PageSetupSubmissionPlanner.TryBuild(sourceSheet, fields, requestedAction);
        if (!submissionBuild.Success)
            return PageSetupCommandExecutionBuildResult.Fail(submissionBuild.Validation!);

        var submission = submissionBuild.Submission!;
        var commandBuild = submission.TryBuildCompositeCommandForTargets(sourceSheet, _targetSheetIds);
        if (!commandBuild.Success)
            return PageSetupCommandExecutionBuildResult.Fail(commandBuild.Validation!);

        return PageSetupCommandExecutionBuildResult.Ok(new PageSetupCommandExecutionPlan(
            new PageLayoutCommandExecutionPlan(
                commandBuild.Command!,
                PageSetupSubmissionPlanner.DefaultCommandLabel,
                PageLayoutStatusPlanner.PageSetupSubmission),
            submission.FollowUpAction));
    }

    public PageLayoutCommandExecutionPlan PlanHeaderFooter(
        HeaderFooterEditorState request,
        string? successStatusText = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        return PlanForTargets(
            PageLayoutRibbonActionPlanner.HeaderFooterCommandLabel,
            sheetId => PageSetupCommandFactory.BuildHeaderFooterCommand(sheetId, request),
            PageLayoutStatusPlanner.PageSetupSubmission,
            successStatusText);
    }

    public PageLayoutCommandExecutionPlan PlanPrintGridlines(
        bool printGridlines,
        bool currentPrintHeadings) =>
        PlanPrintGridlines(printGridlines, _ => currentPrintHeadings);

    public PageLayoutCommandExecutionPlan PlanPrintGridlines(
        bool printGridlines,
        Func<SheetId, bool> currentPrintHeadings)
    {
        ArgumentNullException.ThrowIfNull(currentPrintHeadings);
        return PlanForTargets(
            PageLayoutRibbonActionPlanner.PrintGridlinesCommandLabel,
            sheetId => PageLayoutRibbonCommandPlanner.BuildPrintGridlinesCommand(
                sheetId,
                printGridlines,
                currentPrintHeadings(sheetId)),
            PageLayoutStatusPlanner.PrintOptions);
    }

    public PageLayoutCommandExecutionPlan PlanPrintHeadings(
        bool currentPrintGridlines,
        bool printHeadings) =>
        PlanPrintHeadings(_ => currentPrintGridlines, printHeadings);

    public PageLayoutCommandExecutionPlan PlanPrintHeadings(
        Func<SheetId, bool> currentPrintGridlines,
        bool printHeadings)
    {
        ArgumentNullException.ThrowIfNull(currentPrintGridlines);
        return PlanForTargets(
            PageLayoutRibbonActionPlanner.PrintHeadingsCommandLabel,
            sheetId => PageLayoutRibbonCommandPlanner.BuildPrintHeadingsCommand(
                sheetId,
                currentPrintGridlines(sheetId),
                printHeadings),
            PageLayoutStatusPlanner.PrintOptions);
    }

    private PageLayoutCommandExecutionPlan PlanForTargets(
        string commandLabel,
        Func<SheetId, IWorkbookCommand> commandFactory,
        PageLayoutCommandStatusPlan? status = null,
        string? successStatusText = null,
        string? failureStatusText = null)
    {
        var commands = _targetSheetIds.Select(commandFactory).ToArray();
        var command = commands.Length == 1
            ? commands[0]
            : new CompositeWorkbookCommand(commandLabel, commands);
        return new PageLayoutCommandExecutionPlan(
            command,
            commandLabel,
            status,
            successStatusText,
            failureStatusText);
    }
}
