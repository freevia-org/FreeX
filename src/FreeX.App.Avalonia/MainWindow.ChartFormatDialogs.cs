using System.Globalization;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>
/// The remaining chart-edit dialogs for the cross-platform shell: Data Labels, Format Axis (X/Y), Format
/// Series, and Trendline. Each opens a small modal that collects input, then hands it to the matching
/// portable planner (<see cref="ChartDataLabelsPlanner"/>, <see cref="ChartAxisPlanner"/>,
/// <see cref="ChartSeriesFormatPlanner"/>, <see cref="ChartTrendlinePlanner"/>) which validates the input
/// and projects it onto a <see cref="ChartLayoutOptions"/> applied through the shared
/// <see cref="SetChartLayoutCommand"/> via <see cref="ApplyChartLayout"/>. The dialogs re-resolve the
/// selected chart after closing (the selection may have changed while the dialog was open). The WPF host's
/// <c>ChartDataLabelsDialog</c> / <c>ChartAxisFormatDialog</c> / <c>ChartSeriesFormatDialog</c> /
/// <c>ChartTrendlineOptionsDialog</c> are the behavior reference.
/// </summary>
public sealed partial class MainWindow
{
    // Ribbon adornment dialogs follow the selected series when the chart has an
    // element selection. Selecting the chart itself retains chart-wide editing.
    private int? SelectedChartAdornmentSeries()
    {
        if (_selectedDrawingObjectKind != SelectionPaneObjectKind.Chart ||
            ChartWorkflowTargetPlanner.FindSelectedChart(_session.ActiveSheet, _selectedDrawingObjectId) is not { } chart ||
            GetSelectedChartElement(chart) is not { Kind: ChartElementKind.Series or ChartElementKind.DataPoint
                or ChartElementKind.DataLabels or ChartElementKind.Trendline or ChartElementKind.ErrorBars } element ||
            element.SeriesIndex < 0 || element.SeriesIndex >= ChartTypeSupport.GetDataSeriesCount(chart))
            return null;

        return element.SeriesIndex;
    }

    // ---- Data Labels (real, SetChartLayoutCommand via ChartDataLabelsPlanner) -------------------------

    private Task ShowChartDataLabelsDialog()
    {
        if (_selectedDrawingObjectKind == SelectionPaneObjectKind.Chart &&
            ChartWorkflowTargetPlanner.FindSelectedChart(_session.ActiveSheet, _selectedDrawingObjectId) is { } chart &&
            GetSelectedChartElement(chart) is { Kind: ChartElementKind.DataLabels, SeriesIndex: >= 0, PointIndex: >= 0 } label)
            return ShowChartDataLabelsDialogForPoint(label.SeriesIndex, label.PointIndex);
        return ShowChartDataLabelsDialogForSeries(SelectedChartAdornmentSeries());
    }

