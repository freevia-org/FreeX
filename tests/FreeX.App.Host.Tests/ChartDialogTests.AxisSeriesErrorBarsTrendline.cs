using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using FreeX.App.Presentation.Charts.Editing;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed partial class ChartDialogTests
{
    [Fact]
    public void ChartTrendlineOptionsDialog_ReturnsCanonicalInputThatBuildsLayoutOptions()
    {
        var result = ChartTrendlineOptionsDialog.CreateResult(
            showTrendline: true,
            type: ChartTrendlineType.Polynomial,
            period: 4,
            order: 5,
            showEquation: true,
            showRSquared: true,
            color: new CellColor(80, 90, 100),
            thickness: 2.25,
            dashStyle: ChartLineDashStyle.Dot);

        ChartTrendlinePlanner.Plan(result).Should().Be(new ChartLayoutOptions(
            ShowLinearTrendline: true,
            TrendlineType: ChartTrendlineType.Polynomial,
            TrendlinePeriod: 4,
            TrendlineOrder: 5,
            ShowTrendlineEquation: true,
            ShowTrendlineRSquared: true,
            TrendlineColor: new CellColor(80, 90, 100),
            TrendlineThickness: 2.25,
            TrendlineDashStyle: ChartLineDashStyle.Dot));
    }

    [Fact]
    public void ChartTrendlineOptionsDialog_UsesCanonicalInputWithoutRendererResultFacade()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartTrendlineOptionsDialog.cs");
        var commands = DialogSourceTestSupport.ReadHostSources("MainWindow.ChartCommands.cs");

        source.Should().Contain("public ChartTrendlineInput Result");
        source.Should().NotContain("ChartTrendlineOptionsDialogResult");
        source.Should().Contain("ChartTrendlinePlanner.Read(chart, seriesIndex)");
        source.Should().Contain("ChartTrendlinePlanner.Normalize(new ChartTrendlineInput(");
        source.Should().Contain("ChartTrendlinePlanner.GetTypeChoices()");
        source.Should().Contain("ChartTrendlinePlanner.GetDashStyleChoices()");
        source.Should().Contain("ChartTrendlinePlanner.GetDialogField(id)");
        source.Should().Contain("ChartTrendlinePlanner.GetOptionsSection()");
        source.Should().Contain("ChartTrendlinePlanner.GetLineSection()");
        source.Should().Contain("ChartTrendlinePlanner.TryParseDialogInput(");
        source.Should().NotContain("ShowLinearTrendline: ShowTrendline");
        source.Should().NotContain("TryReadIntInRange(");
        source.Should().NotContain("TryReadOptionalColor(");
        source.Should().NotContain("TryReadClampedDouble(");
        source.Should().NotContain("int.TryParse(");
        commands.Should().Contain("ChartTrendlinePlanner.Plan(dialog.Result, seriesIndex)");
    }

    [Fact]
    public void ChartTrendlineOptionsDialogOpenedFromKeyboard_FocusesShowTrendlineChoice()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartTrendlineOptionsDialog.cs");

        source.Should().Contain("Loaded += (_, _) => FocusInitialKeyboardTarget();");
        source.Should().Contain("private void FocusInitialKeyboardTarget()");
        source.Should().Contain("_showBox.Focus();");
        source.Should().Contain("Keyboard.Focus(_showBox);");
    }

    [Fact]
    public void ChartTrendlineOptionsDialogInvalidInputs_ShowOwnedWarningsAndRefocusEditors()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartTrendlineOptionsDialog.cs");

        source.Should().Contain("ChartValidationPresentationPlanner.Describe(issue)");
        source.Should().Contain("ChartTrendlineDialogFieldId.Order => _orderBox");
        source.Should().Contain("ChartTrendlineDialogFieldId.LineColor => _colorBox");
        source.Should().Contain("ChartTrendlineDialogFieldId.LineThickness => _thicknessBox");
        source.Should().Contain("presentation.Message.Resolve(UiText.Get, UiText.Format)");
        source.Should().Contain("private void ShowPlannerParseWarning(ChartTrendlineDialogParseIssue issue)");
        source.Should().Contain("DialogFocus.ShowWarningAndFocus(this, message, Title, target);");
        source.Should().Contain("private void ShowInvalidInputWarning(string message, TextBox target)");
    }

    [Fact]
    public void ChartErrorBarsDialog_ReturnsCanonicalInputThatBuildsLayoutOptions()
    {
        var result = ChartErrorBarsDialog.CreateResult(
            showErrorBars: true,
            kind: ChartErrorBarKind.FixedValue,
            direction: ChartErrorBarDirection.Minus,
            value: 7.5,
            endCaps: false);

        ChartErrorBarsPlanner.Plan(result).Should().Be(new ChartLayoutOptions(
            ShowErrorBars: true,
            ErrorBarKind: ChartErrorBarKind.FixedValue,
            ErrorBarDirection: ChartErrorBarDirection.Minus,
            ErrorBarValue: 7.5,
            ErrorBarEndCaps: false));
    }

    [Fact]
    public void ChartErrorBarsDialog_UsesCanonicalInputWithoutRendererResultFacade()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartErrorBarsDialog.cs");
        var commands = DialogSourceTestSupport.ReadHostSources("MainWindow.ChartCommands.cs");

        source.Should().Contain("public ChartErrorBarsInput Result");
        source.Should().NotContain("ChartErrorBarsDialogResult");
        source.Should().Contain("ChartErrorBarsPlanner.Read(chart, seriesIndex)");
        source.Should().Contain("ChartErrorBarsPlanner.Normalize(new ChartErrorBarsInput(");
        source.Should().Contain("ChartErrorBarsPlanner.GetKindChoices()");
        source.Should().Contain("ChartErrorBarsPlanner.GetDirectionChoices()");
        source.Should().Contain("ChartErrorBarsPlanner.GetDialogField(id)");
        source.Should().Contain("ChartErrorBarsPlanner.GetErrorAmountSection()");
        source.Should().Contain("ChartErrorBarsPlanner.TryParseDialogInput(");
        source.Should().NotContain("Enum.IsDefined");
        source.Should().NotContain("Math.Clamp");
        source.Should().NotContain("TryReadClampedDouble(");
        commands.Should().Contain("ChartErrorBarsPlanner.Plan(dialog.Result, seriesIndex)");
    }

    [Fact]
    public void ChartErrorBarsDialog_FromChart_UsesCurrentSettingsAndClampsValue()
    {
        var chart = new ChartModel
        {
            ShowErrorBars = true,
            ErrorBarKind = ChartErrorBarKind.Percentage,
            ErrorBarDirection = ChartErrorBarDirection.Plus,
            ErrorBarValue = 5000,
            ErrorBarEndCaps = false
        };

        ChartErrorBarsDialog.FromChart(chart)
            .Should()
            .Be(new ChartErrorBarsInput(
                true,
                ChartErrorBarKind.Percentage,
                ChartErrorBarDirection.Plus,
                1000,
                false));
    }

    [Fact]
    public void ChartErrorBarsDialog_ResultPreservesCustomRangesWhenOtherSettingsChange()
    {
        var chart = new ChartModel
        {
            ShowErrorBars = true,
            ErrorBarKind = ChartErrorBarKind.Custom,
            ErrorBarPlusRangeFormula = "Sheet1!$B$2:$B$4",
            ErrorBarMinusRangeFormula = "Sheet1!$C$2:$C$4",
            ErrorBarPlusRangeCacheXml = "<cache />",
        };

        var current = ChartErrorBarsDialog.FromChart(chart);
        var result = ChartErrorBarsDialog.CreateResult(
            true, current.Kind, ChartErrorBarDirection.Plus, 5000, false, current.Ranges);

        result.Value.Should().Be(1000);
        result.Direction.Should().Be(ChartErrorBarDirection.Plus);
        result.Ranges.Should().Be(new ChartErrorBarRanges(
            "Sheet1!$B$2:$B$4", "Sheet1!$C$2:$C$4", "<cache />"));
        ChartErrorBarsPlanner.Plan(result).ErrorBarRanges.Should().Be(result.Ranges);
    }

    [Fact]
    public void ChartErrorBarsDialogOpenedFromKeyboard_FocusesShowErrorBarsChoice()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartErrorBarsDialog.cs");

        source.Should().Contain("Loaded += (_, _) => FocusInitialKeyboardTarget();");
        source.Should().Contain("private void FocusInitialKeyboardTarget()");
        source.Should().Contain("_showBox.Focus();");
        source.Should().Contain("Keyboard.Focus(_showBox);");
    }

    [Fact]
    public void ChartErrorBarsDialog_ValueEditorExposesAutomationName()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartErrorBarsDialog.cs");

        source.Should().Contain("AutomationProperties.SetName(_valueBox, AutomationNameText(ChartErrorBarsDialogFieldId.Value));");
        source.Should().Contain("Field(id).AutomationNameResourceKey");
    }

    [Fact]
    public void ChartErrorBarsDialogInvalidValue_ShowsOwnedWarningAndRefocusesValueBox()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartErrorBarsDialog.cs");

        source.Should().Contain("ChartValidationPresentationPlanner.Describe(issue)");
        source.Should().Contain("presentation.Message.Resolve(UiText.Get, UiText.Format)");
        source.Should().Contain("DialogFocus.ShowWarningAndFocus(this, message, Title, target);");
        source.Should().Contain("private void ShowPlannerParseWarning(ChartErrorBarsParseIssue issue)");
        source.Should().Contain("private bool ShowInvalidInputWarning(string message, TextBox target)");
    }

    [Fact]
    public void ChartAxisFormatDialog_ReturnsSharedInputThatBuildsAxisSpecificLayoutOptions()
    {
        var yAxis = ChartAxisPlanner.Normalize(new ChartAxisInput(
            UseXAxis: false,
            Minimum: 0,
            Maximum: 100,
            MajorUnit: 10,
            MinorUnit: 5,
            LogScale: true,
            NumberFormat: ChartDataLabelNumberFormat.Number,
            ShowMajorGridlines: true,
            ShowMinorGridlines: false,
            MajorGridlineColor: new CellColor(200, 200, 200),
            MinorGridlineColor: new CellColor(220, 220, 220),
            GridlineThickness: 1.25,
            MajorTickStyle: ChartAxisTickStyle.Cross,
            MinorTickStyle: ChartAxisTickStyle.Inside,
            ShowLabels: true,
            LabelTextColor: new CellColor(1, 2, 3),
            LabelFontSize: 13,
            LabelAngle: 30,
            LineColor: new CellColor(4, 5, 6),
            LineThickness: 2));

        ChartAxisPlanner.Plan(yAxis).Should().Be(new ChartLayoutOptions(
            YAxisMinimum: 0,
            YAxisMaximum: 100,
            YAxisMajorUnit: 10,
            YAxisMinorUnit: 5,
            YAxisLogScale: true,
            YAxisNumberFormat: ChartDataLabelNumberFormat.Number,
            ShowYAxisMajorGridlines: true,
            ShowYAxisMinorGridlines: false,
            YAxisMajorGridlineColor: new CellColor(200, 200, 200),
            YAxisMinorGridlineColor: new CellColor(220, 220, 220),
            YAxisGridlineThickness: 1.25,
            YAxisMajorTickStyle: ChartAxisTickStyle.Cross,
            YAxisMinorTickStyle: ChartAxisTickStyle.Inside,
            ShowYAxisLabels: true,
            YAxisLabelTextColor: new CellColor(1, 2, 3),
            YAxisLabelFontSize: 13,
            YAxisLabelAngle: 30,
            YAxisLineColor: new CellColor(4, 5, 6),
            YAxisLineThickness: 2));
    }

    [Fact]
    public void ChartAxisFormatDialog_UsesSharedContractDefaultsAndValidation()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartAxisFormatDialog.cs");

        source.Should().Contain("public ChartAxisInput Result { get; private set; }");
        source.Should().Contain("ChartAxisPlanner.Read(chart, useXAxis, useSecondaryAxis)");
        source.Should().NotContain("public static ChartAxisInput CreateResult(");
        source.Should().NotContain("public static ChartAxisInput FromChart(");
        source.Should().Contain("ChartAxisPlanner.GetNumberFormatChoices()");
        source.Should().Contain("ChartAxisPlanner.GetTickStyleChoices()");
        source.Should().Contain("ChartAxisPlanner.GetDialogField(id)");
        source.Should().Contain("ChartAxisPlanner.GetAxisOptionsSection()");
        source.Should().Contain("ChartAxisPlanner.GetGridlinesSection()");
        source.Should().Contain("ChartAxisPlanner.GetTickMarksSection()");
        source.Should().Contain("ChartAxisPlanner.TryParseDialogInput(");
        source.Should().NotContain("TryReadNullableDouble(");
        source.Should().NotContain("TryReadOptionalColor(");
        source.Should().NotContain("TryReadPositiveDouble(");
        source.Should().NotContain("TryReadClampedDouble(");
        source.Should().NotContain("ShowPlannerValidationWarning");
        source.Should().NotContain("ClearYAxisBounds: Minimum is null && Maximum is null");
        source.Should().NotContain("ChartAxisFormatDialogResult");
    }

    [Fact]
    public void ChartAxisFormatDialog_FromChart_UsesPlannerNormalizationForDialogDefaults()
    {
        var chart = new ChartModel
        {
            YAxisMinorUnit = -2,
            YAxisGridlineThickness = 99,
            YAxisLabelFontSize = 100,
            YAxisLabelAngle = -120,
            YAxisLineThickness = 0.1,
        };

        var result = ChartAxisPlanner.Read(chart, useXAxis: false);

        result.MinorUnit.Should().BeNull();
        result.GridlineThickness.Should().Be(ChartAxisPlanner.MaxGridlineThickness);
        result.LabelFontSize.Should().Be(ChartAxisPlanner.MaxLabelFontSize);
        result.LabelAngle.Should().Be(ChartAxisPlanner.MinLabelAngle);
        result.LineThickness.Should().Be(ChartAxisPlanner.MinLineThickness);
    }

    [Fact]
    public void ChartAxisFormatDialogOpenedFromKeyboard_FocusesMinimumBox()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartAxisFormatDialog.cs");

        source.Should().Contain("Loaded += (_, _) => FocusInitialKeyboardTarget();");
        source.Should().Contain("private void FocusInitialKeyboardTarget()");
        source.Should().Contain("_minimumBox.Focus();");
        source.Should().Contain("_minimumBox.SelectAll();");
        source.Should().Contain("Keyboard.Focus(_minimumBox);");
    }

    [Fact]
    public void ChartAxisFormatDialogInvalidInputs_ShowOwnedWarningsAndRefocusEditors()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartAxisFormatDialog.cs");

        source.Should().Contain("var presentation = ChartValidationPresentationPlanner.Describe(issue);");
        source.Should().Contain("ChartAxisDialogFieldId.Maximum => _maximumBox");
        source.Should().Contain("ChartAxisDialogFieldId.MajorUnit => _majorUnitBox");
        source.Should().Contain("ChartAxisDialogFieldId.MinorUnit => _minorUnitBox");
        source.Should().Contain("ChartAxisDialogFieldId.MajorGridlineColor => _majorGridColorBox");
        source.Should().Contain("ChartAxisDialogFieldId.MinorGridlineColor => _minorGridColorBox");
        source.Should().Contain("ChartAxisDialogFieldId.GridlineThickness => _gridlineThicknessBox");
        source.Should().Contain("ChartAxisDialogFieldId.LabelTextColor => _labelColorBox");
        source.Should().Contain("ChartAxisDialogFieldId.LabelFontSize => _labelFontSizeBox");
        source.Should().Contain("ChartAxisDialogFieldId.LabelAngle => _labelAngleBox");
        source.Should().Contain("ChartAxisDialogFieldId.LineColor => _lineColorBox");
        source.Should().Contain("ChartAxisDialogFieldId.LineThickness => _lineThicknessBox");
        source.Should().Contain("presentation.Message.Resolve(UiText.Get, UiText.Format)");
        source.Should().Contain("DialogFocus.ShowWarningAndFocus(this, message, Title, target);");
        source.Should().Contain("private void ShowPlannerParseWarning(ChartAxisFormatParseIssue issue)");
        source.Should().Contain("private bool ShowInvalidInputWarning(string message, TextBox target)");
    }

    [Fact]
    public void ChartSeriesFormatDialog_ReturnsSharedInputThatReplacesSelectedSeriesFormat()
    {
        var chart = new ChartModel { Type = ChartType.Line };
        chart.SeriesFormats.Add(new ChartSeriesFormat(0, FillColor: new CellColor(1, 1, 1)));
        chart.SeriesFormats.Add(new ChartSeriesFormat(
            2,
            FillColor: new CellColor(2, 2, 2),
            StrokeThemeColor: new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1),
            NoLine: true));
        var result = ChartSeriesFormatPlanner.Normalize(new ChartSeriesFormatInput(
            SeriesIndex: 2,
            FillColor: new CellColor(10, 20, 30),
            StrokeColor: new CellColor(40, 50, 60),
            StrokeThickness: 2.5,
            MarkerStyle: ChartMarkerStyle.Diamond,
            MarkerSize: 9,
            DashStyle: ChartLineDashStyle.Dash));

        var options = ChartSeriesFormatPlanner.Plan(chart, result);

        options.SeriesFormats.Should().NotBeNull();
        options.SeriesFormats!.Should().ContainSingle(format => format.SeriesIndex == 2)
            .Which.Should().Be(new ChartSeriesFormat(
                2,
                FillColor: new CellColor(10, 20, 30),
                StrokeColor: new CellColor(40, 50, 60),
                StrokeThickness: 2.5,
                DashStyle: ChartLineDashStyle.Dash,
                MarkerStyle: ChartMarkerStyle.Diamond,
                MarkerSize: 9));
        // An explicit line colour turns the series' line back on (NoLine was true).
        options.SeriesFormats.Should().ContainSingle(format => format.SeriesIndex == 0);
    }

    [Fact]
    public void ChartSeriesFormatDialog_NullDashStyleClearsDashThroughSharedPlanner()
    {
        var chart = new ChartModel { Type = ChartType.Line };
        chart.SeriesFormats.Add(new ChartSeriesFormat(0, DashStyle: ChartLineDashStyle.Dash));

        var result = ChartSeriesFormatPlanner.Normalize(new ChartSeriesFormatInput(
            SeriesIndex: 0,
            FillColor: null,
            StrokeColor: null,
            StrokeThickness: null,
            MarkerStyle: null,
            MarkerSize: null,
            DashStyle: null));

        ChartSeriesFormatPlanner.Plan(chart, result).SeriesFormats.Should().ContainSingle(format => format.SeriesIndex == 0)
            .Which.DashStyle.Should().BeNull();
    }

    [Fact]
    public void ChartSeriesFormatDialog_SwitchingSeriesLoadsItsFormatAndKeepsRawDrafts()
    {
        StaTestRunner.Run(() =>
        {
            var sheet = new SheetId(Guid.NewGuid());
            var chart = new ChartModel
            {
                Type = ChartType.Line,
                FirstColIsCategories = true,
                DataRange = new GridRange(new CellAddress(sheet, 1, 1), new CellAddress(sheet, 4, 3))
            };
            chart.SeriesFormats.Add(new ChartSeriesFormat(0, FillColor: new CellColor(1, 2, 3)));
            chart.SeriesFormats.Add(new ChartSeriesFormat(1, FillColor: new CellColor(4, 5, 6)));
            var dialog = new ChartSeriesFormatDialog(chart, ChartSeriesFormatPlanner.GetSeriesCount(chart), 1);
            try
            {
                var selector = WpfTestTree.FindLogicalDescendants<ComboBox>(dialog)
                    .Single(control => AutomationProperties.GetAutomationId(control) == "ChartSeriesFormatSeriesCombo");
                var fill = WpfTestTree.FindLogicalDescendants<TextBox>(dialog)
                    .Single(control => AutomationProperties.GetAutomationId(control) == "ChartSeriesFormatFillButton");
                selector.SelectedIndex.Should().Be(1);
                fill.Text.Should().Be("#040506");
                fill.Text = "invalid draft";
                selector.SelectedIndex = 0;
                fill.Text.Should().Be("#010203");
                selector.SelectedIndex = 1;
                fill.Text.Should().Be("invalid draft");
                chart.SeriesFormats[1].FillColor.Should().Be(new CellColor(4, 5, 6));
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void ChartSeriesFormatDialog_UsesSharedContractAndPlanner()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartSeriesFormatDialog.cs");

        source.Should().Contain("public IReadOnlyList<ChartSeriesFormatEdit> Edits { get; private set; }");
        source.Should().Contain("ChartSeriesFormatPlanner.ReadDefault(chart)");
        source.Should().NotContain("public static ChartSeriesFormatInput CreateResult(");
        source.Should().NotContain("public static ChartSeriesFormatInput FromChart(");
        source.Should().Contain("ChartSeriesFormatPlanner.GetDashStyleChoices()");
        source.Should().Contain("ChartSeriesFormatPlanner.GetMarkerStyleChoices()");
        source.Should().Contain("ChartSeriesFormatPlanner.GetDialogField(id)");
        source.Should().Contain("ChartSeriesFormatPlanner.GetSeriesOptionsSection()");
        source.Should().Contain("ChartSeriesFormatPlanner.GetFillLineSection()");
        source.Should().Contain("ChartSeriesFormatPlanner.TryParseDialogInput(");
        source.Should().NotContain("IndexOfSeriesFormat");
        source.Should().NotContain("TryReadOptionalColor(");
        source.Should().NotContain("TryReadNullablePositiveDouble(");
        source.Should().NotContain("ChartSeriesFormatDialogResult");
    }

    [Fact]
    public void ChartSeriesFormatDialogOpenedFromKeyboard_FocusesSeriesSelector()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartSeriesFormatDialog.cs");

        source.Should().Contain("Loaded += (_, _) => FocusInitialKeyboardTarget();");
        source.Should().Contain("private void FocusInitialKeyboardTarget()");
        source.Should().Contain("_seriesBox.Focus();");
        source.Should().Contain("Keyboard.Focus(_seriesBox);");
    }

    [Fact]
    public void ChartSeriesColorCommand_UsesTheFullSeriesFormatDialog()
    {
        var source = DialogSourceTestSupport.ReadHostSources("MainWindow.ChartCommands.cs");
        var handlerStart = source.IndexOf("private void ChartSeriesColorBtn_Click", StringComparison.Ordinal);
        handlerStart.Should().BeGreaterThanOrEqualTo(0);
        var nextHandler = source.IndexOf("private void ", handlerStart + 1, StringComparison.Ordinal);
        var handler = source[handlerStart..(nextHandler >= 0 ? nextHandler : source.Length)];

        handler.Should().Contain("ShowChartSeriesFormatDialog();");
        handler.Should().NotContain("ShowMoreColorsDialogAsync");
    }

    [Fact]
    public void ChartSeriesFormatDialogInvalidInputs_ShowOwnedWarningsAndRefocusEditors()
    {
        var source = DialogSourceTestSupport.ReadHostSources("ChartSeriesFormatDialog.cs");

        source.Should().Contain("var presentation = ChartValidationPresentationPlanner.Describe(issue);");
        source.Should().Contain("ChartSeriesFormatDialogFieldId.StrokeColor => _strokeBox");
        source.Should().Contain("ChartSeriesFormatDialogFieldId.StrokeThickness => _strokeThicknessBox");
        source.Should().Contain("ChartSeriesFormatDialogFieldId.MarkerSize => _markerSizeBox");
        source.Should().Contain("presentation.Message.Resolve(UiText.Get, UiText.Format)");
        source.Should().Contain("DialogFocus.ShowWarningAndFocus(this, message, Title, target);");
        source.Should().Contain("private void ShowPlannerParseWarning(ChartSeriesFormatParseIssue issue)");
        source.Should().Contain("private bool ShowInvalidInputWarning(string message, TextBox target)");
    }

}
