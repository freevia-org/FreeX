using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>
/// The remaining Chart Format contextual-tab "quick" buttons that step a single value per click (no dialog):
/// the Text group's chart-title / axis-title / legend / data-label color and font-size buttons, and the
/// Shape Styles group's Series Dash, Series Marker (opens the full series dialog) and Marker Size, plus the
/// Chart Design Type group's Combo Chart and Combo Chart Series quick mutations. Each resolves the selected chart, computes the next
/// value through the shared <see cref="ChartQuickCommandPlanner"/>, and applies it through the shared
/// <see cref="SetChartLayoutCommand"/> via <see cref="ApplyChartLayout"/>.
/// </summary>
public sealed partial class MainWindow
{
    // ---- Chart Design ▸ Type: Combo Chart (WPF's immediate toggle) -------------------------------

    private void CycleChartCombo()
    {
        ExecuteChartQuickCommand(
            ChartQuickCommandCatalog.ComboToggle,
            ChartWorkflowUnsupportedStatus(ChartWorkflowCommandCatalog.ComboChart));
    }

    // ---- Chart Design ▸ Type: Combo Chart Series (quick toggle) ---------------------------------------

    private void CycleChartComboSeries()
    {
        ExecuteChartQuickCommand(
            ChartQuickCommandCatalog.ComboSeries,
            ChartWorkflowUnsupportedStatus(ChartWorkflowCommandCatalog.ComboChart));
    }

    // ---- Chart Format ▸ Text group: title / axis-title / legend / data-label color & size -------------

    private void CycleChartSecondaryAxisSeries()
    {
        ExecuteChartQuickCommand(
            ChartQuickCommandCatalog.SecondaryAxisSeries,
            UiText.Get("MainWindowMessage_ChartSecondaryAxisUnsupported"));
    }

    private void CycleChartTitleColor()
    {
        ExecuteChartQuickCommand(ChartQuickCommandCatalog.ChartTitleColor);
    }

    private void CycleChartTitleSize()
    {
        ExecuteChartQuickCommand(ChartQuickCommandCatalog.ChartTitleFontSize);
    }

    private void CycleChartAxisTitleColor()
    {
        ExecuteChartQuickCommand(ChartQuickCommandCatalog.AxisTitleColor);
    }

    private void CycleChartAxisTitleSize()
    {
        ExecuteChartQuickCommand(ChartQuickCommandCatalog.AxisTitleFontSize);
    }

    private void CycleChartLegendFontSize()
    {
        ExecuteChartQuickCommand(ChartQuickCommandCatalog.LegendFontSize);
    }

    private void CycleChartDataLabelText()
    {
        ExecuteChartQuickCommand(ChartQuickCommandCatalog.DataLabelTextColor);
    }

    private void CycleChartDataLabelFill()
    {
        ExecuteChartQuickCommand(ChartQuickCommandCatalog.DataLabelFill);
    }

    private void CycleChartDataLabelBorder()
    {
        ExecuteChartQuickCommand(ChartQuickCommandCatalog.DataLabelBorder);
    }

    // ---- Chart Format ▸ Shape Styles group: Series Dash / Marker / Marker Size ------------------------

    private void CycleChartSeriesDash()
    {
        ExecuteChartQuickCommand(
            ChartQuickCommandCatalog.SeriesDash,
            ChartWorkflowUnsupportedStatus(ChartWorkflowCommandCatalog.FormatDataSeries));
    }

    private void CycleChartSeriesWidth() =>
        ExecuteChartQuickCommand(
            ChartQuickCommandCatalog.SeriesWidth,
            ChartWorkflowUnsupportedStatus(ChartWorkflowCommandCatalog.FormatDataSeries));

    private void CycleChartMarkerSize()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var command = ChartQuickCommandCatalog.SeriesMarkerSize;
        var commandLabel = UiText.Get(command.TitleResourceKey);
        if (!TryGetSelectedChart(commandLabel, out var chart))
            return;

        if (!ChartWorkflowCommandCatalog.CanOpenDialog(chart, ChartWorkflowCommandCatalog.FormatDataSeries))
        {
            RefreshUnsupportedChartWorkflow(ChartWorkflowCommandCatalog.FormatDataSeries);
            return;
        }