    private async Task ShowChartDataLabelsDialogForPoint(int seriesIndex, int pointIndex)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var command = ChartWorkflowCommandCatalog.FormatDataLabels;
        if (!TryGetSelectedChart(command, out var chart) || seriesIndex < 0 ||
            seriesIndex >= ChartTypeSupport.GetDataSeriesCount(chart) || pointIndex < 0 ||
            pointIndex >= ChartTypeSupport.GetDataPointCount(chart))
            return;
        var current = ChartPointDataLabelsPlanner.Read(chart, seriesIndex, pointIndex);
        var result = await ShowChartDataLabelsDialogAsync(current, seriesScoped: true);
        if (result is { } edited && IsCurrentChartTarget(chart))
            ApplyChartLayout(command, chart, ChartPointDataLabelsPlanner.Plan(chart, seriesIndex, pointIndex, edited));
    }

    private async Task ShowChartDataLabelsDialogForSeries(int? seriesIndex)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var command = ChartWorkflowCommandCatalog.FormatDataLabels;
        if (!TryGetSelectedChart(command, out var chart))
            return;
        if (seriesIndex is { } target && (target < 0 || target >= ChartTypeSupport.GetDataSeriesCount(chart)))
            return;

        var current = seriesIndex is { } index
            ? ChartSeriesDataLabelsPlanner.Read(chart, index)
            : ChartDataLabelsPlanner.Read(chart);
        var result = await ShowChartDataLabelsDialogAsync(current, seriesIndex is not null);
        if (result is not { } edited)
            return;

        if (!IsCurrentChartTarget(chart))
            return;

        ApplyChartLayout(command, chart, seriesIndex is { } selected
            ? ChartSeriesDataLabelsPlanner.Plan(chart, selected, edited)
            : ChartDataLabelsPlanner.Plan(edited));
    }

    private async Task<ChartDataLabelsInput?> ShowChartDataLabelsDialogAsync(ChartDataLabelsInput current, bool seriesScoped = false)
    {
        var state = ChartDataLabelsPlanner.Normalize(current);

        var positionChoices = ChartDataLabelsPlanner.GetPositionChoices();
        var positionCombo = CreateChartComboBox(260, positionChoices);
        positionCombo.DisplayMemberBinding = new global::Avalonia.Data.Binding(nameof(ChartDataLabelPositionChoice.DisplayName));
        ApplyDescriptorAutomation(positionCombo, ChartDataLabelsDialogFieldId.Position);
        positionCombo.SelectedItem =
            positionChoices.FirstOrDefault(c => c.Position == state.Position)
            ?? (positionChoices.Count > 0 ? positionChoices[0] : null);

        var separatorChoices = ChartDataLabelsPlanner.GetSeparatorChoices();
        var separatorCombo = CreateChartComboBox(260, separatorChoices);
        ApplyDescriptorAutomation(separatorCombo, ChartDataLabelsDialogFieldId.Separator);
        separatorCombo.SelectedItem = state.Separator ?? ChartDataLabelSeparator.Comma;

        var numberFormatChoices = ChartDataLabelsPlanner.GetNumberFormatChoices();
        var numberFormatCombo = CreateChartComboBox(260, numberFormatChoices);
        ApplyDescriptorAutomation(numberFormatCombo, ChartDataLabelsDialogFieldId.NumberFormat);
        numberFormatCombo.SelectedItem = state.NumberFormat ?? ChartDataLabelNumberFormat.General;
        var initialNumberFormat = numberFormatCombo.SelectedItem;
        var customNumberFormat = CreateChartTextBox(state.NumberFormatCode ?? "", 260);
        AutomationProperties.SetAutomationId(customNumberFormat, "ChartDataLabelsCustomNumberFormatBox");
        AutomationProperties.SetName(customNumberFormat, UiText.Get("ChartDataLabels_CustomNumberFormat"));
        numberFormatCombo.SelectionChanged += (_, _) => customNumberFormat.Text = "";
        var linkNumberFormat = new CheckBox
        {
            Content = UiText.Get("ChartDataLabels_LinkedNumberFormat"),
            IsChecked = state.NumberFormatSourceLinked == true,
        };
        AutomationProperties.SetAutomationId(linkNumberFormat, "ChartDataLabelsLinkedNumberFormatCheck");
        void UpdateNumberFormatEditors()
        {
            numberFormatCombo.IsEnabled = customNumberFormat.IsEnabled = linkNumberFormat.IsChecked != true;
        }
        linkNumberFormat.IsCheckedChanged += (_, _) => UpdateNumberFormatEditors();
        UpdateNumberFormatEditors();

        var showCheck = MakeDescriptorCheck(ChartDataLabelsDialogFieldId.ShowDataLabels, state.ShowDataLabels);
        var valueCheck = MakeDescriptorCheck(ChartDataLabelsDialogFieldId.Value, state.ShowValue);
        var legendKeyCheck = MakeDescriptorCheck(ChartDataLabelsDialogFieldId.LegendKey, state.ShowLegendKey);
        var categoryCheck = MakeDescriptorCheck(ChartDataLabelsDialogFieldId.CategoryName, state.ShowCategoryName);
        var seriesCheck = MakeDescriptorCheck(ChartDataLabelsDialogFieldId.SeriesName, state.ShowSeriesName);
        var percentCheck = MakeDescriptorCheck(ChartDataLabelsDialogFieldId.Percentage, state.ShowPercentage);
        var calloutsCheck = MakeDescriptorCheck(ChartDataLabelsDialogFieldId.Callouts, state.ShowCallouts ?? false);

        var fillEditor = MakeColorEditor(ChartDataLabelsDialogFieldId.FillColor, state.FillColor);
        var borderEditor = MakeColorEditor(ChartDataLabelsDialogFieldId.BorderColor, state.BorderColor);
        var textEditor = MakeColorEditor(ChartDataLabelsDialogFieldId.TextColor, state.TextColor);

        var borderThicknessBox = MakeDescriptorNumberBox(
            ChartDataLabelsDialogFieldId.BorderThickness,
            (state.BorderThickness ?? 0).ToString(CultureInfo.InvariantCulture));
        var fontSizeBox = MakeDescriptorNumberBox(
            ChartDataLabelsDialogFieldId.FontSize,
            (state.FontSize ?? 11).ToString(CultureInfo.InvariantCulture));
        var angleBox = MakeDescriptorNumberBox(
            ChartDataLabelsDialogFieldId.TextAngle,
            (state.Angle ?? 0).ToString(CultureInfo.InvariantCulture));
        var angleLabel = MakeDescriptorLabel(ChartDataLabelsDialogFieldId.TextAngle);
        calloutsCheck.IsVisible = angleLabel.IsVisible = angleBox.IsVisible = !seriesScoped;

        var dialog = NewChartDialog(UiText.Get("ChartDataLabels_Title"), "ChartDataLabelsDialog", showCheck);

        var (okButton, cancelButton, buttonRow) = CreateChartDialogButtons("ChartDataLabels");
        okButton.Click += (_, _) => RunGuarded(async () =>
        {
            var position = positionCombo.SelectedItem is ChartDataLabelPositionChoice picked
                ? picked.Position
                : ChartDataLabelPosition.BestFit;
            var separator = separatorCombo.SelectedItem is ChartDataLabelSeparator selectedSeparator
                ? selectedSeparator
                : ChartDataLabelSeparator.Comma;
            var numberFormat = numberFormatCombo.SelectedItem is ChartDataLabelNumberFormat selectedNumberFormat
                ? selectedNumberFormat
                : ChartDataLabelNumberFormat.General;

            if (!ChartDataLabelsPlanner.TryParseDialogInput(
                    showCheck.IsChecked == true,
                    position,
                    valueCheck.IsChecked == true,
                    legendKeyCheck.IsChecked == true,
                    categoryCheck.IsChecked == true,
                    seriesCheck.IsChecked == true,
                    percentCheck.IsChecked == true,
                    separator,
                    numberFormat,
                    calloutsCheck.IsChecked == true,
                    fillEditor.Text,
                    borderEditor.Text,
                    textEditor.Text,
                    borderThicknessBox.Text,
                    fontSizeBox.Text,
                    angleBox.Text,
                    out var input,
                    out var issue))
            {
                var presentation = ChartValidationPresentationPlanner.Describe(issue);
                var target = presentation.FocusTarget switch
                {
                    ChartDataLabelsDialogFieldId.BorderColor => borderEditor.Box,
                    ChartDataLabelsDialogFieldId.TextColor => textEditor.Box,
                    ChartDataLabelsDialogFieldId.BorderThickness => borderThicknessBox,
                    ChartDataLabelsDialogFieldId.FontSize => fontSizeBox,
                    ChartDataLabelsDialogFieldId.TextAngle => angleBox,
                    _ => fillEditor.Box,
                };
                var message = presentation.Message.Resolve(UiText.Get, UiText.Format);
                RefreshShell(message);
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, message, dialog.Title ?? string.Empty);
                AvaloniaCompactDialogChrome.FocusAndSelect(target);
                return;
            }

            var customCode = string.IsNullOrWhiteSpace(customNumberFormat.Text) ? null : customNumberFormat.Text.Trim();
            var linked = linkNumberFormat.IsChecked == true;
            if (linked != (state.NumberFormatSourceLinked == true))
                input = input with { FormatEdit = new ChartDataLabelFormatEdit(linked ? null : customCode, linked) };
            else if (!linked && (customCode != state.NumberFormatCode ||
                (!Equals(initialNumberFormat, numberFormatCombo.SelectedItem) && state.NumberFormatCode is not null)))
                input = input with { FormatEdit = new ChartDataLabelFormatEdit(customCode) };
            dialog.Close((ChartDataLabelsInput?)input);
        });
        cancelButton.Click += (_, _) => dialog.Close((ChartDataLabelsInput?)null);

        var labelOptionPanel = ApplyWpfChartFieldMetrics(new StackPanel
        {
            Children =
            {
                showCheck,
                MakeDescriptorLabel(ChartDataLabelsDialogFieldId.Position),
                positionCombo,
                valueCheck,
                legendKeyCheck,
                categoryCheck,
                seriesCheck,
                percentCheck,
                MakeDescriptorLabel(ChartDataLabelsDialogFieldId.Separator),
                separatorCombo,
                MakeDescriptorLabel(ChartDataLabelsDialogFieldId.NumberFormat),
                numberFormatCombo,
                linkNumberFormat,
                new TextBlock { Text = UiText.Get("ChartDataLabels_CustomNumberFormat"), FontSize = 12 },
                customNumberFormat,
                calloutsCheck,
            },
        });

        // WPF labels every color editor: a picker button beside a hex text box.
        var stylePanel = ApplyWpfChartFieldMetrics(new StackPanel
        {
            Children =
            {
                MakeDescriptorLabel(ChartDataLabelsDialogFieldId.FillColor),
                fillEditor.Row,
                MakeDescriptorLabel(ChartDataLabelsDialogFieldId.BorderColor),
                borderEditor.Row,
                MakeDescriptorLabel(ChartDataLabelsDialogFieldId.TextColor),
                textEditor.Row,
                MakeDescriptorLabel(ChartDataLabelsDialogFieldId.BorderThickness),
                borderThicknessBox,
                MakeDescriptorLabel(ChartDataLabelsDialogFieldId.FontSize),
                fontSizeBox,
                angleLabel,
                angleBox,
            },
        });

        var body = new StackPanel
        {
            Children =
            {
                MakeDescriptorGroup(ChartDataLabelsPlanner.GetLabelOptionsSection(), labelOptionPanel),
                MakeDescriptorGroup(ChartDataLabelsPlanner.GetStyleSection(), stylePanel),
            },
        };

        // WPF ChartDataLabelsDialog is 420x560 as a minimum: DialogSizing grows the window to its content
        // (803px tall at 100%), so both groups show; the body only scrolls past 92% of the work area.
        HostChartDialogContent(dialog, 420, body, buttonRow, scrollWpfHeight: 560);

        return await dialog.ShowDialog<ChartDataLabelsInput?>(this);

        static ChartDataLabelsDialogFieldDescriptor Field(ChartDataLabelsDialogFieldId fieldId) =>
            ChartDataLabelsPlanner.GetDialogField(fieldId);

        static string FieldLabel(ChartDataLabelsDialogFieldId fieldId) =>
            StripDisplayMnemonic(UiText.Get(Field(fieldId).LabelResourceKey));

        static void ApplyDescriptorAutomation(Control control, ChartDataLabelsDialogFieldId fieldId)
        {
            var descriptor = Field(fieldId);
            AutomationProperties.SetName(control, FieldLabel(fieldId));
            AutomationProperties.SetAutomationId(control, descriptor.AutomationId);
            if (descriptor.HelpResourceKey is { } helpKey)
                AutomationProperties.SetHelpText(control, UiText.Get(helpKey));
        }

        static CheckBox MakeDescriptorCheck(ChartDataLabelsDialogFieldId fieldId, bool isChecked)
        {
            var checkBox = CreateChartCheckBox(FieldLabel(fieldId), isChecked);
            ApplyDescriptorAutomation(checkBox, fieldId);
            return checkBox;
        }

        static TextBlock MakeDescriptorLabel(ChartDataLabelsDialogFieldId fieldId) =>
            new()
            {
                Text = FieldLabel(fieldId),
                FontSize = 12,
            };

        TextBox MakeDescriptorNumberBox(ChartDataLabelsDialogFieldId fieldId, string text)
        {
            var box = CreateChartTextBox(text, 260);
            ApplyDescriptorAutomation(box, fieldId);
            return box;
        }

        ChartColorEditor MakeColorEditor(ChartDataLabelsDialogFieldId fieldId, CellColor? color) =>
            CreateChartColorEditor(FieldLabel(fieldId), Field(fieldId).AutomationId, color);

        static GroupBox MakeDescriptorGroup(ChartDataLabelsDialogSectionDescriptor section, Control content) =>
            CreateChartDialogGroupBox(UiText.Get(section.HeaderResourceKey), content);
    }

    // ---- Format Axis (real, SetChartLayoutCommand via ChartAxisPlanner) -------------------------------

    private Task ShowChartXAxisFormatDialog() =>
        ShowChartAxisFormatDialog(useXAxis: true, UiText.Get("ChartAxisFormat_XAxisTitle"));

    private Task ShowChartYAxisFormatDialog() =>
        ShowChartAxisFormatDialog(useXAxis: false, UiText.Get("ChartAxisFormat_YAxisTitle"));

    private async Task ShowChartAxisFormatDialog(bool useXAxis, string commandLabel, bool useSecondaryAxis = false)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        if (!TryGetSelectedChart(commandLabel, out var chart))
            return;

        if (!ChartAxisPlanner.SupportsAxes(chart.Type))
        {
            RefreshShell(UiText.Get("ChartLoc_AxisNoAxesToFormat"));
            return;
        }

        if (useSecondaryAxis && !ChartTypeSupport.SupportsSecondaryAxis(chart.Type))
        {
            RefreshShell(UiText.Get("ChartLoc_AxisNoAxesToFormat"));
            return;
        }

        var current = ChartAxisPlanner.Read(chart, useXAxis, useSecondaryAxis);
        var supportsDisplayUnits = useSecondaryAxis || (useXAxis
            ? ChartTypeSupport.SupportsXAxisBounds(chart.Type)
            : ChartTypeSupport.SupportsYAxisBounds(chart.Type));
        var rawPosition = current.Position ?? new ChartAxisPositionSettings(null, null, null);
        var displayedPosition = useSecondaryAxis
            ? new ChartAxisPositionSettings(rawPosition.Crosses ?? chart.YAxisCrosses,
                rawPosition.CrossesAt ?? chart.YAxisCrossesAt, rawPosition.ReverseOrder ?? chart.YAxisReverseOrder)
            : rawPosition;
        var result = await ShowChartAxisFormatDialogAsync(current, commandLabel, supportsDisplayUnits, displayedPosition);
        if (result is not { } edited)
            return;

        var error = ChartAxisPlanner.Validate(edited);
        if (error is not null)
        {
            RefreshShell(error);
            return;
        }

        if (!IsCurrentChartTarget(chart))
            return;

        ApplyChartLayout(commandLabel, chart, ChartAxisPlanner.PlanEdit(current, edited));
    }

    private async Task<ChartAxisInput?> ShowChartAxisFormatDialogAsync(
        ChartAxisInput current, string commandLabel, bool supportsDisplayUnits, ChartAxisPositionSettings displayedPosition)
    {
        var state = ChartAxisPlanner.Normalize(current);
        const int ControlWidth = 300;

        var axisOptionsSection = ChartAxisPlanner.GetAxisOptionsSection();
        var gridlinesSection = ChartAxisPlanner.GetGridlinesSection();
        var tickMarksSection = ChartAxisPlanner.GetTickMarksSection();

        var minimumBox = MakeAxisDescriptorNumberBox(ChartAxisDialogFieldId.Minimum, FormatNullableDouble(state.Minimum));
        minimumBox.PlaceholderText = UiText.Get("ChartLoc_AutoPlaceholder");
        var maximumBox = MakeAxisDescriptorNumberBox(ChartAxisDialogFieldId.Maximum, FormatNullableDouble(state.Maximum));
        maximumBox.PlaceholderText = UiText.Get("ChartLoc_AutoPlaceholder");
        var majorUnitBox = MakeAxisDescriptorNumberBox(ChartAxisDialogFieldId.MajorUnit, FormatNullableDouble(state.MajorUnit));
        majorUnitBox.PlaceholderText = UiText.Get("ChartLoc_AutoPlaceholder");
        var minorUnitBox = MakeAxisDescriptorNumberBox(ChartAxisDialogFieldId.MinorUnit, FormatNullableDouble(state.MinorUnit));
        minorUnitBox.PlaceholderText = UiText.Get("ChartLoc_AutoPlaceholder");

        var logCheck = MakeAxisDescriptorCheck(ChartAxisDialogFieldId.LogScale, state.LogScale);

        var crossingChoices = ChartFormatPanePlanner.AxisCrossesChoices
            .Select(choice => new ChartFormatChoiceItem(choice.Id, UiText.Get(choice.LabelKey))).ToList();
        var crossingCombo = new ComboBox
        {
            ItemsSource = crossingChoices,
            SelectedItem = crossingChoices.FirstOrDefault(choice =>
                choice.Id == (displayedPosition.Crosses ?? ChartAxisCrosses.AutoZero).ToString()),
        };
        AutomationProperties.SetAutomationId(crossingCombo, "ChartAxisCrossesCombo");
        var crossingBox = new TextBox { Text = (displayedPosition.CrossesAt ?? 0).ToString("R", CultureInfo.InvariantCulture) };
        AutomationProperties.SetAutomationId(crossingBox, "ChartAxisCrossesAtBox");
        var crossingPanel = new StackPanel
        {
            Children = { new TextBlock { Text = UiText.Get("ChartFormatPane_AxisCrossesAt") }, crossingBox },
        };
        var reverseCheck = new CheckBox
        {
            Content = UiText.Get("ChartFormatPane_AxisReverseOrder"),
            IsChecked = displayedPosition.ReverseOrder == true,
        };
        AutomationProperties.SetAutomationId(reverseCheck, "ChartAxisReverseOrderCheck");
        void UpdateCrossingControls() =>
            crossingPanel.IsVisible = (crossingCombo.SelectedItem as ChartFormatChoiceItem)?.Id == nameof(ChartAxisCrosses.Custom);
        crossingCombo.SelectionChanged += (_, _) => UpdateCrossingControls();
        UpdateCrossingControls();

        var unitSettings = state.DisplayUnits ?? new ChartAxisDisplayUnitSettings(null, null, false);
        var unitChoices = ChartFormatPanePlanner.DisplayUnitChoices
            .Select(choice => new ChartFormatChoiceItem(choice.Id, UiText.Get(choice.LabelKey))).ToList();
        var displayUnitCombo = new ComboBox
        {
            ItemsSource = unitChoices,
            SelectedItem = unitChoices.FirstOrDefault(choice => choice.Id == ChartFormatPanePlanner.DisplayUnitId(unitSettings)),
        };
        AutomationProperties.SetAutomationId(displayUnitCombo, "ChartAxisDisplayUnitCombo");
        var customUnitBox = new TextBox
        {
            Text = (unitSettings.CustomUnit ?? 1000).ToString("R", CultureInfo.InvariantCulture),
        };
        AutomationProperties.SetAutomationId(customUnitBox, "ChartAxisCustomDisplayUnitBox");
        var showUnitLabel = new CheckBox
        {
            Content = UiText.Get("ChartFormatPane_ShowDisplayUnitLabel"),
            IsChecked = unitSettings.ShowLabel,
        };
        AutomationProperties.SetAutomationId(showUnitLabel, "ChartAxisShowDisplayUnitLabelCheck");
        var customUnitPanel = new StackPanel
        {
            Children = { new TextBlock { Text = UiText.Get("ChartFormatPane_CustomDisplayUnit") }, customUnitBox },
        };
        void UpdateUnitControls()
        {
            var id = (displayUnitCombo.SelectedItem as ChartFormatChoiceItem)?.Id;
            customUnitPanel.IsVisible = id == "Custom";
            showUnitLabel.IsEnabled = id is not (null or "Auto");
        }
        displayUnitCombo.SelectionChanged += (_, _) => UpdateUnitControls();
        UpdateUnitControls();


        var numberFormatChoices = ChartAxisPlanner.GetNumberFormatChoices();
        var numberFormatCombo = CreateChartComboBox(ControlWidth, numberFormatChoices);
        numberFormatCombo.DisplayMemberBinding = new global::Avalonia.Data.Binding(nameof(ChartAxisNumberFormatChoice.DisplayName));
        ApplyAxisDescriptorAutomation(numberFormatCombo, ChartAxisDialogFieldId.NumberFormat);
        numberFormatCombo.SelectedItem =
            numberFormatChoices.FirstOrDefault(c => c.NumberFormat == state.NumberFormat)
            ?? (numberFormatChoices.Count > 0 ? numberFormatChoices[0] : null);
        var initialNumberFormat = numberFormatCombo.SelectedItem;
        var customNumberFormat = CreateChartTextBox(state.NumberFormatCode ?? "", ControlWidth);
        AutomationProperties.SetAutomationId(customNumberFormat, "ChartAxisCustomNumberFormatBox");
        AutomationProperties.SetName(customNumberFormat, UiText.Get("ChartAxisFormat_CustomNumberFormat"));
        numberFormatCombo.SelectionChanged += (_, _) => customNumberFormat.Text = "";
        var linkNumberFormat = new CheckBox
        {
            Content = UiText.Get("ChartAxisFormat_LinkedNumberFormat"),
            IsChecked = state.NumberFormatSourceLinked == true,
        };
        AutomationProperties.SetAutomationId(linkNumberFormat, "ChartAxisLinkedNumberFormatCheck");
        void UpdateNumberFormatEditors()
        {
            numberFormatCombo.IsEnabled = customNumberFormat.IsEnabled = linkNumberFormat.IsChecked != true;
        }
        linkNumberFormat.IsCheckedChanged += (_, _) => UpdateNumberFormatEditors();
        UpdateNumberFormatEditors();

        var majorGridCheck = MakeAxisDescriptorCheck(ChartAxisDialogFieldId.MajorGridlines, state.ShowMajorGridlines);
        var minorGridCheck = MakeAxisDescriptorCheck(ChartAxisDialogFieldId.MinorGridlines, state.ShowMinorGridlines);
        var majorGridColorEditor = MakeAxisColorEditor(ChartAxisDialogFieldId.MajorGridlineColor, state.MajorGridlineColor);
        var minorGridColorEditor = MakeAxisColorEditor(ChartAxisDialogFieldId.MinorGridlineColor, state.MinorGridlineColor);
        var gridlineThicknessBox = MakeAxisDescriptorNumberBox(
            ChartAxisDialogFieldId.GridlineThickness,
            (state.GridlineThickness ?? 1).ToString(CultureInfo.InvariantCulture));

        var tickStyleChoices = ChartAxisPlanner.GetTickStyleChoices();
        var majorTickCombo = MakeAxisTickStyleCombo(ChartAxisDialogFieldId.MajorTickMarks);
        majorTickCombo.SelectedItem = state.MajorTickStyle ?? ChartAxisTickStyle.Outside;
        var minorTickCombo = MakeAxisTickStyleCombo(ChartAxisDialogFieldId.MinorTickMarks);
        minorTickCombo.SelectedItem = state.MinorTickStyle ?? ChartAxisTickStyle.None;

        var labelsCheck = MakeAxisDescriptorCheck(ChartAxisDialogFieldId.ShowLabels, state.ShowLabels ?? true);
        var labelColorEditor = MakeAxisColorEditor(ChartAxisDialogFieldId.LabelTextColor, state.LabelTextColor);
        var labelFontSizeBox = MakeAxisDescriptorNumberBox(
            ChartAxisDialogFieldId.LabelFontSize,
            (state.LabelFontSize ?? 11).ToString(CultureInfo.InvariantCulture));
        var labelAngleBox = MakeAxisDescriptorNumberBox(
            ChartAxisDialogFieldId.LabelAngle,
            (state.LabelAngle ?? 0).ToString(CultureInfo.InvariantCulture));
        var lineColorEditor = MakeAxisColorEditor(ChartAxisDialogFieldId.LineColor, state.LineColor);
        var lineThicknessBox = MakeAxisDescriptorNumberBox(
            ChartAxisDialogFieldId.LineThickness,
            (state.LineThickness ?? 1).ToString(CultureInfo.InvariantCulture));

        // WPF ChartAxisFormatDialog selects the minimum editor when the dialog is loaded. Keep the
        // equivalent Avalonia target explicit because this dialog's controls are nested in scrollable
        // group boxes and are not reliably discovered by generic first-control focus.
        var dialog = NewChartDialog(commandLabel, "ChartAxisFormatDialog", minimumBox);
        // WPF ChartAxisFormatDialog is a 430x660 outer window; Avalonia sizes are client sizes, so the
        // measured Windows frame comes off both (the axis groups scroll inside the height).
        dialog.Width = 430 - WpfNoResizeFrameWidth;
        ApplyWpfContentHeightSizing(dialog, 660);

        var (okButton, cancelButton, buttonRow) = CreateChartDialogButtons("ChartAxisFormat");
        okButton.Click += (_, _) => RunGuarded(async () =>
        {
            var numberFormat = numberFormatCombo.SelectedItem is ChartAxisNumberFormatChoice picked
                ? picked.NumberFormat
                : ChartDataLabelNumberFormat.General;
            var majorTickStyle = majorTickCombo.SelectedItem is ChartAxisTickStyle selectedMajorTick
                ? selectedMajorTick
                : (ChartAxisTickStyle?)null;
            var minorTickStyle = minorTickCombo.SelectedItem is ChartAxisTickStyle selectedMinorTick
                ? selectedMinorTick
                : (ChartAxisTickStyle?)null;
            if (!ChartAxisPlanner.TryParseDialogInput(
                    state.UseXAxis,
                    minimumBox.Text,
                    maximumBox.Text,
                    majorUnitBox.Text,
                    minorUnitBox.Text,
                    logCheck.IsChecked == true,
                    numberFormat,
                    majorGridCheck.IsChecked == true,
                    minorGridCheck.IsChecked == true,
                    majorGridColorEditor.Text,
                    minorGridColorEditor.Text,
                    gridlineThicknessBox.Text,
                    majorTickStyle,
                    minorTickStyle,
                    labelsCheck.IsChecked == true,
                    labelColorEditor.Text,
                    labelFontSizeBox.Text,
                    labelAngleBox.Text,
                    lineColorEditor.Text,
                    lineThicknessBox.Text,
                    out var input,
                    out var issue))
            {
                var presentation = ChartValidationPresentationPlanner.Describe(issue);
                var target = presentation.FocusTarget switch
                {
                    ChartAxisDialogFieldId.Maximum => maximumBox,
                    ChartAxisDialogFieldId.MajorUnit => majorUnitBox,
                    ChartAxisDialogFieldId.MinorUnit => minorUnitBox,
                    ChartAxisDialogFieldId.MajorGridlineColor => majorGridColorEditor.Box,
                    ChartAxisDialogFieldId.MinorGridlineColor => minorGridColorEditor.Box,
                    ChartAxisDialogFieldId.GridlineThickness => gridlineThicknessBox,
                    ChartAxisDialogFieldId.LabelTextColor => labelColorEditor.Box,
                    ChartAxisDialogFieldId.LabelFontSize => labelFontSizeBox,
                    ChartAxisDialogFieldId.LabelAngle => labelAngleBox,
                    ChartAxisDialogFieldId.LineColor => lineColorEditor.Box,
                    ChartAxisDialogFieldId.LineThickness => lineThicknessBox,
                    _ => minimumBox,
                };
                var message = presentation.Message.Resolve(UiText.Get, UiText.Format);
                RefreshShell(message);
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, message, dialog.Title ?? string.Empty);
                AvaloniaCompactDialogChrome.FocusAndSelect(target);
                return;
            }

            var editedUnits = state.DisplayUnits;
            if (supportsDisplayUnits && !ChartFormatPanePlanner.TryParseDisplayUnits(
                    (displayUnitCombo.SelectedItem as ChartFormatChoiceItem)?.Id ?? "Auto",
                    customUnitBox.Text, showUnitLabel.IsChecked == true, out editedUnits))
            {
                var message = UiText.Get("ChartFormatPane_InvalidCustomDisplayUnit");
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, message, dialog.Title ?? string.Empty);
                AvaloniaCompactDialogChrome.FocusAndSelect(customUnitBox);
                return;
            }

            if (!ChartFormatPanePlanner.TryParseAxisPosition(
                    (crossingCombo.SelectedItem as ChartFormatChoiceItem)?.Id ?? nameof(ChartAxisCrosses.AutoZero),
                    crossingBox.Text, reverseCheck.IsChecked == true, out var selectedPosition))
            {
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog,
                    UiText.Get("ChartFormatPane_InvalidCrossingValue"), dialog.Title ?? string.Empty);
                AvaloniaCompactDialogChrome.FocusAndSelect(crossingBox);
                return;
            }

            // Preserve inherited secondary-axis values until the user changes them.
            var position = state.Position ?? displayedPosition;
            if (selectedPosition.Crosses != displayedPosition.Crosses ||
                selectedPosition.Crosses == ChartAxisCrosses.Custom && selectedPosition.CrossesAt != displayedPosition.CrossesAt)
                position = position with { Crosses = selectedPosition.Crosses, CrossesAt = selectedPosition.CrossesAt };
            if (selectedPosition.ReverseOrder != displayedPosition.ReverseOrder)
                position = position with { ReverseOrder = selectedPosition.ReverseOrder };

            dialog.Close((ChartAxisInput?)(input with
            {
                UseSecondaryAxis = state.UseSecondaryAxis,
                DisplayUnits = editedUnits,
                Position = position,
                FormatEdit = (linkNumberFormat.IsChecked == true) != (state.NumberFormatSourceLinked == true)
                    ? new ChartDataLabelFormatEdit(linkNumberFormat.IsChecked == true ? null :
                        (string.IsNullOrWhiteSpace(customNumberFormat.Text) ? null : customNumberFormat.Text.Trim()), linkNumberFormat.IsChecked == true)
                    : linkNumberFormat.IsChecked != true &&
                        ((string.IsNullOrWhiteSpace(customNumberFormat.Text) ? null : customNumberFormat.Text.Trim()) != state.NumberFormatCode ||
                         (!Equals(initialNumberFormat, numberFormatCombo.SelectedItem) && state.NumberFormatCode is not null))
                        ? new ChartDataLabelFormatEdit(string.IsNullOrWhiteSpace(customNumberFormat.Text) ? null : customNumberFormat.Text.Trim())
                        : null,
            }));
        });
        cancelButton.Click += (_, _) => dialog.Close((ChartAxisInput?)null);

        var axisOptionsPanel = ApplyWpfChartFieldMetrics(new StackPanel
        {
            Children =
            {
                MakeAxisSectionHelp(axisOptionsSection),
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.Minimum),
                minimumBox,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.Maximum),
                maximumBox,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.MajorUnit),
                majorUnitBox,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.MinorUnit),
                minorUnitBox,
                logCheck,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.NumberFormat),
                numberFormatCombo,
                linkNumberFormat,
                new TextBlock { Text = UiText.Get("ChartAxisFormat_CustomNumberFormat"), FontSize = 12 },
                customNumberFormat,
            },
        });

        var gridlinePanel = ApplyWpfChartFieldMetrics(new StackPanel
        {
            Children =
            {
                majorGridCheck,
                minorGridCheck,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.MajorGridlineColor),
                majorGridColorEditor.Row,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.MinorGridlineColor),
                minorGridColorEditor.Row,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.GridlineThickness),
                gridlineThicknessBox,
            },
        });

        var tickMarksPanel = ApplyWpfChartFieldMetrics(new StackPanel
        {
            Children =
            {
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.MajorTickMarks),
                majorTickCombo,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.MinorTickMarks),
                minorTickCombo,
                labelsCheck,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.LabelTextColor),
                labelColorEditor.Row,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.LabelFontSize),
                labelFontSizeBox,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.LabelAngle),
                labelAngleBox,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.LineColor),
                lineColorEditor.Row,
                MakeAxisDescriptorLabel(ChartAxisDialogFieldId.LineThickness),
                lineThicknessBox,
            },
        });

        var body = new StackPanel
        {
            Spacing = 0,
        };
        body.Children.Add(MakeAxisDescriptorGroup(axisOptionsSection, axisOptionsPanel));
        body.Children.Add(new StackPanel
        {
            Margin = new Thickness(0, 8, 0, 8),
            Children =
            {
                new TextBlock { Text = UiText.Get("ChartFormatPane_AxisCrosses") },
                crossingCombo,
                crossingPanel,
                reverseCheck,
            },
        });
        if (supportsDisplayUnits)
        {
            body.Children.Add(new StackPanel
            {
                Margin = new Thickness(0, 8, 0, 8),
                Children =
                {
                    new TextBlock { Text = UiText.Get("ChartFormatPane_DisplayUnit") },
                    displayUnitCombo,
                    customUnitPanel,
                    showUnitLabel,
                },
            });
        }

        if (!state.UseSecondaryAxis)
            body.Children.Add(MakeAxisDescriptorGroup(gridlinesSection, gridlinePanel));
        body.Children.Add(MakeAxisDescriptorGroup(tickMarksSection, tickMarksPanel));

        // The three WPF groups are taller than the 660px window, so the body scrolls in the space above
        // the button row instead of being clipped.
        var axisScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content = body,
        };
        buttonRow.Margin = new Thickness(0, ChartDialogScrollButtonGap, 0, 0);
        DockPanel.SetDock(buttonRow, Dock.Bottom);
        dialog.Content = new DockPanel
        {
            Margin = new Thickness(ChartDialogMargin),
            LastChildFill = true,
            Children = { buttonRow, axisScroll },
        };
        ApplyChartDialogTypography(dialog);

        return await dialog.ShowDialog<ChartAxisInput?>(this);

        ChartAxisDialogFieldDescriptor AxisField(ChartAxisDialogFieldId fieldId) =>
            ChartAxisPlanner.GetDialogField(fieldId);

        string AxisFieldLabel(ChartAxisDialogFieldId fieldId) =>
            StripDisplayMnemonic(UiText.Get(AxisField(fieldId).LabelResourceKey));

        void ApplyAxisDescriptorAutomation(Control control, ChartAxisDialogFieldId fieldId)
        {
            var descriptor = AxisField(fieldId);
            AutomationProperties.SetName(control, AxisFieldLabel(fieldId));
            AutomationProperties.SetAutomationId(control, descriptor.AutomationId);
            if (descriptor.HelpResourceKey is { } helpKey)
                AutomationProperties.SetHelpText(control, UiText.Get(helpKey));
        }

        CheckBox MakeAxisDescriptorCheck(ChartAxisDialogFieldId fieldId, bool isChecked)
        {
            var checkBox = CreateChartCheckBox(AxisFieldLabel(fieldId), isChecked);
            ApplyAxisDescriptorAutomation(checkBox, fieldId);
            return checkBox;
        }

        TextBlock MakeAxisDescriptorLabel(ChartAxisDialogFieldId fieldId) =>
            new()
            {
                Text = AxisFieldLabel(fieldId),
                FontSize = 12,
            };

        TextBox MakeAxisDescriptorNumberBox(ChartAxisDialogFieldId fieldId, string text)
        {
            var box = CreateChartTextBox(text, ControlWidth);
            ApplyAxisDescriptorAutomation(box, fieldId);
            return box;
        }

        ComboBox MakeAxisTickStyleCombo(ChartAxisDialogFieldId fieldId)
        {
            var combo = CreateChartComboBox(ControlWidth, tickStyleChoices);
            ApplyAxisDescriptorAutomation(combo, fieldId);
            return combo;
        }

        ChartColorEditor MakeAxisColorEditor(ChartAxisDialogFieldId fieldId, CellColor? color) =>
            CreateChartColorEditor(AxisFieldLabel(fieldId), AxisField(fieldId).AutomationId, color);

        TextBlock MakeAxisSectionHelp(ChartAxisDialogSectionDescriptor section)
        {
            var help = CreateChartDialogInlineHelp(
                section.HelpResourceKey is { } helpKey ? UiText.Get(helpKey) : string.Empty);
            help.IsVisible = section.HelpResourceKey is not null;
            return help;
        }

        GroupBox MakeAxisDescriptorGroup(ChartAxisDialogSectionDescriptor section, Control content) =>
            CreateChartDialogGroupBox(UiText.Get(section.HeaderResourceKey), content);
    }

    // ---- Format Series (real, SetChartLayoutCommand via ChartSeriesFormatPlanner) ---------------------

    private Task ShowChartSeriesFormatDialog() => ShowChartSeriesFormatForSelectionAsync(null);

    private async Task ShowChartSeriesFormatForSelectionAsync(int? requestedSeriesIndex)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var command = ChartWorkflowCommandCatalog.FormatDataSeries;
        if (!TryGetSelectedChart(command, out var chart))
            return;

        if (!ChartWorkflowCommandCatalog.CanOpenDialog(chart, command))
        {
            RefreshUnsupportedChartWorkflow(command);
            return;
        }

        var seriesCount = ChartSeriesFormatPlanner.GetSeriesCount(chart);
        var selected = GetSelectedChartElement(chart);
        var seriesIndex = requestedSeriesIndex ??
            (selected is { Kind: ChartElementKind.Series or ChartElementKind.DataPoint, SeriesIndex: >= 0 } element
                ? element.SeriesIndex
                : ChartSeriesFormatPlanner.GetDefaultSeriesIndex(chart));
        var current = ChartSeriesFormatPlanner.Read(chart, seriesIndex);
        var edits = await ShowChartSeriesFormatDialogAsync(chart, seriesCount, current);
        if (edits is null || edits.Count == 0)
            return;

        if (!IsCurrentChartTarget(chart))
            return;

        ApplyChartLayout(command, chart, ChartSeriesFormatPlanner.PlanEdits(chart, edits));
    }

    private sealed record ChartSeriesDraft(string Fill, string Stroke, string StrokeThickness,
        ChartLineDashStyle? DashStyle, ChartMarkerStyle? MarkerStyle, string MarkerSize);

    private async Task<IReadOnlyList<ChartSeriesFormatEdit>?> ShowChartSeriesFormatDialogAsync(
        ChartModel chart,
        int seriesCount,
        ChartSeriesFormatInput current)
    {
        var noneText = UiText.Get("Common_NoneParenthetical");
        var seriesNames = Enumerable.Range(0, seriesCount).Select(i => UiText.Format("SelectDataSource_SeriesNameFormat", i + 1)).ToArray();
        var seriesCombo = CreateChartComboBox(260, seriesNames);
        ApplySeriesDescriptorAutomation(seriesCombo, ChartSeriesFormatDialogFieldId.Series);
        seriesCombo.SelectedIndex = Math.Clamp(current.SeriesIndex, 0, seriesCount - 1);

        // The editors are re-loaded from the chart whenever the chosen series changes so the dialog
        // shows each series' own format. Each color is a picker button beside a hex text box, as in WPF.
        var fillEditor = MakeSeriesColorEditor(ChartSeriesFormatDialogFieldId.FillColor, current.FillColor);
        var strokeEditor = MakeSeriesColorEditor(ChartSeriesFormatDialogFieldId.StrokeColor, current.StrokeColor);
        var strokeThicknessBox = MakeSeriesDescriptorNumberBox(
            ChartSeriesFormatDialogFieldId.StrokeThickness,
            FormatNullableDouble(current.StrokeThickness));

        var dashChoices = ChartSeriesFormatPlanner.GetDashStyleChoices().Cast<object>().Prepend(noneText).ToArray();
        var dashCombo = CreateChartComboBox(260, dashChoices);
        ApplySeriesDescriptorAutomation(dashCombo, ChartSeriesFormatDialogFieldId.DashStyle);

        var markerChoices = ChartSeriesFormatPlanner.GetMarkerStyleChoices().Cast<object>().Prepend(noneText).ToArray();
        var markerCombo = CreateChartComboBox(260, markerChoices);
        ApplySeriesDescriptorAutomation(markerCombo, ChartSeriesFormatDialogFieldId.MarkerStyle);

        var markerSizeBox = MakeSeriesDescriptorNumberBox(
            ChartSeriesFormatDialogFieldId.MarkerSize,
            FormatNullableDouble(current.MarkerSize));

        void LoadState(ChartSeriesFormatInput value)
        {
            fillEditor.Load(value.FillColor);
            strokeEditor.Load(value.StrokeColor);
            strokeThicknessBox.Text = FormatNullableDouble(value.StrokeThickness);
            dashCombo.SelectedItem = value.DashStyle is { } dash ? dash : noneText;
            markerCombo.SelectedItem = value.MarkerStyle is { } marker ? marker : noneText;
            markerSizeBox.Text = FormatNullableDouble(value.MarkerSize);
        }

        LoadState(current);

        var drafts = new Dictionary<int, ChartSeriesDraft>();
        var originals = new Dictionary<int, ChartSeriesDraft>();
        var activeIndex = current.SeriesIndex;
        originals[activeIndex] = CaptureDraft();

        ChartSeriesDraft CaptureDraft() => new(fillEditor.Text, strokeEditor.Text, strokeThicknessBox.Text ?? "",
            SelectedDashStyle(), SelectedMarkerStyle(), markerSizeBox.Text ?? "");

        void LoadDraft(ChartSeriesDraft draft)
        {
            fillEditor.Box.Text = draft.Fill;
            strokeEditor.Box.Text = draft.Stroke;
            strokeThicknessBox.Text = draft.StrokeThickness;
            dashCombo.SelectedItem = draft.DashStyle is { } dash ? dash : noneText;
            markerCombo.SelectedItem = draft.MarkerStyle is { } marker ? marker : noneText;
            markerSizeBox.Text = draft.MarkerSize;
        }

        seriesCombo.SelectionChanged += (_, _) =>
        {
            var index = Math.Max(0, seriesCombo.SelectedIndex);
            if (index == activeIndex)
                return;
            drafts[activeIndex] = CaptureDraft();
            activeIndex = index;
            if (drafts.TryGetValue(index, out var draft))
            {
                LoadDraft(draft);
                return;
            }
            LoadState(ChartSeriesFormatPlanner.Read(chart, index));
            originals[index] = CaptureDraft();
        };

        var dialog = NewChartDialog(UiText.Get("ChartSeriesFormat_Title"), "ChartSeriesFormatDialog", seriesCombo);

        var (okButton, cancelButton, buttonRow) = CreateChartDialogButtons("ChartSeriesFormat");
        okButton.Click += (_, _) => RunGuarded(async () =>
        {
            drafts[activeIndex] = CaptureDraft();
            var edits = new List<ChartSeriesFormatEdit>();
            foreach (var (index, draft) in drafts)
            {
                if (draft == originals[index])
                    continue;
                if (!ChartSeriesFormatPlanner.TryParseDialogInput(
                    index, draft.Fill, draft.Stroke, draft.StrokeThickness,
                    draft.DashStyle, draft.MarkerStyle, draft.MarkerSize,
                    out var input,
                    out var issue))
                {
                    seriesCombo.SelectedIndex = index;
                    var presentation = ChartValidationPresentationPlanner.Describe(issue);
                    var target = presentation.FocusTarget switch
                    {
                        ChartSeriesFormatDialogFieldId.StrokeColor => strokeEditor.Box,
                        ChartSeriesFormatDialogFieldId.StrokeThickness => strokeThicknessBox,
                        ChartSeriesFormatDialogFieldId.MarkerSize => markerSizeBox,
                        _ => fillEditor.Box,
                    };
                    var message = presentation.Message.Resolve(UiText.Get, UiText.Format);
                    RefreshShell(message);
                    await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, message, dialog.Title ?? string.Empty);
                    AvaloniaCompactDialogChrome.FocusAndSelect(target);
                    return;
                }
                var original = ChartSeriesFormatPlanner.Read(chart, index);
                if (input != original)
                    edits.Add(new ChartSeriesFormatEdit(original, input));
            }

            dialog.Close((IReadOnlyList<ChartSeriesFormatEdit>)edits);
        });
        cancelButton.Click += (_, _) => dialog.Close((IReadOnlyList<ChartSeriesFormatEdit>?)null);

        var seriesSection = ChartSeriesFormatPlanner.GetSeriesOptionsSection();
        var seriesPanel = ApplyWpfChartFieldMetrics(new StackPanel
        {
            Children =
            {
                MakeSeriesDescriptorLabel(ChartSeriesFormatDialogFieldId.Series),
                seriesCombo,
            },
        });
        // WPF shows the section help under the series picker.
        if (seriesSection.HelpResourceKey is { } seriesHelpKey)
            seriesPanel.Children.Add(CreateChartDialogInlineHelp(UiText.Get(seriesHelpKey)));

        var fillLinePanel = ApplyWpfChartFieldMetrics(new StackPanel
        {
            Children =
            {
                MakeSeriesDescriptorLabel(ChartSeriesFormatDialogFieldId.FillColor),
                fillEditor.Row,
                MakeSeriesDescriptorLabel(ChartSeriesFormatDialogFieldId.StrokeColor),
                strokeEditor.Row,
                MakeSeriesDescriptorLabel(ChartSeriesFormatDialogFieldId.StrokeThickness),
                strokeThicknessBox,
                MakeSeriesDescriptorLabel(ChartSeriesFormatDialogFieldId.DashStyle),
                dashCombo,
                MakeSeriesDescriptorLabel(ChartSeriesFormatDialogFieldId.MarkerStyle),
                markerCombo,
                MakeSeriesDescriptorLabel(ChartSeriesFormatDialogFieldId.MarkerSize),
                markerSizeBox,
            },
        });

        // WPF ChartSeriesFormatDialog is 380 wide; its 390 height is shorter than the two groups, so the
        // Avalonia height follows the content.
        HostChartDialogContent(
            dialog,
            380,
            new StackPanel
            {
                Children =
                {
                    MakeSeriesDescriptorGroup(seriesSection, seriesPanel),
                    MakeSeriesDescriptorGroup(ChartSeriesFormatPlanner.GetFillLineSection(), fillLinePanel),
                },
            },
            buttonRow);

        return await dialog.ShowDialog<IReadOnlyList<ChartSeriesFormatEdit>?>(this);

        ChartLineDashStyle? SelectedDashStyle() =>
            dashCombo.SelectedItem is ChartLineDashStyle value ? value : null;

        ChartMarkerStyle? SelectedMarkerStyle() =>
            markerCombo.SelectedItem is ChartMarkerStyle value ? value : null;

        static ChartSeriesFormatDialogFieldDescriptor SeriesField(ChartSeriesFormatDialogFieldId fieldId) =>
            ChartSeriesFormatPlanner.GetDialogField(fieldId);

        static string SeriesFieldLabel(ChartSeriesFormatDialogFieldId fieldId) =>
            StripDisplayMnemonic(UiText.Get(SeriesField(fieldId).LabelResourceKey));

        static void ApplySeriesDescriptorAutomation(Control control, ChartSeriesFormatDialogFieldId fieldId)
        {
            var descriptor = SeriesField(fieldId);
            AutomationProperties.SetName(control, SeriesFieldLabel(fieldId));
            AutomationProperties.SetAutomationId(control, descriptor.AutomationId);
            if (descriptor.HelpResourceKey is { } helpKey)
                AutomationProperties.SetHelpText(control, UiText.Get(helpKey));
        }

        static TextBlock MakeSeriesDescriptorLabel(ChartSeriesFormatDialogFieldId fieldId) =>
            new()
            {
                Text = SeriesFieldLabel(fieldId),
                FontSize = 12,
            };

        TextBox MakeSeriesDescriptorNumberBox(ChartSeriesFormatDialogFieldId fieldId, string text)
        {
            var box = CreateChartTextBox(text, 260, UiText.Get("ChartLoc_AutoPlaceholder"));
            ApplySeriesDescriptorAutomation(box, fieldId);
            return box;
        }

        ChartColorEditor MakeSeriesColorEditor(ChartSeriesFormatDialogFieldId fieldId, CellColor? color) =>
            CreateChartColorEditor(SeriesFieldLabel(fieldId), SeriesField(fieldId).AutomationId, color);

        static GroupBox MakeSeriesDescriptorGroup(ChartSeriesFormatDialogSectionDescriptor section, Control content) =>
            CreateChartDialogGroupBox(UiText.Get(section.HeaderResourceKey), content);
    }

    // ---- Trendline (real, SetChartLayoutCommand via ChartTrendlinePlanner) ----------------------------

    private Task ShowChartTrendlineDialog()
    {
        if (_selectedDrawingObjectKind == SelectionPaneObjectKind.Chart &&
            ChartWorkflowTargetPlanner.FindSelectedChart(_session.ActiveSheet, _selectedDrawingObjectId) is { } chart &&
            GetSelectedChartElement(chart) is { Kind: ChartElementKind.Trendline } element)
            return ShowChartTrendlineDialog(element.SeriesIndex, element.TrendlineIndex);
        return ShowChartTrendlineDialog(SelectedChartAdornmentSeries());
    }

    /// <param name="seriesIndex">The series whose trendline the dialog edits (Excel trendlines are per series); null edits the chart-wide trendline.</param>
    private async Task ShowChartTrendlineDialog(int? seriesIndex, int trendlineIndex = 0)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var command = ChartWorkflowCommandCatalog.FormatTrendline;
        if (!TryGetSelectedChart(command, out var chart))
            return;

        if (!ChartWorkflowCommandCatalog.CanOpenDialog(chart, command))
        {
            RefreshUnsupportedChartWorkflow(command);
            return;
        }

        var current = trendlineIndex > 0 && seriesIndex is { } index
            ? ChartTrendlinePlanner.ReadAdditional(chart, index, trendlineIndex)
            : ChartTrendlinePlanner.Read(chart, seriesIndex);
        if (current is null)
            return;
        var result = await ShowChartTrendlineDialogAsync(current.Value);
        if (result is not { } edited)
            return;

        if (!IsCurrentChartTarget(chart))
            return;

        if (seriesIndex is { } target && trendlineIndex > 0)
        {
            if (ChartTrendlinePlanner.PlanAdditional(chart, target, trendlineIndex, edited) is { } options)
                ApplyChartLayout(command, chart, options);
        }
        else if (!edited.ShowTrendline && seriesIndex is { } primary &&
            ChartTrendlinePlanner.PlanRemovePrimaryWithAdditional(chart, primary) is { } promotion)
            ApplyChartLayout(command, chart, promotion);
        else
            ApplyChartLayout(command, chart, ChartTrendlinePlanner.Plan(edited, seriesIndex));
    }

    private async Task<ChartTrendlineInput?> ShowChartTrendlineDialogAsync(ChartTrendlineInput current)
    {
        var showCheck = MakeTrendlineDescriptorCheck(ChartTrendlineDialogFieldId.ShowTrendline, current.ShowTrendline);

        var typeChoices = ChartTrendlinePlanner.GetTypeChoices();
        var typeCombo = CreateChartComboBox(260, typeChoices);
        typeCombo.DisplayMemberBinding = new global::Avalonia.Data.Binding(nameof(ChartTrendlineTypeChoice.DisplayName));
        ApplyTrendlineDescriptorAutomation(typeCombo, ChartTrendlineDialogFieldId.Type);
        typeCombo.SelectedItem =
            typeChoices.FirstOrDefault(c => c.Type == current.Type)
            ?? (typeChoices.Count > 0 ? typeChoices[0] : null);

        var periodBox = MakeTrendlineDescriptorNumberBox(
            ChartTrendlineDialogFieldId.Period,
            current.Period.ToString(CultureInfo.InvariantCulture));
        var orderBox = MakeTrendlineDescriptorNumberBox(
            ChartTrendlineDialogFieldId.Order,
            current.Order.ToString(CultureInfo.InvariantCulture));

        var details = current.Details;
        var nameBox = CreateChartTextBox(details?.Name ?? "", 260);
        var forwardBox = CreateChartTextBox(details?.Forward?.ToString("R", CultureInfo.InvariantCulture) ?? "", 260);
        var backwardBox = CreateChartTextBox(details?.Backward?.ToString("R", CultureInfo.InvariantCulture) ?? "", 260);
        var interceptBox = CreateChartTextBox(details?.Intercept?.ToString("R", CultureInfo.InvariantCulture) ?? "", 260);
        var formatBox = CreateChartTextBox(details?.LabelFormat?.Code ?? "", 260);
        AutomationProperties.SetAutomationId(nameBox, "ChartTrendlineNameBox");
        AutomationProperties.SetAutomationId(forwardBox, "ChartTrendlineForwardBox");
        AutomationProperties.SetAutomationId(backwardBox, "ChartTrendlineBackwardBox");
        AutomationProperties.SetAutomationId(interceptBox, "ChartTrendlineInterceptBox");
        AutomationProperties.SetAutomationId(formatBox, "ChartTrendlineLabelFormatBox");
        TextBlock DetailLabel(string key, TextBox box)
        {
            var label = new TextBlock { Text = UiText.Get(key), FontSize = 12 };
            AutomationProperties.SetName(box, label.Text ?? "");
            return label;
        }
        static bool TryOptionalNumber(TextBox box, bool nonnegative, out double? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(box.Text))
                return true;
            if (!double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
                !double.IsFinite(number) || (nonnegative && number < 0))
                return false;
            value = number;
            return true;
        }

        var equationCheck = MakeTrendlineDescriptorCheck(ChartTrendlineDialogFieldId.ShowEquation, current.ShowEquation);
        var rSquaredCheck = MakeTrendlineDescriptorCheck(ChartTrendlineDialogFieldId.ShowRSquared, current.ShowRSquared);

        var colorEditor = MakeTrendlineColorEditor(ChartTrendlineDialogFieldId.LineColor, current.Color);
        var thicknessBox = MakeTrendlineDescriptorNumberBox(
            ChartTrendlineDialogFieldId.LineThickness,
            (current.Thickness ?? 1.5).ToString(CultureInfo.InvariantCulture));
        var dashChoices = ChartTrendlinePlanner.GetDashStyleChoices();
        var dashCombo = CreateChartComboBox(260, dashChoices);
        ApplyTrendlineDescriptorAutomation(dashCombo, ChartTrendlineDialogFieldId.DashStyle);
        dashCombo.SelectedItem = current.DashStyle ?? ChartLineDashStyle.Solid;

        var dialog = NewChartDialog(UiText.Get("ChartTrendline_Title"), "ChartTrendlineDialog", showCheck);

        var (okButton, cancelButton, buttonRow) = CreateChartDialogButtons("ChartTrendline");
        okButton.Click += (_, _) => RunGuarded(async () =>
        {
            var type = typeCombo.SelectedItem is ChartTrendlineTypeChoice picked ? picked.Type : ChartTrendlineType.Linear;
            var dashStyle = dashCombo.SelectedItem is ChartLineDashStyle selectedDashStyle
                ? selectedDashStyle
                : ChartLineDashStyle.Solid;
            if (!ChartTrendlinePlanner.TryParseDialogInput(
                    showCheck.IsChecked == true,
                    type,
                    periodBox.Text,
                    orderBox.Text,
                    equationCheck.IsChecked == true,
                    rSquaredCheck.IsChecked == true,
                    colorEditor.Text,
                    thicknessBox.Text,
                    dashStyle,
                    out var input,
                    out var issue))
            {
                var presentation = ChartValidationPresentationPlanner.Describe(issue);
                var target = presentation.FocusTarget switch
                {
                    ChartTrendlineDialogFieldId.Order => orderBox,
                    ChartTrendlineDialogFieldId.LineColor => colorEditor.Box,
                    ChartTrendlineDialogFieldId.LineThickness => thicknessBox,
                    _ => periodBox,
                };
                var message = presentation.Message.Resolve(UiText.Get, UiText.Format);
                RefreshShell(message);
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, message, dialog.Title ?? string.Empty);
                AvaloniaCompactDialogChrome.FocusAndSelect(target);
                return;
            }

            if (!TryOptionalNumber(forwardBox, true, out var forward) ||
                !TryOptionalNumber(backwardBox, true, out var backward) ||
                !TryOptionalNumber(interceptBox, false, out var intercept))
            {
                var message = UiText.Get("ChartTrendline_InvalidDetailsMessage");
                RefreshShell(message);
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, message, dialog.Title ?? "");
                var target = !TryOptionalNumber(forwardBox, true, out _) ? forwardBox
                    : !TryOptionalNumber(backwardBox, true, out _) ? backwardBox : interceptBox;
                AvaloniaCompactDialogChrome.FocusAndSelect(target);
                return;
            }
            var formatCode = string.IsNullOrWhiteSpace(formatBox.Text) ? null : formatBox.Text.Trim();
            input = input with { Details = new ChartTrendlineDetails(
                string.IsNullOrWhiteSpace(nameBox.Text) ? null : nameBox.Text.Trim(), forward, backward, intercept)
            {
                LabelFormat = formatCode == details?.LabelFormat?.Code
                    ? details?.LabelFormat
                    : new ChartTrendlineLabelFormat(formatCode, formatCode is null ? null : false)
            } };
            dialog.Close((ChartTrendlineInput?)input);
        });
        cancelButton.Click += (_, _) => dialog.Close((ChartTrendlineInput?)null);

        var optionsPanel = ApplyWpfChartFieldMetrics(new StackPanel
        {
            Children =
            {
                showCheck,
                DetailLabel("ChartTrendline_NameLabel", nameBox), nameBox,
                MakeTrendlineDescriptorLabel(ChartTrendlineDialogFieldId.Type),
                typeCombo,
                MakeTrendlineDescriptorLabel(ChartTrendlineDialogFieldId.Period),
                periodBox,
                MakeTrendlineDescriptorLabel(ChartTrendlineDialogFieldId.Order),
                orderBox,
                DetailLabel("ChartTrendline_ForwardLabel", forwardBox), forwardBox,
                DetailLabel("ChartTrendline_BackwardLabel", backwardBox), backwardBox,
                DetailLabel("ChartTrendline_InterceptLabel", interceptBox), interceptBox,
                equationCheck,
                rSquaredCheck,
                DetailLabel("ChartTrendline_LabelNumberFormat", formatBox), formatBox,
            },
        });

        var linePanel = ApplyWpfChartFieldMetrics(new StackPanel
        {
            Children =
            {
                MakeTrendlineDescriptorLabel(ChartTrendlineDialogFieldId.LineColor),
                colorEditor.Row,
                MakeTrendlineDescriptorLabel(ChartTrendlineDialogFieldId.LineThickness),
                thicknessBox,
                MakeTrendlineDescriptorLabel(ChartTrendlineDialogFieldId.DashStyle),
                dashCombo,
            },
        });

        // Keep the action buttons visible when the options exceed the available screen height.
        HostChartDialogContent(
            dialog,
            380,
            new StackPanel
            {
                Children =
                {
                    MakeTrendlineDescriptorGroup(ChartTrendlinePlanner.GetOptionsSection(), optionsPanel),
                    MakeTrendlineDescriptorGroup(ChartTrendlinePlanner.GetLineSection(), linePanel),
                },
            },
            buttonRow,
            scrollWpfHeight: 600);

        return await dialog.ShowDialog<ChartTrendlineInput?>(this);

        static ChartTrendlineDialogFieldDescriptor TrendlineField(ChartTrendlineDialogFieldId fieldId) =>
            ChartTrendlinePlanner.GetDialogField(fieldId);

        static string TrendlineFieldLabel(ChartTrendlineDialogFieldId fieldId) =>
            StripDisplayMnemonic(UiText.Get(TrendlineField(fieldId).LabelResourceKey));

        static void ApplyTrendlineDescriptorAutomation(Control control, ChartTrendlineDialogFieldId fieldId)
        {
            var descriptor = TrendlineField(fieldId);
            AutomationProperties.SetName(control, TrendlineFieldLabel(fieldId));
            AutomationProperties.SetAutomationId(control, descriptor.AutomationId);
            if (descriptor.HelpResourceKey is { } helpKey)
                AutomationProperties.SetHelpText(control, UiText.Get(helpKey));
        }

        static CheckBox MakeTrendlineDescriptorCheck(ChartTrendlineDialogFieldId fieldId, bool isChecked)
        {
            var checkBox = CreateChartCheckBox(TrendlineFieldLabel(fieldId), isChecked);
            ApplyTrendlineDescriptorAutomation(checkBox, fieldId);
            return checkBox;
        }

        static TextBlock MakeTrendlineDescriptorLabel(ChartTrendlineDialogFieldId fieldId) =>
            new()
            {
                Text = TrendlineFieldLabel(fieldId),
                FontSize = 12,
            };

        TextBox MakeTrendlineDescriptorNumberBox(ChartTrendlineDialogFieldId fieldId, string text)
        {
            var box = CreateChartTextBox(text, 260);
            ApplyTrendlineDescriptorAutomation(box, fieldId);
            return box;
        }

        ChartColorEditor MakeTrendlineColorEditor(ChartTrendlineDialogFieldId fieldId, CellColor? color) =>
            CreateChartColorEditor(TrendlineFieldLabel(fieldId), TrendlineField(fieldId).AutomationId, color);

        static GroupBox MakeTrendlineDescriptorGroup(ChartTrendlineDialogSectionDescriptor section, Control content) =>
            CreateChartDialogGroupBox(UiText.Get(section.HeaderResourceKey), content);
    }

    // ---- Error Bars (real, SetChartLayoutCommand via ChartErrorBarsPlanner) ---------------------------

    private Task ShowChartErrorBarsDialog() => ShowChartErrorBarsDialog(SelectedChartAdornmentSeries());

    /// <param name="seriesIndex">The series whose error bars the dialog edits (Excel error bars are per series); null edits the chart-wide error bars.</param>
    private async Task ShowChartErrorBarsDialog(int? seriesIndex)
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;
        var command = ChartWorkflowCommandCatalog.FormatErrorBars;
        if (!TryGetSelectedChart(command, out var chart))
            return;

        if (!ChartWorkflowCommandCatalog.CanOpenDialog(chart, command))
        {
            RefreshUnsupportedChartWorkflow(command);
            return;
        }

        var hasAxisChoice = chart.Type is ChartType.Scatter or ChartType.Bubble;
        var current = hasAxisChoice
            ? ChartErrorBarsPlanner.ReadAxis(chart, seriesIndex, ChartErrorBarAxisDirection.Y)
            : ChartErrorBarsPlanner.Read(chart, seriesIndex);
        var result = await ShowChartErrorBarsDialogAsync(current, hasAxisChoice
            ? axis => ChartErrorBarsPlanner.ReadAxis(chart, seriesIndex, axis) : null);
        if (result is not { } edited || !IsCurrentChartTarget(chart))
            return;

        if (!hasAxisChoice)
        {
            ApplyChartLayout(command, chart, ChartErrorBarsPlanner.Plan(edited[ChartErrorBarAxisDirection.Y], seriesIndex));
            return;
        }

        var projection = chart.ShallowClone();
        ChartLayoutOptions? options = null;
        foreach (var (axis, input) in edited)
        {
            options = ChartErrorBarsPlanner.PlanAxis(projection, input, seriesIndex, axis);
            projection.SeriesErrorBars = options.SeriesErrorBars!.ToList();
            projection.AdditionalSeriesErrorBarsXml = options.AdditionalSeriesErrorBarsXml!.ToList();
            projection.ShowErrorBars = options.ShowErrorBars == true;
        }
        if (options is not null)
            ApplyChartLayout(command, chart, options);
    }

    private async Task<Dictionary<ChartErrorBarAxisDirection, ChartErrorBarsInput>?> ShowChartErrorBarsDialogAsync(
        ChartErrorBarsInput current, Func<ChartErrorBarAxisDirection, ChartErrorBarsInput>? readAxis)
    {
        var showCheck = MakeErrorBarsDescriptorCheck(ChartErrorBarsDialogFieldId.ShowErrorBars, current.ShowErrorBars);

        var kindChoices = ChartErrorBarsPlanner.GetKindChoices();
        var kindCombo = CreateChartComboBox(260, kindChoices);
        kindCombo.DisplayMemberBinding = new global::Avalonia.Data.Binding(nameof(ChartErrorBarKindChoice.DisplayName));
        ApplyErrorBarsDescriptorAutomation(kindCombo, ChartErrorBarsDialogFieldId.Kind);
        kindCombo.SelectedItem =
            kindChoices.FirstOrDefault(c => c.Kind == current.Kind)
            ?? (kindChoices.Count > 0 ? kindChoices[0] : null);

        var directionChoices = ChartErrorBarsPlanner.GetDirectionChoices();
        var directionCombo = CreateChartComboBox(260, directionChoices);
        directionCombo.DisplayMemberBinding = new global::Avalonia.Data.Binding(nameof(ChartErrorBarDirectionChoice.DisplayName));
        ApplyErrorBarsDescriptorAutomation(directionCombo, ChartErrorBarsDialogFieldId.Direction);
        directionCombo.SelectedItem =
            directionChoices.FirstOrDefault(c => c.Direction == current.Direction)
            ?? (directionChoices.Count > 0 ? directionChoices[0] : null);

        var valueBox = MakeErrorBarsDescriptorNumberBox(
            ChartErrorBarsDialogFieldId.Value,
            current.Value.ToString(CultureInfo.InvariantCulture));

        var valueLabel = MakeErrorBarsDescriptorLabel(ChartErrorBarsDialogFieldId.Value);
        var plusLabel = new TextBlock { Text = UiText.Get("ChartErrorBars_PlusRangeLabel"), FontSize = 12 };
        var minusLabel = new TextBlock { Text = UiText.Get("ChartErrorBars_MinusRangeLabel"), FontSize = 12 };
        var plusRange = CreateChartTextBox(current.Ranges?.PlusFormula ?? "", 260);
        var minusRange = CreateChartTextBox(current.Ranges?.MinusFormula ?? "", 260);
        AutomationProperties.SetAutomationId(plusRange, "ChartErrorBarsPlusRange");
        AutomationProperties.SetAutomationId(minusRange, "ChartErrorBarsMinusRange");
        var plusPicker = CreateDialogRangePickerButton("ChartErrorBarsPlusPicker", plusLabel.Text ?? "");
        var minusPicker = CreateDialogRangePickerButton("ChartErrorBarsMinusPicker", minusLabel.Text ?? "");
        var plusRow = BuildDialogRangePickerRow(plusRange, plusPicker);
        var minusRow = BuildDialogRangePickerRow(minusRange, minusPicker);
        var axis = ChartErrorBarAxisDirection.Y;
        var selectedKind = current.Kind;
        var amounts = new Dictionary<ChartErrorBarKind, string>
        {
            [current.Kind] = valueBox.Text ?? "",
        };
        var axisAmounts = new Dictionary<ChartErrorBarAxisDirection, Dictionary<ChartErrorBarKind, string>>
        {
            [axis] = amounts,
        };
        void UpdateRangeVisibility()
        {
            var kind = (kindCombo.SelectedItem as ChartErrorBarKindChoice)?.Kind ?? ChartErrorBarKind.StandardError;
            if (kind != selectedKind)
            {
                amounts[selectedKind] = valueBox.Text ?? "";
                valueBox.Text = amounts.TryGetValue(kind, out var saved) ? saved
                    : kind == ChartErrorBarKind.StdDev ? "1" : current.Value.ToString(CultureInfo.InvariantCulture);
                selectedKind = kind;
            }
            var custom = kind == ChartErrorBarKind.Custom;
            plusLabel.IsVisible = plusRow.IsVisible = minusLabel.IsVisible = minusRow.IsVisible = custom;
            valueLabel.IsVisible = valueBox.IsVisible = kind is not (ChartErrorBarKind.Custom or ChartErrorBarKind.StandardError);
        }
        var changingAxis = false;
        kindCombo.SelectionChanged += (_, _) => { if (!changingAxis) UpdateRangeVisibility(); };
        UpdateRangeVisibility();

        var endCapsCheck = MakeErrorBarsDescriptorCheck(ChartErrorBarsDialogFieldId.EndCaps, current.EndCaps);
        var axisLabel = new TextBlock { Text = UiText.Get("ChartErrorBars_AxisLabel"), IsVisible = readAxis is not null };
        var axisCombo = CreateChartComboBox(260, new[] { ChartErrorBarAxisDirection.Y, ChartErrorBarAxisDirection.X });
        axisCombo.SelectedItem = axis;
        axisCombo.IsVisible = readAxis is not null;
        AutomationProperties.SetAutomationId(axisCombo, "ChartErrorBarsAxisCombo");
        AutomationProperties.SetName(axisCombo, axisLabel.Text ?? "");
        var drafts = new Dictionary<ChartErrorBarAxisDirection,
            (ChartErrorBarsInput Original, bool? Show, object? Kind, object? Direction, string? Value, string? Plus, string? Minus, bool? Caps)>();
        axisCombo.SelectionChanged += (_, _) =>
        {
            if (readAxis is null || axisCombo.SelectedItem is not ChartErrorBarAxisDirection next || next == axis)
                return;
            drafts[axis] = (current, showCheck.IsChecked, kindCombo.SelectedItem, directionCombo.SelectedItem,
                valueBox.Text, plusRange.Text, minusRange.Text, endCapsCheck.IsChecked);
            var draft = drafts.TryGetValue(next, out var saved) ? saved : default;
            current = drafts.ContainsKey(next) ? draft.Original : readAxis(next);
            axis = next;
            changingAxis = true;
            if (!axisAmounts.TryGetValue(next, out var nextAmounts))
                axisAmounts[next] = nextAmounts = new Dictionary<ChartErrorBarKind, string>();
            amounts = nextAmounts;
            valueBox.Text = drafts.ContainsKey(next) ? draft.Value : current.Value.ToString(CultureInfo.InvariantCulture);
            kindCombo.SelectedItem = drafts.ContainsKey(next) ? draft.Kind : kindChoices.First(c => c.Kind == current.Kind);
            directionCombo.SelectedItem = drafts.ContainsKey(next) ? draft.Direction : directionChoices.First(c => c.Direction == current.Direction);
            showCheck.IsChecked = drafts.ContainsKey(next) ? draft.Show : current.ShowErrorBars;
            endCapsCheck.IsChecked = drafts.ContainsKey(next) ? draft.Caps : current.EndCaps;
            plusRange.Text = drafts.ContainsKey(next) ? draft.Plus : current.Ranges?.PlusFormula ?? "";
            minusRange.Text = drafts.ContainsKey(next) ? draft.Minus : current.Ranges?.MinusFormula ?? "";
            selectedKind = (kindCombo.SelectedItem as ChartErrorBarKindChoice)?.Kind ?? current.Kind;
            amounts[selectedKind] = valueBox.Text ?? "";
            changingAxis = false;
            UpdateRangeVisibility();
        };

        var dialog = NewChartDialog(UiText.Get("ChartErrorBars_Title"), "ChartErrorBarsDialog", showCheck);
        AttachDialogRangePicker(dialog, plusPicker, plusRange, "range.chart-error-bars.plus");
        AttachDialogRangePicker(dialog, minusPicker, minusRange, "range.chart-error-bars.minus");

        static string? Formula(string? text)
        {
            var value = text?.Trim().TrimStart('=');
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        bool ValidRange(string? formula) => formula is not null && !formula.Contains(',') &&
            FreeX.App.Services.WorkbookReferenceNavigator.TryParseReferenceRange(formula, _session.ActiveSheet.Id,
                name => _session.Workbook.GetSheet(name)?.Id, _session.Workbook.NamedRanges,
                (name, sheet) => _session.Workbook.TryGetNamedRange(name, sheet, out var range) ? range : null,
                out var reference) &&
            (reference.Start.Row == reference.End.Row || reference.Start.Col == reference.End.Col);

        bool TryReadDraft(bool? show, object? kindItem, object? directionItem, string? value, string? plusText,
            string? minusText, bool? caps, ChartErrorBarsInput original, out ChartErrorBarsInput input)
        {
            var kind = (kindItem as ChartErrorBarKindChoice)?.Kind ?? ChartErrorBarKind.StandardError;
            var direction = (directionItem as ChartErrorBarDirectionChoice)?.Direction ?? ChartErrorBarDirection.Both;
            if (!ChartErrorBarsPlanner.TryParseDialogInput(show == true, kind, direction,
                kind is ChartErrorBarKind.Custom or ChartErrorBarKind.StandardError
                    ? original.Value.ToString(CultureInfo.InvariantCulture) : value,
                caps == true, out input, out _))
                return false;
            if (kind != ChartErrorBarKind.Custom)
            {
                input = input with { Ranges = original.Ranges };
                return true;
            }
            var plus = Formula(plusText);
            var minus = Formula(minusText);
            if ((direction != ChartErrorBarDirection.Minus && !ValidRange(plus)) ||
                (direction == ChartErrorBarDirection.Minus && !ValidRange(minus)) ||
                (plus is not null && !ValidRange(plus)) || (minus is not null && !ValidRange(minus)))
                return false;
            var old = original.Ranges;
            input = input with { Ranges = new ChartErrorBarRanges(plus, minus,
                plus == old?.PlusFormula ? old?.PlusCacheXml : null,
                minus == old?.MinusFormula ? old?.MinusCacheXml : null) };
            return true;
        }

        var (okButton, cancelButton, buttonRow) = CreateChartDialogButtons("ChartErrorBars");
        okButton.Click += (_, _) => RunGuarded(async () =>
        {
            if (!TryReadDraft(showCheck.IsChecked, kindCombo.SelectedItem, directionCombo.SelectedItem,
                    valueBox.Text, plusRange.Text, minusRange.Text, endCapsCheck.IsChecked, current, out var input))
            {
                var message = (kindCombo.SelectedItem as ChartErrorBarKindChoice)?.Kind == ChartErrorBarKind.Custom
                    ? UiText.Get("ChartErrorBars_InvalidRangeMessage")
                    : ChartValidationPresentationPlanner.Describe(ChartErrorBarsParseIssue.Value).Message.Resolve(UiText.Get, UiText.Format);
                RefreshShell(message);
                await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, message, dialog.Title ?? "");
                AvaloniaCompactDialogChrome.FocusAndSelect(
                    (kindCombo.SelectedItem as ChartErrorBarKindChoice)?.Kind == ChartErrorBarKind.Custom ? plusRange : valueBox);
                return;
            }

            var edits = new Dictionary<ChartErrorBarAxisDirection, ChartErrorBarsInput>();
            foreach (var (draftAxis, draft) in drafts)
            {
                if (draftAxis == axis)
                    continue;
                if (!TryReadDraft(draft.Show, draft.Kind, draft.Direction, draft.Value, draft.Plus, draft.Minus,
                        draft.Caps, draft.Original, out var draftInput))
                {
                    axisCombo.SelectedItem = draftAxis;
                    await AvaloniaUserMessageDialog.ShowWarningAsync(dialog,
                        UiText.Get("ChartErrorBars_InvalidRangeMessage"), dialog.Title ?? "");
                    return;
                }
                if (draftInput != draft.Original)
                    edits[draftAxis] = draftInput;
            }
            edits[axis] = input;
            dialog.Close(edits);
        });
        cancelButton.Click += (_, _) => dialog.Close((Dictionary<ChartErrorBarAxisDirection, ChartErrorBarsInput>?)null);

        var amountPanel = ApplyWpfChartFieldMetrics(new StackPanel
        {
            Children =
            {
                showCheck,
                axisLabel, axisCombo,
                MakeErrorBarsDescriptorLabel(ChartErrorBarsDialogFieldId.Kind),
                kindCombo,
                MakeErrorBarsDescriptorLabel(ChartErrorBarsDialogFieldId.Direction),
                directionCombo,
                valueLabel,
                valueBox,
                plusLabel, plusRow,
                minusLabel, minusRow,
                endCapsCheck,
            },
        });

        // WPF ChartErrorBarsDialog is 360 wide; its 290 height is shorter than the group plus the button
        // row, so the Avalonia height follows the content.
        HostChartDialogContent(
            dialog,
            360,
            MakeErrorBarsDescriptorGroup(ChartErrorBarsPlanner.GetErrorAmountSection(), amountPanel),
            buttonRow);

        return await dialog.ShowDialog<Dictionary<ChartErrorBarAxisDirection, ChartErrorBarsInput>?>(this);

        static ChartErrorBarsDialogFieldDescriptor ErrorBarsField(ChartErrorBarsDialogFieldId fieldId) =>
            ChartErrorBarsPlanner.GetDialogField(fieldId);

        static string ErrorBarsFieldLabel(ChartErrorBarsDialogFieldId fieldId) =>
            StripDisplayMnemonic(UiText.Get(ErrorBarsField(fieldId).LabelResourceKey));

        static void ApplyErrorBarsDescriptorAutomation(Control control, ChartErrorBarsDialogFieldId fieldId)
        {
            var descriptor = ErrorBarsField(fieldId);
            AutomationProperties.SetName(
                control,
                StripDisplayMnemonic(UiText.Get(descriptor.AutomationNameResourceKey ?? descriptor.LabelResourceKey)));
            AutomationProperties.SetAutomationId(control, descriptor.AutomationId);
            if (descriptor.HelpResourceKey is { } helpKey)
                AutomationProperties.SetHelpText(control, UiText.Get(helpKey));
        }

        static CheckBox MakeErrorBarsDescriptorCheck(ChartErrorBarsDialogFieldId fieldId, bool isChecked)
        {
            var checkBox = CreateChartCheckBox(ErrorBarsFieldLabel(fieldId), isChecked);
            ApplyErrorBarsDescriptorAutomation(checkBox, fieldId);
            return checkBox;
        }

        static TextBlock MakeErrorBarsDescriptorLabel(ChartErrorBarsDialogFieldId fieldId) =>
            new()
            {
                Text = ErrorBarsFieldLabel(fieldId),
                FontSize = 12,
            };

        TextBox MakeErrorBarsDescriptorNumberBox(ChartErrorBarsDialogFieldId fieldId, string text)
        {
            var box = CreateChartTextBox(text, 260);
            ApplyErrorBarsDescriptorAutomation(box, fieldId);
            return box;
        }

        static GroupBox MakeErrorBarsDescriptorGroup(ChartErrorBarsDialogSectionDescriptor section, Control content) =>
            CreateChartDialogGroupBox(UiText.Get(section.HeaderResourceKey), content);
    }

    // ---- Shared dialog plumbing -----------------------------------------------------------------------

    private static AvaloniaCompactDialogChromeStyle ChartDialogChromeStyle => new(FormulaBarFontFamily);

    private static void ApplyChartButtonChrome(Button button, double width, bool isDefault = false)
    {
        button.Width = width;
        AvaloniaCompactDialogChrome.ApplyButton(button, ChartDialogChromeStyle, width, isDefault);
    }

    private static void ApplyChartTextBoxChrome(TextBox textBox) =>
        AvaloniaCompactDialogChrome.ApplyTextBox(textBox, ChartDialogChromeStyle);

    private static void ApplyChartComboBoxChrome(ComboBox comboBox) =>
        AvaloniaCompactDialogChrome.ApplyComboBox(comboBox, ChartDialogChromeStyle);

    private static void ApplyChartCheckBoxChrome(CheckBox checkBox) =>
        AvaloniaCompactDialogChrome.ApplyCheckBox(checkBox, ChartDialogChromeStyle);

    private static void ApplyChartRadioButtonChrome(RadioButton radioButton) =>
        AvaloniaCompactDialogChrome.ApplyRadioButton(radioButton, ChartDialogChromeStyle);

    private static Button CreateChartButton(object? content, double width, bool isDefault = false)
    {
        var button = new Button
        {
            Content = content,
            Width = width,
            IsDefault = isDefault,
        };
        ApplyChartButtonChrome(button, width, isDefault);
        // WPF DialogReferencePicker.CreateButton: a 28px glyph button on the native 1px padding. The
        // compact 12px side padding leaves two pixels for the glyph and clips the ellipsis to a dot.
        if (width <= ChartColorPickerButtonWidth)
            button.Padding = new Thickness(1, button.Padding.Top, 1, button.Padding.Bottom);
        return button;
    }

    private static TextBox CreateChartTextBox(string text, double width, string? placeholderText = null)
    {
        var textBox = new TextBox
        {
            Text = text,
            Width = width,
            PlaceholderText = placeholderText,
        };
        ApplyChartTextBoxChrome(textBox);
        return textBox;
    }

    private static ComboBox CreateChartComboBox(double width, System.Collections.IEnumerable? itemsSource = null)
    {
        var comboBox = new ComboBox
        {
            Width = width,
            ItemsSource = itemsSource,
        };
        ApplyChartComboBoxChrome(comboBox);
        return comboBox;
    }

    private static CheckBox CreateChartCheckBox(object? content, bool isChecked)
    {
        var checkBox = new CheckBox
        {
            Content = content,
            IsChecked = isChecked,
        };
        ApplyChartCheckBoxChrome(checkBox);
        return checkBox;
    }

    private static RadioButton CreateChartRadioButton(object? content, string groupName, bool isChecked)
    {
        var radioButton = new RadioButton
        {
            Content = content,
            GroupName = groupName,
            IsChecked = isChecked,
            MinHeight = 20,
            MaxHeight = 20,
        };
        ApplyChartRadioButtonChrome(radioButton);
        return radioButton;
    }

    private static Window NewChartDialog(string title, string automationId, Control? initialFocus = null)
    {
        var dialog = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            Background = Brushes.White,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        AutomationProperties.SetAutomationId(dialog, automationId);
        if (initialFocus is not null)
            ConfigureChartDialogKeyboardLifecycle(dialog, initialFocus);
        return dialog;
    }

    // ---- WPF chart dialog layout metrics ---------------------------------------------------------------
    // The WPF chart dialogs are all built from ChartDialogHelpers: a 16px root margin, group boxes with
    // 10px padding and a 10px bottom gap, a label 3px below the previous row and 4px above its editor,
    // editors that stretch across the group and leave 8px below, check boxes on a 22px pitch, grey
    // inline help with 6px below, and a right-aligned button row of 76px buttons with no margin of its
    // own (the gap above it is the bottom margin of whatever precedes it).

    private const double ChartDialogMargin = 16;
    private const double ChartDialogScrollButtonGap = 8;
    private const string ChartDialogInlineHelpClass = "chart-dialog-inline-help";

    /// <summary>WPF <c>SystemColors.GrayTextBrush</c>, used by <c>ChartDialogHelpers.CreateInlineHelp</c>.</summary>
    private static IBrush ChartDialogHelpBrush => Brush(109, 109, 109);

    private static TextBlock CreateChartDialogInlineHelp(string text)
    {
        var help = new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontFamily = FormulaBarFontFamily,
            TextWrapping = TextWrapping.Wrap,
            Foreground = ChartDialogHelpBrush,
            Margin = new Thickness(0, 0, 0, 6),
        };
        help.Classes.Add(ChartDialogInlineHelpClass);
        return help;
    }

    /// <summary>
    /// Applies the WPF <c>ChartDialogHelpers</c> row metrics to a section stack: labels sit 3px below the
    /// previous row and 4px above their editor, editors stretch across the section with 8px below, and
    /// check boxes keep the WPF 22px pitch. Inline help keeps its own margin.
    /// </summary>
    private static StackPanel ApplyWpfChartFieldMetrics(StackPanel stack)
    {
        stack.Spacing = 0;
        foreach (var child in stack.Children)
        {
            switch (child)
            {
                case TextBlock help when help.Classes.Contains(ChartDialogInlineHelpClass):
                    break;
                case TextBlock label:
                    label.Margin = new Thickness(0, 3, 0, 4);
                    break;
                case CheckBox checkBox:
                    checkBox.MinHeight = 20;
                    checkBox.MaxHeight = 20;
                    checkBox.Margin = new Thickness(0, 0, 0, 2);
                    break;
                default:
                    child.Width = double.NaN;
                    child.MinWidth = 0;
                    child.HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch;
                    child.Margin = new Thickness(0, 0, 0, 8);
                    if (child is Button colorButton)
                        colorButton.HorizontalContentAlignment = global::Avalonia.Layout.HorizontalAlignment.Left;
                    break;
            }
        }

        return stack;
    }

    /// <summary>
    /// Lets labels built without an explicit font inherit the dialog font, as they do from a WPF window,
    /// so they match the compact controls beside them.
    /// </summary>
    private static void ApplyChartDialogTypography(Window dialog)
    {
        dialog.FontFamily = FormulaBarFontFamily;
        dialog.FontSize = 12;
    }

    private static GroupBox CreateChartDialogGroupBox(string header, Control content)
    {
        var groupBox = new GroupBox
        {
            Header = StripDisplayMnemonic(header),
            Content = content,
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 0, 10),
        };
        AvaloniaCompactDialogChrome.ApplyGroupBox(groupBox, ChartDialogChromeStyle);
        return groupBox;
    }

    /// <summary>
    /// Hosts a chart dialog body above its button row with the WPF dialog's 16px margin and outer width.
    /// WPF sizes are outer sizes, so a height loses the caption/frame. The compact Avalonia controls are a
    /// few pixels taller than their WPF counterparts, so the height follows the content unless
    /// <paramref name="fixedWpfHeight"/> (content is shorter than the WPF window) or
    /// <paramref name="scrollWpfHeight"/> (content is taller: the body scrolls inside the WPF height) is given.
    /// </summary>
    private static void HostChartDialogContent(
        Window dialog,
        double wpfWidth,
        Control body,
        Control buttonRow,
        double? scrollWpfHeight = null,
        double? fixedWpfHeight = null)
    {
        dialog.Width = wpfWidth;
        dialog.MinWidth = wpfWidth;
        dialog.MaxWidth = wpfWidth;

        if (scrollWpfHeight is { } scrollHeight)
        {
            // WPF DialogSizing turns the dialog's Height into a MinHeight and grows the window to its
            // content (up to 92% of the work area), so every group is visible; only past that cap does the
            // body scroll above the button row.
            buttonRow.Margin = new Thickness(0, ChartDialogScrollButtonGap, 0, 0);
            DockPanel.SetDock(buttonRow, Dock.Bottom);
            var scrollViewer = new ScrollViewer
            {
                HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = body,
            };
            ApplyWpfContentHeightSizing(dialog, scrollHeight);
            dialog.Content = new DockPanel
            {
                Margin = new Thickness(ChartDialogMargin),
                LastChildFill = true,
                Children = { buttonRow, scrollViewer },
            };
            ApplyChartDialogTypography(dialog);
            return;
        }

        var bodyHost = body;
        if (fixedWpfHeight is { } fixedHeight)
        {
            var clientHeight = fixedHeight - WpfNoResizeClientFrameHeight;
            dialog.SizeToContent = SizeToContent.Manual;
            dialog.Height = clientHeight;
            dialog.MinHeight = clientHeight;
            dialog.MaxHeight = clientHeight;
        }
        else
        {
            dialog.SizeToContent = SizeToContent.Height;
        }

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(ChartDialogMargin),
            Spacing = 0,
            Children = { bodyHost, buttonRow },
        };
        ApplyChartDialogTypography(dialog);
    }

    /// <summary>Fraction of the work area WPF <c>DialogSizing</c> lets a content-sized dialog fill.</summary>
    internal const double WpfDialogWorkAreaFillRatio = 0.92;

    /// <summary>
    /// Mirrors Free.Shared.Shell DialogSizing.ApplyContentHeight: the WPF outer Height becomes the minimum,
    /// the window grows to its content and stops at 92% of the work area (Avalonia heights are client
    /// sizes, so the Windows frame comes off both).
    /// </summary>
    private static void ApplyWpfContentHeightSizing(Window dialog, double wpfOuterHeight)
    {
        var screen = (global::Avalonia.Application.Current?.ApplicationLifetime
                as global::Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)
            ?.MainWindow?.Screens?.Primary;
        var maxHeight = screen is null
            ? double.PositiveInfinity
            : Math.Floor(screen.WorkingArea.Height / Math.Max(screen.Scaling, 1) * WpfDialogWorkAreaFillRatio)
                - WpfNoResizeClientFrameHeight;
        var minHeight = Math.Min(wpfOuterHeight - WpfNoResizeClientFrameHeight, maxHeight);
        dialog.SizeToContent = SizeToContent.Height;
        dialog.MinHeight = minHeight;
        dialog.MaxHeight = maxHeight;
    }

    private static (Button Ok, Button Cancel, StackPanel Row) CreateChartDialogButtons(
        string idPrefix,
        double buttonWidth = ChartTypeChangePlanner.PickerButtonWidth)
    {
        var okButton = CreateChartButton(UiText.Get("Common_Ok"), buttonWidth, isDefault: true);
        AutomationProperties.SetName(okButton, UiText.CreateAutomationName(UiText.Get("Common_Ok")));
        AutomationProperties.SetAutomationId(okButton, $"{idPrefix}OkButton");
        var cancelButton = CreateChartButton(UiText.Get("Common_Cancel"), buttonWidth);
        cancelButton.IsCancel = true;
        AutomationProperties.SetName(cancelButton, UiText.CreateAutomationName(UiText.Get("Common_Cancel")));
        AutomationProperties.SetAutomationId(cancelButton, $"{idPrefix}CancelButton");
        // WPF InsertChartDialog.CreateButtonRow: 76px buttons, 8px apart, no row margin.
        var row = CreateChartDialogActionRow([okButton, cancelButton]);
        return (okButton, cancelButton, row);
    }

    private static StackPanel CreateChartDialogActionRow(IReadOnlyList<Control> controls, Thickness margin = default) =>
        AvaloniaCompactDialogChrome.CreateActionRow(controls, margin);

    private static string FormatNullableDouble(double? value) =>
        value is { } v ? v.ToString(CultureInfo.CurrentCulture) : string.Empty;

    /// <summary>
    /// A chart color field as WPF <c>ChartDialogHelpers.AddColorText</c> builds it: a 28px picker button
    /// docked left of a text box that holds a hex color or the no-color keyword. The text box is the
    /// value the planner parses, so a typed color and a picked color take the same path.
    /// </summary>
    private sealed record ChartColorEditor(Button Picker, TextBox Box, Grid Row)
    {
        public string Text => Box.Text ?? string.Empty;

        /// <summary>The typed color, or null when the text is the no-color keyword or not a color.</summary>
        public CellColor? Color => ParseChartColorText(Box.Text);

        public void Load(CellColor? color) => Box.Text = FormatOptionalColorText(color);
    }

    /// <summary>
    /// Builds a <see cref="ChartColorEditor"/>. The picker keeps the field descriptor's automation id
    /// (the id the color button always had); the text box takes the id derived by
    /// <see cref="ChartColorTextBoxAutomationId"/>. The picker opens the shared color picker with its
    /// no-color button and writes the choice back into the text box.
    /// </summary>
    private ChartColorEditor CreateChartColorEditor(string label, string automationId, CellColor? color) =>
        CreateChartColorEditor(CreateChartButton("...", ChartColorPickerButtonWidth), label, automationId, color);

    /// <summary>Builds the editor around a picker button the calling dialog made through the chart factory.</summary>
    private ChartColorEditor CreateChartColorEditor(Button picker, string label, string automationId, CellColor? color)
    {
        picker.Margin = new Thickness(0, 0, 6, 0);
        AutomationProperties.SetName(
            picker,
            UiText.Format("ChartDialog_PickColorAutomationName", UiText.CreateAutomationName(label)));
        AutomationProperties.SetAutomationId(picker, automationId);

        var box = CreateChartTextBox(FormatOptionalColorText(color), ChartColorPickerButtonWidth);
        box.Width = double.NaN;
        box.HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch;
        AutomationProperties.SetName(box, label);
        AutomationProperties.SetAutomationId(box, ChartColorTextBoxAutomationId(automationId));
        Grid.SetColumn(box, 1);

        picker.Click += (_, _) => RunGuarded(async () =>
        {
            var choice = await ShowColorPickerDialogAsync(label, ParseChartColorText(box.Text), allowNoColor: true);
            if (choice is not { } picked)
                return;

            box.Text = FormatOptionalColorText(picked.Color);
        });

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Children = { picker, box },
        };
        return new ChartColorEditor(picker, box, row);
    }

    private const double ChartColorPickerButtonWidth = 28;

    /// <summary>The automation id of a color field's text box: the picker id with a text-box suffix.</summary>
    private static string ChartColorTextBoxAutomationId(string pickerAutomationId) =>
        (pickerAutomationId.EndsWith("Button", StringComparison.Ordinal)
            ? pickerAutomationId[..^"Button".Length]
            : pickerAutomationId) + "TextBox";

    private static CellColor? ParseChartColorText(string? text) =>
        ColorInputParser.TryParseOptionalHexColor(text ?? string.Empty, out var color) ? color : null;

    private static string FormatOptionalColorText(CellColor? color) =>
        color is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : "none";

}
