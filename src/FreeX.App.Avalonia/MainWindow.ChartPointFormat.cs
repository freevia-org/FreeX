using Avalonia.Automation;
using Avalonia.Controls;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private async Task ShowChartPointFormatDialogAsync(ChartModel chart, int series, int point)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;

        var theme = _session.Workbook.Theme;
        var current = ChartPointFormatPlanner.Read(chart, series, point, theme);
        var fill = CreateChartColorEditor(UiText.Get("ChartPointFormat_Fill"), "ChartPointFill", current.FillColor);
        var markerFill = CreateChartColorEditor(UiText.Get("ChartPointFormat_MarkerFill"), "ChartPointMarkerFill", current.MarkerFillColor);
        var border = CreateChartColorEditor(UiText.Get("ChartPointFormat_MarkerBorder"), "ChartPointMarkerBorder", current.MarkerBorderColor);
        var width = CreateChartTextBox(FormatNullableDouble(current.MarkerBorderThickness), 260);
        var size = CreateChartTextBox(FormatNullableDouble(current.MarkerSize), 260);
        var fillTransparency = CreateChartTextBox(FormatNullableDouble(current.FillTransparency), 260);
        var pointBorder = CreateChartColorEditor(UiText.Get("ChartFormatPane_SeriesLineColor"), "ChartPointBorder", current.BorderColor);
        var pointWidth = CreateChartTextBox(FormatNullableDouble(current.BorderThickness), 260);
        var pointTransparency = CreateChartTextBox(FormatNullableDouble(current.BorderTransparency), 260);
        var noBorder = CreateChartCheckBox(UiText.Get("MainWindow_Header_NoBorder"), current.NoBorder);
        AutomationProperties.SetAutomationId(pointWidth, "ChartPointBorderWidth");
        AutomationProperties.SetAutomationId(pointTransparency, "ChartPointBorderTransparency");
        AutomationProperties.SetAutomationId(noBorder, "ChartPointNoBorder");
        var markerFillTransparency = CreateChartTextBox(FormatNullableDouble(current.MarkerFillTransparency), 260);
        var markerBorderTransparency = CreateChartTextBox(FormatNullableDouble(current.MarkerBorderTransparency), 260);
        AutomationProperties.SetAutomationId(fillTransparency, "ChartPointFillTransparency");
        AutomationProperties.SetAutomationId(markerFillTransparency, "ChartPointMarkerFillTransparency");
        AutomationProperties.SetAutomationId(markerBorderTransparency, "ChartPointMarkerBorderTransparency");
        AutomationProperties.SetAutomationId(width, "ChartPointMarkerBorderWidth");
        AutomationProperties.SetAutomationId(size, "ChartPointMarkerSize");
        var inherit = UiText.Get("Common_NoneParenthetical");
        var styles = new object[] { inherit }.Concat(Enum.GetValues<ChartMarkerStyle>().Cast<object>()).ToArray();
        var style = CreateChartComboBox(260, styles);
        AutomationProperties.SetAutomationId(style, "ChartPointMarkerStyle");
        style.SelectedItem = current.MarkerStyle is { } selected ? selected : inherit;

        TextBlock Label(string key) => new() { Text = UiText.Get(key), FontSize = 12 };
        var markerGroup = CreateChartDialogGroupBox(UiText.Get("ChartSeriesFormat_MarkerLabel"), new StackPanel
        {
            Children =
            {
                Label("ChartSeriesFormat_MarkerLabel"), style,
                Label("ChartSeriesFormat_MarkerSizeLabel"), size,
                Label("ChartPointFormat_MarkerFill"), markerFill.Row,
                Label("ChartFormatPane_SeriesFillTransparency"), markerFillTransparency,
                Label("ChartPointFormat_MarkerBorder"), border.Row,
                Label("ChartFormatPane_SeriesLineTransparency"), markerBorderTransparency,
                Label("ChartSeriesFormat_LineWidthLabel"), width,
            },
        });
        var supportsMarkers = ChartRenderPolicyPlanner.SupportsSeriesMarkers(chart, series);
        markerGroup.IsVisible = supportsMarkers;
        var fillLabel = Label("ChartPointFormat_Fill");
        var fillTransparencyLabel = Label("ChartFormatPane_SeriesFillTransparency");
        fillLabel.IsVisible = fill.Row.IsVisible = fillTransparencyLabel.IsVisible = fillTransparency.IsVisible = !supportsMarkers;
        var pointBorderGroup = CreateChartDialogGroupBox(UiText.Get("ChartFormatPane_SeriesLineColor"), new StackPanel
        {
            Children =
            {
                noBorder, pointBorder.Row, Label("ChartSeriesFormat_LineWidthLabel"), pointWidth,
                Label("ChartFormatPane_SeriesLineTransparency"), pointTransparency,
            },
        });
        pointBorderGroup.IsVisible = !supportsMarkers;
        var body = ApplyWpfChartFieldMetrics(new StackPanel
        {
            Children =
            {
                fillLabel, fill.Row, fillTransparencyLabel, fillTransparency,
                pointBorderGroup, markerGroup,
            },
        });
        var dialog = NewChartDialog(UiText.Get("ChartPointFormat_Title"), "ChartPointFormatDialog", supportsMarkers ? markerFill.Box : fill.Box);
        var (ok, cancel, buttons) = CreateChartDialogButtons("ChartPointFormat");
        ok.Click += (_, _) => RunGuarded(async () =>
        {
            foreach (var editor in supportsMarkers ? new[] { markerFill, border } : new[] { fill, pointBorder })
            {
                if (!ColorInputParser.TryParseOptionalHexColor(editor.Text, out _))
                {
                    await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, UiText.Get("ChartDialog_InvalidOptionalColorMessage"), dialog.Title ?? "");
                    AvaloniaCompactDialogChrome.FocusAndSelect(editor.Box);
                    return;
                }
            }
            if (!ChartDialogValueParser.TryParseNullableDouble(width.Text ?? "", out var thickness) || thickness is < 0)
            {
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, UiText.Get("ChartPointFormat_InvalidBorderWidth"), dialog.Title ?? "");
                AvaloniaCompactDialogChrome.FocusAndSelect(width);
                return;
            }
            if (!ChartDialogValueParser.TryParseNullableDouble(pointWidth.Text ?? "", out var pointThickness) || pointThickness is < 0)
            {
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, UiText.Get("ChartPointFormat_InvalidBorderWidth"), dialog.Title ?? "");
                AvaloniaCompactDialogChrome.FocusAndSelect(pointWidth);
                return;
            }
            if (!ChartDialogValueParser.TryParseNullablePositiveDouble(size.Text ?? "", out var markerSize))
            {
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, UiText.Get("ChartSeriesFormat_InvalidMarkerSizeMessage"), dialog.Title ?? "");
                AvaloniaCompactDialogChrome.FocusAndSelect(size);
                return;
            }
            double? ParseTransparency(TextBox box, out bool valid)
            {
                valid = ChartDialogValueParser.TryParseNullableDouble(box.Text ?? "", out var value) &&
                    ChartPointFormatPlanner.IsValidTransparency(value);
                return value;
            }
            var fillPercent = ParseTransparency(fillTransparency, out var fillValid);
            var markerFillPercent = ParseTransparency(markerFillTransparency, out var markerFillValid);
            var markerBorderPercent = ParseTransparency(markerBorderTransparency, out var markerBorderValid);
            var pointPercent = ParseTransparency(pointTransparency, out var pointValid);
            if (!fillValid || !markerFillValid || !markerBorderValid || !pointValid)
            {
                var target = !fillValid ? fillTransparency : !markerFillValid ? markerFillTransparency : !markerBorderValid ? markerBorderTransparency : pointTransparency;
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, UiText.Get("ChartPointFormat_InvalidTransparency"), dialog.Title ?? "");
                AvaloniaCompactDialogChrome.FocusAndSelect(target);
                return;
            }
            var input = new ChartPointFormatInput(fill.Color, markerFill.Color, border.Color, thickness,
                style.SelectedItem is ChartMarkerStyle markerStyle ? markerStyle : null, markerSize,
                fillPercent, markerFillPercent, markerBorderPercent,
                pointBorder.Color, pointThickness, pointPercent, noBorder.IsChecked == true);
            dialog.Close(input);
        });
        cancel.Click += (_, _) => dialog.Close();
        HostChartDialogContent(dialog, 380, body, buttons);
        var result = await dialog.ShowDialog<ChartPointFormatInput?>(this);
        if (result is null || !IsCurrentChartTarget(chart))
            return;
        var outcome = _session.ExecuteReviewCommand(ChartPointFormatPlanner.Plan(_session.ActiveSheet.Id, chart, series, point, theme, result));
        RefreshShell(outcome.Success ? UiText.Get("ChartPointFormat_Title") : outcome.ErrorMessage ?? UiText.Get("ChartPointFormat_Title"));
    }
}