        ExecuteChartQuickCommand(command);
    }

    private void ExecuteChartQuickCommand(
        ChartQuickCommandDescriptor command,
        string? unsupportedMessage = null)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;

        var commandLabel = UiText.Get(command.TitleResourceKey);

        ChartLayoutCommandPlan PlanCommand()
        {
            var selectedChartId = _selectedDrawingObjectKind == SelectionPaneObjectKind.Chart
                ? _selectedDrawingObjectId
                : null;
            if (command.Command == ChartQuickCommand.LegendFontSize &&
                _session.ActiveSheet.Charts.FirstOrDefault(chart => chart.Id == selectedChartId) is { } legendChart &&
                GetSelectedChartElement(legendChart) is { Kind: ChartElementKind.LegendEntry, SeriesIndex: >= 0 } entry)
            {
                return ChartCommandWorkflowPlanner.PlanLayoutCommand(
                    _session.ActiveSheet.Id, _session.ActiveSheet, selectedChartId,
                    ChartWorkflowTargetPolicy.SelectedOrFirst,
                    chart => ChartFormatPanePlanner.PlanLegendEntryQuickFontSize(chart, entry)!);
            }
            if (command.Command is ChartQuickCommand.AxisTitleColor or ChartQuickCommand.AxisTitleFontSize &&
                _session.ActiveSheet.Charts.FirstOrDefault(chart => chart.Id == selectedChartId) is { } axisChart &&
                GetSelectedChartElement(axisChart) is { Kind: ChartElementKind.CategoryAxisTitle or
                    ChartElementKind.ValueAxisTitle or ChartElementKind.SecondaryAxisTitle } axisTitle)
            {
                var horizontal = ChartElementCommandPlanner.IsHorizontalAxis(axisChart, axisTitle.Kind);
                var secondary = axisTitle.Kind == ChartElementKind.SecondaryAxisTitle;
                return ChartCommandWorkflowPlanner.PlanLayoutCommand(
                    _session.ActiveSheet.Id, _session.ActiveSheet, selectedChartId,
                    ChartWorkflowTargetPolicy.SelectedOrFirst,
                    chart => ChartQuickCommandPlanner.PlanAxisTitleQuick(chart, command.Command, horizontal, secondary, _session.Workbook.Theme));
            }
            if (ChartQuickCommandPlanner.IsSeriesDataLabelCommand(command.Command) &&
                _session.ActiveSheet.Charts.FirstOrDefault(chart => chart.Id == selectedChartId) is { } labelChart &&
                GetSelectedChartElement(labelChart) is { Kind: ChartElementKind.DataLabels, SeriesIndex: >= 0 } labels &&
                ChartQuickCommandPlanner.IsSeriesIndexInRange(labelChart, labels.SeriesIndex))
            {
                if (labels.PointIndex >= 0)
                    return ChartCommandWorkflowPlanner.PlanDataLabelForPoint(
                        _session.ActiveSheet.Id, _session.ActiveSheet, selectedChartId,
                        ChartWorkflowTargetPolicy.SelectedOrFirst, command.Command, labels.SeriesIndex,
                        labels.PointIndex, _session.Workbook.Theme);
                return ChartCommandWorkflowPlanner.PlanDataLabelsForSeries(
                    _session.ActiveSheet.Id, _session.ActiveSheet, selectedChartId,
                    ChartWorkflowTargetPolicy.SelectedOrFirst, command.Command, labels.SeriesIndex, _session.Workbook.Theme);
            }
            if (ChartQuickCommandPlanner.IsSeriesDataLabelCommand(command.Command) &&
                _session.ActiveSheet.Charts.FirstOrDefault(chart => chart.Id == selectedChartId) is { } seriesChart &&
                GetSelectedChartElement(seriesChart) is { Kind: ChartElementKind.Series, SeriesIndex: >= 0 } selectedSeries &&
                ChartQuickCommandPlanner.IsSeriesIndexInRange(seriesChart, selectedSeries.SeriesIndex))
            {
                return ChartCommandWorkflowPlanner.PlanDataLabelsForSeries(
                    _session.ActiveSheet.Id, _session.ActiveSheet, selectedChartId,
                    ChartWorkflowTargetPolicy.SelectedOrFirst, command.Command, selectedSeries.SeriesIndex,
                    _session.Workbook.Theme);
            }
            if (ChartQuickCommandPlanner.IsSeriesDataLabelCommand(command.Command) &&
                _session.ActiveSheet.Charts.FirstOrDefault(chart => chart.Id == selectedChartId) is { } dataPointChart &&
                GetSelectedChartElement(dataPointChart) is { Kind: ChartElementKind.DataPoint, PointIndex: >= 0 } dataPoint &&
                ChartQuickCommandPlanner.IsSeriesIndexInRange(dataPointChart, dataPoint.SeriesIndex) &&
                dataPoint.PointIndex < ChartTypeSupport.GetDataPointCount(dataPointChart))
            {
                return ChartCommandWorkflowPlanner.PlanDataLabelForPoint(
                    _session.ActiveSheet.Id, _session.ActiveSheet, selectedChartId,
                    ChartWorkflowTargetPolicy.SelectedOrFirst, command.Command, dataPoint.SeriesIndex,
                    dataPoint.PointIndex, _session.Workbook.Theme);
            }
            if (command.Command == ChartQuickCommand.PointDataLabel &&
                _session.ActiveSheet.Charts.FirstOrDefault(chart => chart.Id == selectedChartId) is { } pointChart &&
                GetSelectedChartElement(pointChart) is { Kind: ChartElementKind.DataPoint, PointIndex: >= 0 } point &&
                ChartQuickCommandPlanner.IsSeriesIndexInRange(pointChart, point.SeriesIndex) &&
                point.PointIndex < ChartTypeSupport.GetDataPointCount(pointChart))
            {
                return ChartCommandWorkflowPlanner.PlanQuickCommand(
                    _session.ActiveSheet.Id, _session.ActiveSheet, selectedChartId,
                    ChartWorkflowTargetPolicy.SelectedOrFirst, command, point.SeriesIndex, point.PointIndex);
            }
            if (command.Command == ChartQuickCommand.SecondaryAxisSeries &&
                _session.ActiveSheet.Charts.FirstOrDefault(chart => chart.Id == selectedChartId) is { } selectedChart &&
                GetSelectedChartElement(selectedChart) is { Kind: ChartElementKind.Series or ChartElementKind.DataPoint } selected &&
                ChartQuickCommandPlanner.IsSeriesIndexInRange(selectedChart, selected.SeriesIndex))
            {
                return ChartCommandWorkflowPlanner.PlanSecondaryAxisForSeries(
                    _session.ActiveSheet.Id, _session.ActiveSheet, selectedChartId,
                    ChartWorkflowTargetPolicy.SelectedOrFirst, selected.SeriesIndex);
            }
            if (command.Command == ChartQuickCommand.ComboSeries &&
                _session.ActiveSheet.Charts.FirstOrDefault(chart => chart.Id == selectedChartId) is { } comboChart &&
                GetSelectedChartElement(comboChart) is { Kind: ChartElementKind.Series or ChartElementKind.DataPoint, SeriesIndex: >= 0 } combo &&
                ChartQuickCommandPlanner.IsSeriesIndexInRange(comboChart, combo.SeriesIndex))
            {
                return ChartCommandWorkflowPlanner.PlanComboSeriesForSeries(
                    _session.ActiveSheet.Id, _session.ActiveSheet, selectedChartId,
                    ChartWorkflowTargetPolicy.SelectedOrFirst, combo.SeriesIndex);
            }
            var plan = ChartCommandWorkflowPlanner.PlanQuickCommand(
                _session.ActiveSheet.Id, _session.ActiveSheet, selectedChartId,
                ChartWorkflowTargetPolicy.SelectedOrFirst, command);
            if (plan.Chart is not { } chart ||
                command.Command is not (ChartQuickCommand.SeriesWidth or ChartQuickCommand.SeriesDash or ChartQuickCommand.SeriesMarkerSize) ||
                GetSelectedChartElement(chart) is not { Kind: ChartElementKind.Series or ChartElementKind.DataPoint, SeriesIndex: > 0 } element ||
                !ChartQuickCommandPlanner.IsSeriesIndexInRange(chart, element.SeriesIndex))
                return plan;

            return ChartCommandWorkflowPlanner.PlanQuickCommand(
                _session.ActiveSheet.Id, _session.ActiveSheet, selectedChartId,
                ChartWorkflowTargetPolicy.SelectedOrFirst, command, element.SeriesIndex);
        }

        var initialPlan = PlanCommand();
        if (!initialPlan.CanExecute)
        {
            RefreshShell(initialPlan.Issue == ChartLayoutCommandIssue.MissingChart
                ? UiText.Format(ChartWorkflowCommandCatalog.SelectChartBeforeUsingStatusResourceKey, commandLabel)
                : unsupportedMessage ?? ChartQuickUnsupportedStatus(command));
            return;
        }

        var result = _session.ExecuteRepeatableCommandPreservingSelection(() =>
            PlanCommand().Command as IWorkbookCommand ?? new FailedWorkbookCommand(
                unsupportedMessage ?? ChartQuickUnsupportedStatus(command)));
        RefreshShell(ChartWorkflowCommandCatalog
            .DescribeCommandResult(result.Success, commandLabel, result.ErrorMessage)
            .Resolve(UiText.Get, UiText.Format));
    }

    private static string ChartQuickUnsupportedStatus(ChartQuickCommandDescriptor command) =>
        command.UnsupportedStatusResourceKey is { } resourceKey
            ? UiText.Get(resourceKey)
            : UiText.Format(ChartWorkflowCommandCatalog.CommandNotYetAvailableStatusResourceKey, UiText.Get(command.TitleResourceKey));
}
