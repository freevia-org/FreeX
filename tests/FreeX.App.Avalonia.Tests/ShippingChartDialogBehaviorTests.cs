extern alias ProductionAvalonia;

using System.Collections;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Natural acceptance/cancellation of shipping chart editors, not capture dialog facsimiles.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingChartDialogBehaviorTests
{
    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ErrorBars_InvalidAmount_WarnsWithoutMutation_AndCanBeCorrectedInTheSameEditor(bool perSeries) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("error", perSeries);
        ConfigureErrorBars(dialog, perSeries);
        var amount = Find<TextBox>(dialog, "ChartErrorBarsValueBox");
        amount.Text = "not-a-number";
        Click(dialog, "ChartErrorBarsOkButton");
        await DismissWarningAndAssertFocusAsync(f, dialog, amount, "ChartErrorBars_InvalidValueMessage", before);
        ConfigureErrorBars(dialog, perSeries);
        Click(dialog, "ChartErrorBarsOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart => AssertErrorBars(chart, perSeries));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ErrorBars_CancelDiscardsAllEditedFieldsAndHistory(bool perSeries) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("error", perSeries);
        ConfigureErrorBars(dialog, perSeries);
        Click(dialog, "ChartErrorBarsCancelButton");
        await f.AwaitClosedAsync();
        f.AssertUnchanged(before);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ErrorBars_AcceptUpdatesOnlyIntendedSeries_AndSurvivesHistoryAndXlsx(bool perSeries) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("error", perSeries);
        ConfigureErrorBars(dialog, perSeries);
        Click(dialog, "ChartErrorBarsOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart => AssertErrorBars(chart, perSeries));
    });

    [Theory]
    [InlineData(true, "ChartAxisMinimumBox", "not-a-number", "ChartAxisFormat_InvalidMinimumMessage")]
    [InlineData(false, "ChartAxisMaximumBox", "0", "ChartAxisFormat_InvalidMaximumMessage")]
    [InlineData(true, "ChartAxisMajorUnitBox", "0", "ChartAxisFormat_InvalidMajorUnitMessage")]
    [InlineData(false, "ChartAxisMinorUnitBox", "-1", "ChartAxisFormat_InvalidMinorUnitMessage")]
    [InlineData(true, "ChartAxisMajorGridlineColorBoxTextBox", "invalid", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(false, "ChartAxisMinorGridlineColorBoxTextBox", "invalid", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(true, "ChartAxisGridlineWidthBox", "0", "ChartAxisFormat_InvalidGridlineWidthMessage")]
    [InlineData(false, "ChartAxisLabelColorBoxTextBox", "invalid", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(true, "ChartAxisLabelFontSizeBox", "not-a-number", "ChartAxisFormat_InvalidLabelFontSizeMessage")]
    [InlineData(false, "ChartAxisLabelAngleBox", "not-a-number", "ChartAxisFormat_InvalidLabelAngleMessage")]
    [InlineData(true, "ChartAxisLineColorBoxTextBox", "invalid", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(false, "ChartAxisLineWidthBox", "not-a-number", "ChartAxisFormat_InvalidAxisLineWidthMessage")]
    public Task Axis_InvalidField_WarnsAndSelectsTheWpfTarget_ThenAcceptsCorrection(
        bool useXAxis, string inputId, string invalid, string messageKey) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync(useXAxis ? "x" : "y");
        ConfigureAxis(dialog);
        var input = Find<TextBox>(dialog, inputId);
        input.Text = invalid;
        Click(dialog, "ChartAxisFormatOkButton");
        await DismissWarningAndAssertFocusAsync(f, dialog, input, messageKey, before);
        ConfigureAxis(dialog);
        Click(dialog, "ChartAxisFormatOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart => AssertAxis(chart, useXAxis));
    }, useXAxis ? ChartType.Scatter : ChartType.Column);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Axis_CancelPreservesBothAxesChartDataAndHistory(bool useXAxis) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync(useXAxis ? "x" : "y");
        ConfigureAxis(dialog);
        Click(dialog, "ChartAxisFormatCancelButton");
        await f.AwaitClosedAsync();
        f.AssertUnchanged(before);
    }, useXAxis ? ChartType.Scatter : ChartType.Column);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Axis_AcceptPersistsBoundsTicksLabelsColorsAndUnitsThroughHistoryAndXlsx(bool useXAxis) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync(useXAxis ? "x" : "y");
        ConfigureAxis(dialog);
        Click(dialog, "ChartAxisFormatOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart => AssertAxis(chart, useXAxis));
    }, useXAxis ? ChartType.Scatter : ChartType.Column);

    [Fact]
    public Task SelectData_InvalidRange_UsesOwnedWarning_AndTheSameEditorCanApplyCorrection() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        var range = Find<TextBox>(dialog, "SelectChartDataRangeBox");
        range.Text = "not-a-range";
        Click(dialog, "SelectChartDataOkButton");
        await DismissWarningAndAssertFocusAsync(f, dialog, range, "SelectDataSource_InvalidRangeMessage", before);
        range.Text = "A1:C4";
        Click(dialog, "SelectChartDataOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart => AssertSource(chart, "C4", true, false));
    });

    [Fact]
    public Task SelectData_CancelDiscardsRangeSeriesRemovalsAndAcceptedNestedOptions() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        Find<TextBox>(dialog, "SelectChartDataRangeBox").Text = "A1:C4";
        await DrainAsync();
        var series = Find<ListBox>(dialog, "SelectChartDataSeriesList");
        series.SelectedIndex = 0;
        Click(dialog, "SelectChartDataRemoveSeriesButton");
        Click(dialog, "SelectChartDataAddSeriesButton");
        var nested = await OpenHiddenOptionsAsync(dialog);
        Find<RadioButton>(nested, "HiddenEmptyCellsZeroOption").IsChecked = true;
        Find<CheckBox>(nested, "HiddenEmptyCellsShowHiddenDataCheck").IsChecked = true;
        Click(nested, "HiddenEmptyCellsOkButton");
        await DrainAsync();
        f.AssertUnchanged(before);
        Click(dialog, "SelectChartDataCancelButton");
        await f.AwaitClosedAsync();
        f.AssertUnchanged(before);
    });

    [Fact]
    public Task SelectData_AcceptPersistsRangeAndOrientationFlagsThroughHistoryAndXlsx() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        Find<TextBox>(dialog, "SelectChartDataRangeBox").Text = "A1:C3";
        Find<CheckBox>(dialog, "SelectChartDataCategoriesCheck").IsChecked = false;
        Find<CheckBox>(dialog, "SelectChartDataSwitchRowColumnCheck").IsChecked = true;
        Click(dialog, "SelectChartDataOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart => AssertSource(chart, "C3", false, true));
    });

    [Fact]
    public Task SelectData_QueuedRemovalsReplayInOrder_AsSeparateUndoableCommands() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        var series = Find<ListBox>(dialog, "SelectChartDataSeriesList");
        series.Items.Should().HaveCount(3);
        series.SelectedIndex = 1;
        Click(dialog, "SelectChartDataRemoveSeriesButton");
        series.Items.Should().HaveCount(2);
        series.SelectedIndex = 1;
        Click(dialog, "SelectChartDataRemoveSeriesButton");
        series.Items.Should().ContainSingle();
        f.AssertUnchanged(before);
        Click(dialog, "SelectChartDataOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 2, chart =>
        {
            chart.SeriesColumnMappings.Should().ContainSingle();
            chart.SeriesColumnMappings[0].ValueColumn.Should().Be(CellAddress.Parse("B2", chart.DataRange.Start.Sheet).Col);
            chart.SeriesColumnMappings[0].SeriesXmlIndex.Should().Be(0);
        });
    });

    [Fact]
    public Task SelectData_NestedAcceptanceRemainsPendingUntilParentAcceptance_AndPersists() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        var nested = await OpenHiddenOptionsAsync(dialog);
        Find<RadioButton>(nested, "HiddenEmptyCellsConnectOption").IsChecked = true;
        Find<CheckBox>(nested, "HiddenEmptyCellsShowHiddenDataCheck").IsChecked = true;
        Click(nested, "HiddenEmptyCellsOkButton");
        await DrainAsync();
        dialog.IsVisible.Should().BeTrue();
        f.PendingOpener!.IsCompleted.Should().BeFalse();
        f.AssertUnchanged(before);
        Click(dialog, "SelectChartDataOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.BlankDisplayMode.Should().Be(ChartBlankDisplayMode.Span);
            chart.ShowDataInHiddenRowsAndColumns.Should().BeTrue();
        });
    });

    [Fact]
    public Task SelectData_NestedCancelDiscardsEditedHiddenAndEmptyCellOptions() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        var nested = await OpenHiddenOptionsAsync(dialog);
        Find<RadioButton>(nested, "HiddenEmptyCellsZeroOption").IsChecked = true;
        Find<CheckBox>(nested, "HiddenEmptyCellsShowHiddenDataCheck").IsChecked = true;
        Click(nested, "HiddenEmptyCellsCancelButton");
        await DrainAsync();
        var reopened = await OpenHiddenOptionsAsync(dialog);
        Find<RadioButton>(reopened, "HiddenEmptyCellsGapsOption").IsChecked.Should().BeTrue();
        Find<CheckBox>(reopened, "HiddenEmptyCellsShowHiddenDataCheck").IsChecked.Should().BeFalse();
        Click(reopened, "HiddenEmptyCellsCancelButton");
        await DrainAsync();
        Click(dialog, "SelectChartDataCancelButton");
        await f.AwaitClosedAsync();
        f.AssertUnchanged(before);
    });

    [Theory]
    [InlineData("error")]
    [InlineData("x")]
    public Task UnsupportedPieChart_DoesNotOpenAnEditorOrMutateTheWorkbook(string editor) => Run(async f =>
    {
        var before = f.Capture();
        await f.InvokeOpenerAsync(editor);
        f.PendingOpener!.IsCompletedSuccessfully.Should().BeTrue();
        f.Window.OwnedWindows.Should().BeEmpty();
        f.AssertUnchanged(before);
    }, ChartType.Pie);

    private static async Task DismissWarningAndAssertFocusAsync(
        ChartFixture f, Window dialog, TextBox input, string messageKey, StateSnapshot before)
    {
        await DrainAsync();
        var warning = dialog.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
        warning.Owner.Should().BeSameAs(dialog);
        warning.MessageIcon.Should().Be(UserMessageIcon.Warning);
        warning.MessageButtons.Should().Be(UserMessageButtons.Ok);
        warning.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).Should().Contain(UiText.Get(messageKey));
        dialog.IsVisible.Should().BeTrue();
        f.PendingOpener!.IsCompleted.Should().BeFalse();
        f.AssertUnchanged(before);
        warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await DrainAsync();
        dialog.OwnedWindows.Should().BeEmpty();
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(input);
        input.SelectionStart.Should().Be(0);
        input.SelectionEnd.Should().Be(input.Text!.Length);
        f.AssertUnchanged(before);
    }

    private static void ConfigureErrorBars(Window dialog, bool perSeries)
    {
        Find<CheckBox>(dialog, "ChartErrorBarsShowCheck").IsChecked = true;
        var kind = Find<ComboBox>(dialog, "ChartErrorBarsKindCombo");
        kind.SelectedItem = kind.Items.OfType<ChartErrorBarKindChoice>()
            .Single(choice => choice.Kind == (perSeries ? ChartErrorBarKind.Percentage : ChartErrorBarKind.FixedValue));
        var direction = Find<ComboBox>(dialog, "ChartErrorBarsDirectionCombo");
        direction.SelectedItem = direction.Items.OfType<ChartErrorBarDirectionChoice>()
            .Single(choice => choice.Direction == ChartErrorBarDirection.Minus);
        Find<TextBox>(dialog, "ChartErrorBarsValueBox").Text = "12.5";
        Find<CheckBox>(dialog, "ChartErrorBarsEndCapsCheck").IsChecked = false;
    }

    private static void AssertErrorBars(ChartModel chart, bool perSeries)
    {
        chart.ShowErrorBars.Should().BeTrue();
        if (perSeries)
        {
            var entry = chart.SeriesErrorBars.Should().ContainSingle().Which;
            entry.SeriesIndex.Should().Be(1);
            entry.Kind.Should().Be(ChartErrorBarKind.Percentage);
            entry.Direction.Should().Be(ChartErrorBarDirection.Minus);
            entry.Value.Should().Be(12.5);
            entry.EndCaps.Should().BeFalse();
        }
        else
        {
            chart.ErrorBarKind.Should().Be(ChartErrorBarKind.FixedValue);
            chart.ErrorBarDirection.Should().Be(ChartErrorBarDirection.Minus);
            chart.ErrorBarValue.Should().Be(12.5);
            chart.ErrorBarEndCaps.Should().BeFalse();
        }
    }

    private static void ConfigureAxis(Window dialog)
    {
        var text = new Dictionary<string, string>
        {
            ["ChartAxisMinimumBox"] = "1", ["ChartAxisMaximumBox"] = "100",
            ["ChartAxisMajorUnitBox"] = "10", ["ChartAxisMinorUnitBox"] = "2",
            [ColorTextBoxId("ChartAxisMajorGridlineColorBox")] = "#112233", [ColorTextBoxId("ChartAxisMinorGridlineColorBox")] = "#445566",
            ["ChartAxisGridlineWidthBox"] = "1.5", [ColorTextBoxId("ChartAxisLabelColorBox")] = "#778899",
            ["ChartAxisLabelFontSizeBox"] = "14", ["ChartAxisLabelAngleBox"] = "30",
            [ColorTextBoxId("ChartAxisLineColorBox")] = "#AABBCC", ["ChartAxisLineWidthBox"] = "2.5",
        };
        foreach (var (id, value) in text) Find<TextBox>(dialog, id).Text = value;
        Find<CheckBox>(dialog, "ChartAxisLogScaleCheck").IsChecked = true;
        Find<CheckBox>(dialog, "ChartAxisMajorGridlinesCheck").IsChecked = true;
        Find<CheckBox>(dialog, "ChartAxisMinorGridlinesCheck").IsChecked = true;
        Find<CheckBox>(dialog, "ChartAxisLabelsCheck").IsChecked = false;
        var format = Find<ComboBox>(dialog, "ChartAxisNumberFormatCombo");
        format.SelectedItem = format.Items.OfType<ChartAxisNumberFormatChoice>().Single(choice => choice.NumberFormat == ChartDataLabelNumberFormat.Percent);
        Find<ComboBox>(dialog, "ChartAxisMajorTickMarksCombo").SelectedItem = ChartAxisTickStyle.Inside;
        Find<ComboBox>(dialog, "ChartAxisMinorTickMarksCombo").SelectedItem = ChartAxisTickStyle.Cross;
    }

    private static void AssertAxis(ChartModel chart, bool x)
    {
        (x ? chart.XAxisMinimum : chart.YAxisMinimum).Should().Be(1);
        (x ? chart.XAxisMaximum : chart.YAxisMaximum).Should().Be(100);
        (x ? chart.XAxisMajorUnit : chart.YAxisMajorUnit).Should().Be(10);
        (x ? chart.XAxisMinorUnit : chart.YAxisMinorUnit).Should().Be(2);
        (x ? chart.XAxisLogScale : chart.YAxisLogScale).Should().BeTrue();
        (x ? chart.XAxisNumberFormat : chart.YAxisNumberFormat).Should().Be(ChartDataLabelNumberFormat.Percent);
        (x ? chart.ShowXAxisMajorGridlines : chart.ShowYAxisMajorGridlines).Should().BeTrue();
        (x ? chart.ShowXAxisMinorGridlines : chart.ShowYAxisMinorGridlines).Should().BeTrue();
        (x ? chart.XAxisMajorGridlineColor : chart.YAxisMajorGridlineColor).Should().Be(new CellColor(17, 34, 51));
        (x ? chart.XAxisMinorGridlineColor : chart.YAxisMinorGridlineColor).Should().Be(new CellColor(68, 85, 102));
        (x ? chart.XAxisGridlineThickness : chart.YAxisGridlineThickness).Should().Be(1.5);
        (x ? chart.XAxisMajorTickStyle : chart.YAxisMajorTickStyle).Should().Be(ChartAxisTickStyle.Inside);
        (x ? chart.XAxisMinorTickStyle : chart.YAxisMinorTickStyle).Should().Be(ChartAxisTickStyle.Cross);
        (x ? chart.ShowXAxisLabels : chart.ShowYAxisLabels).Should().BeFalse();
        (x ? chart.XAxisLabelTextColor : chart.YAxisLabelTextColor).Should().Be(new CellColor(119, 136, 153));
        (x ? chart.XAxisLabelFontSize : chart.YAxisLabelFontSize).Should().Be(14);
        (x ? chart.XAxisLabelAngle : chart.YAxisLabelAngle).Should().Be(30);
        (x ? chart.XAxisLineColor : chart.YAxisLineColor).Should().Be(new CellColor(170, 187, 204));
        (x ? chart.XAxisLineThickness : chart.YAxisLineThickness).Should().Be(2.5);
        (x ? chart.YAxisMinimum : chart.XAxisMinimum).Should().BeNull("the other axis must not be changed");
    }

    private static void AssertSource(ChartModel chart, string end, bool categories, bool rows)
    {
        var sheetId = chart.DataRange.Start.Sheet;
        chart.DataRange.Should().Be(new GridRange(CellAddress.Parse("A1", sheetId), CellAddress.Parse(end, sheetId)));
        chart.FirstColIsCategories.Should().Be(categories);
        chart.SeriesInRows.Should().Be(rows);
    }

    private static async Task<Window> OpenHiddenOptionsAsync(Window parent)
    {
        Click(parent, "SelectChartDataHiddenEmptyButton");
        await DrainAsync();
        var child = parent.OwnedWindows.Should().ContainSingle().Which;
        AutomationProperties.GetAutomationId(child).Should().Be("SelectChartDataHiddenEmptyDialog");
        child.Owner.Should().BeSameAs(parent);
        return child;
    }

    internal static Task Run(Func<ChartFixture, Task> test, ChartType type = ChartType.Column) => Headless.Dispatch(async () =>
    {
        typeof(ShippingMainWindow).Assembly.GetType("FreeX.App.Avalonia.OwnedDialogKeyboard", throwOnError: true)!
            .GetMethod("Install", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
        using var directory = new TestTemporaryDirectory("freex-shipping-chart-dialog-");
        var product = AppProduct.Current;
        var options = Environment.GetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable);
        var colors = Environment.GetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable);
        ShippingMainWindow? window = null;
        ChartFixture? fixture = null;
        try
        {
            var profile = Path.Combine(directory.Path, "profile");
            AppProduct.Current = new AppProductIdentity(profile, "FREEX_DIAGNOSTICS", "FreeX");
            Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, Path.Combine(profile, "options.json"));
            Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, Path.Combine(profile, "recent-colors.json"));
            RecentFilesStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent.json"));
            AppOptionsStore.StorePath.Should().Be(Path.Combine(profile, "options.json"));
            RecentColorsStore.DefaultStorePath.Should().Be(Path.Combine(profile, "recent-colors.json"));
            window = new ShippingMainWindow([]);
            window.Show();
            window.Measure(new Size(1120, 720));
            window.Arrange(new Rect(0, 0, 1120, 720));
            window.UpdateLayout();
            await DrainAsync();
            fixture = new ChartFixture(window, type);
            await test(fixture);
        }
        finally
        {
            try
            {
                if (window is not null)
                {
                    try
                    {
                        CloseOwnedWindows(window);
                        await DrainAsync();
                        if (fixture?.PendingOpener is { } pending) await pending.WaitAsync(TimeSpan.FromSeconds(5));
                    }
                    finally
                    {
                        window.AllowCloseWithoutDirtyPromptForParityCapture();
                        window.Close();
                        await DrainAsync();
                        var registry = typeof(ShippingMainWindow).GetField("WindowRegistry", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                        ((IEnumerable)registry.GetType().GetProperty("Windows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(registry)!)
                            .Cast<ShippingMainWindow>().Should().NotContain(window);
                    }
                }
            }
            finally
            {
                AppProduct.Current = product;
                Environment.SetEnvironmentVariable(AppOptionsStore.OptionsPathEnvironmentVariable, options);
                Environment.SetEnvironmentVariable(RecentColorsStore.RecentColorsPathEnvironmentVariable, colors);
            }
        }
        return true;
    }, CancellationToken.None);

    internal sealed class ChartFixture
    {
        private readonly ShippingMainWindow _window;
        private readonly Guid _chartId;
        private readonly string _untouchedCharts;
        public ChartFixture(ShippingMainWindow window, ChartType type)
        {
            _window = window;
            Session = (WorkbookSession)typeof(ShippingMainWindow).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Sheet = Session.Workbook.AddSheet("ChartDialogs");
            Sheet.SetCell(CellAddress.Parse("A1", Sheet.Id), new TextValue("Category"));
            Sheet.SetCell(CellAddress.Parse("B1", Sheet.Id), new TextValue("Sales"));
            Sheet.SetCell(CellAddress.Parse("C1", Sheet.Id), new TextValue("Costs"));
            Sheet.SetCell(CellAddress.Parse("D1", Sheet.Id), new TextValue("Margin"));
            for (var row = 2; row <= 4; row++)
            {
                Sheet.SetCell(CellAddress.Parse($"A{row}", Sheet.Id), new NumberValue(row - 1));
                Sheet.SetCell(CellAddress.Parse($"B{row}", Sheet.Id), new NumberValue(row * 10));
                Sheet.SetCell(CellAddress.Parse($"C{row}", Sheet.Id), new NumberValue(row * 5));
                Sheet.SetCell(CellAddress.Parse($"D{row}", Sheet.Id), new NumberValue(row * 2));
            }
            Sheet.SetCell(CellAddress.Parse("F5", Sheet.Id), new TextValue("untouched"));
            var chart = new ChartModel
            {
                Name = "QA target chart", Title = "QA target chart", Type = type,
                DataRange = Range(Sheet, "A1", "D4"), FirstRowIsHeader = true, FirstColIsCategories = true,
                Left = 20, Top = 20, Width = 320, Height = 240,
            };
            _chartId = chart.Id;
            Sheet.Charts.Add(chart);
            var other = Session.Workbook.AddSheet("OtherCharts");
            other.SetCell(CellAddress.Parse("A1", other.Id), new TextValue("Category"));
            other.SetCell(CellAddress.Parse("B1", other.Id), new TextValue("Value"));
            other.SetCell(CellAddress.Parse("A2", other.Id), new TextValue("Other"));
            other.SetCell(CellAddress.Parse("B2", other.Id), new NumberValue(999));
            other.Charts.Add(new ChartModel { Title = "Untouched chart", Type = ChartType.Column, DataRange = Range(other, "A1", "B2") });
            _untouchedCharts = JsonSerializer.Serialize(other.Charts);
            Session.SelectSheet(Sheet.Id);
            Session.SelectRange(Range(Sheet, "F5", "F5"));
            typeof(ShippingMainWindow).GetField("_selectedDrawingObjectKind", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(window, SelectionPaneObjectKind.Chart);
            typeof(ShippingMainWindow).GetField("_selectedDrawingObjectId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, chart.Id);
        }
        public WorkbookSession Session { get; }
        public Sheet Sheet { get; }
        public ShippingMainWindow Window => _window;
        public ChartModel Chart => Sheet.Charts.Single(chart => chart.Id == _chartId);
        public Task? PendingOpener { get; private set; }
        public StateSnapshot Capture() => new(JsonSerializer.Serialize(Sheet.Charts), Session.UndoStackDepth,
            Session.UndoStackVersion, Session.IsDirty, Session.DirtyGeneration, Session.SelectedRange);
        public void AssertUnchanged(StateSnapshot expected)
        {
            JsonSerializer.Serialize(Sheet.Charts).Should().Be(expected.Charts);
            Session.UndoStackDepth.Should().Be(expected.UndoDepth);
            Session.UndoStackVersion.Should().Be(expected.UndoVersion);
            Session.IsDirty.Should().Be(expected.IsDirty);
            Session.DirtyGeneration.Should().Be(expected.DirtyGeneration);
            Session.SelectedRange.Should().Be(expected.Selection);
            AssertUnrelated();
        }
        private void AssertUnrelated()
        {
            JsonSerializer.Serialize(Session.Workbook.Sheets.Single(sheet => sheet.Name == "OtherCharts").Charts).Should().Be(_untouchedCharts);
            Sheet.GetValue(CellAddress.Parse("F5", Sheet.Id)).Should().Be(new TextValue("untouched"));
            Sheet.GetValue(CellAddress.Parse("B2", Sheet.Id)).Should().Be(new NumberValue(20));
            Sheet.GetValue(CellAddress.Parse("C4", Sheet.Id)).Should().Be(new NumberValue(20));
        }
        public Task InvokeOpenerAsync(string editor, bool perSeries = false)
        {
            var name = editor switch
            {
                "error" => "ShowChartErrorBarsDialog", "x" => "ShowChartXAxisFormatDialog",
                "y" => "ShowChartYAxisFormatDialog", _ => "ShowSelectChartDataDialog",
            };
            var method = typeof(ShippingMainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null, types: editor == "error" ? [typeof(int?)] : Type.EmptyTypes, modifiers: null)!;
            PendingOpener = (Task)method.Invoke(_window, editor == "error" ? [perSeries ? 1 : (int?)null] : null)!;
            return DrainAsync();
        }
        public async Task<Window> OpenAsync(string editor, bool perSeries = false)
        {
            await InvokeOpenerAsync(editor, perSeries);
            var dialog = _window.OwnedWindows.Should().ContainSingle().Which;
            AutomationProperties.GetAutomationId(dialog).Should().Be(editor switch
            {
                "error" => "ChartErrorBarsDialog", "x" or "y" => "ChartAxisFormatDialog", _ => "SelectChartDataDialog",
            });
            dialog.Owner.Should().BeSameAs(_window);
            PendingOpener!.IsCompleted.Should().BeFalse();
            return dialog;
        }
        internal async Task<Window> OpenNamedAsync(string opener, string automationId, bool seriesTarget = false)
        {
            var method = typeof(ShippingMainWindow).GetMethod(opener, BindingFlags.Instance | BindingFlags.NonPublic,
                binder: null, types: seriesTarget ? [typeof(int?)] : Type.EmptyTypes, modifiers: null)!;
            PendingOpener = (Task)method.Invoke(_window, seriesTarget ? [(int?)1] : null)!;
            await DrainAsync();
            var dialog = _window.OwnedWindows.Should().ContainSingle().Which;
            AutomationProperties.GetAutomationId(dialog).Should().Be(automationId);
            dialog.Owner.Should().BeSameAs(_window);
            PendingOpener.IsCompleted.Should().BeFalse();
            return dialog;
        }

        public async Task AwaitClosedAsync()
        {
            await DrainAsync();
            _window.OwnedWindows.Should().BeEmpty("accepting valid inputs must naturally close the real editor");
            await PendingOpener!.WaitAsync(TimeSpan.FromSeconds(5));
            await DrainAsync();
        }
        public async Task AssertHistoryAndRoundTripAsync(StateSnapshot before, int steps, Action<ChartModel> assertAccepted)
        {
            Chart.DataRange.Start.Sheet.Should().Be(Sheet.Id);
            Chart.DataRange.End.Sheet.Should().Be(Sheet.Id);
            assertAccepted(Chart);
            AssertUnrelated();
            Session.UndoStackDepth.Should().Be(before.UndoDepth + steps);
            var accepted = JsonSerializer.Serialize(Sheet.Charts);
            AssertXlsxRoundTrip(assertAccepted);
            for (var i = 0; i < steps; i++) Session.UndoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            JsonSerializer.Serialize(Sheet.Charts).Should().Be(before.Charts);
            Session.UndoStackDepth.Should().Be(before.UndoDepth);
            AssertUnrelated();
            for (var i = 0; i < steps; i++) Session.RedoLastEdit().Success.Should().BeTrue();
            await DrainAsync();
            JsonSerializer.Serialize(Sheet.Charts).Should().Be(accepted);
            assertAccepted(Chart);
            AssertUnrelated();
            AssertXlsxRoundTrip(assertAccepted);
        }
        private void AssertXlsxRoundTrip(Action<ChartModel> assertAccepted)
        {
            using var stream = new MemoryStream();
            var adapter = new XlsxFileAdapter();
            adapter.Save(Session.Workbook, stream);
            stream.Length.Should().BeGreaterThan(0);
            stream.Position = 0;
            var loaded = adapter.Load(stream);
            var sheet = loaded.Sheets.Single(item => item.Name == Sheet.Name);
            var chart = sheet.Charts.Should().ContainSingle().Which;
            chart.Title.Should().Be("QA target chart");
            chart.DataRange.Start.Sheet.Should().Be(sheet.Id);
            chart.DataRange.End.Sheet.Should().Be(sheet.Id);
            assertAccepted(chart);
            sheet.GetValue(CellAddress.Parse("F5", sheet.Id)).Should().Be(new TextValue("untouched"));
            loaded.Sheets.Single(item => item.Name == "OtherCharts").Charts.Should().ContainSingle()
                .Which.Title.Should().Be("Untouched chart");
        }
    }

    internal sealed record StateSnapshot(string Charts, int UndoDepth, long UndoVersion, bool IsDirty, int DirtyGeneration, GridRange Selection);
    internal static string ColorTextBoxId(string pickerId) =>
        (pickerId.EndsWith("Button", StringComparison.Ordinal) ? pickerId[..^"Button".Length] : pickerId) + "TextBox";
    private static GridRange Range(Sheet sheet, string start, string end) => new(CellAddress.Parse(start, sheet.Id), CellAddress.Parse(end, sheet.Id));
    internal static T Find<T>(Window root, string id) where T : Control => root.GetVisualDescendants().OfType<T>()
        .Single(control => AutomationProperties.GetAutomationId(control) == id);
    internal static void Click(Window root, string id) => Find<Button>(root, id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void CloseOwnedWindows(Window owner)
    {
        foreach (var child in owner.OwnedWindows.ToArray()) { CloseOwnedWindows(child); child.Close(); }
    }
    internal static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}

file static class ShippingChartWindowLifetime
{
    internal static void AllowCloseWithoutDirtyPromptForParityCapture(this ShippingMainWindow window) =>
        typeof(ShippingMainWindow).GetField("_allowCloseWithoutDirtyPrompt", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
}
