using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Automation;
using System.Windows.Controls;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Services;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public partial class MainWindow
{
    private void AddChartComboContextMenuItem(ContextMenu menu)
    {
        var item = new MenuItem { Header = UiText.Get("ChartCombo_Title") + "…" };
        AutomationProperties.SetName(item, UiText.Get("ChartCombo_Title"));
        AutomationProperties.SetAutomationId(item, "WorksheetContextMenu_ChartCombo");
        item.Click += (_, _) => ShowChartComboDialog();

        for (var index = 0; index < menu.Items.Count; index++)
        {
            if (menu.Items[index] is MenuItem existing &&
                AutomationProperties.GetAutomationId(existing) == "WorksheetContextMenu_ChangeChartType")
            {
                menu.Items.Insert(index + 1, item);
                return;
            }
        }

        menu.Items.Add(item);
    }

    private void ShowChartComboDialog()
    {
        var command = ChartWorkflowCommandCatalog.ComboChart;
        if (!TryGetActiveNormalChart(command, out var chart))
            return;

        if (!ChartWorkflowCommandCatalog.CanOpenDialog(chart, command))
        {
            ShowUnsupportedChartWorkflow(command);
            return;
        }

        var readCell = ViewportService.CreateChartDataCellReader(_workbook, chart);
        ChartLayoutRequestBuilder.ChartCellValueAccessor accessor =
            (uint row, uint col, out ScalarValue? raw, out double value, out string display) =>
            {
                (raw, display) = readCell(row, col);
                value = raw is NumberValue number ? number.Value : 0;
                return raw is not BlankValue;
            };
        var names = ChartLayoutRequestBuilder.TryResolveData(chart, accessor)?.Series
            .ToDictionary(series => series.SeriesIndex, series => series.Name) ?? new Dictionary<int, string?>();
        var overrides = ChartSeriesNameResolver.Create(_workbook, chart);
        var dialog = new ChartComboDialog(ChartComboPlanner.Read(chart), index => overrides?.Invoke(index) ?? names.GetValueOrDefault(index))
        {
            Owner = this
        };
        if (dialog.ShowDialog() != true)
            return;

        ApplyChartLayoutDialogResult(ChartWorkflowCaption(command), chart, ChartComboPlanner.Plan(dialog.Result, chart));
    }
}
