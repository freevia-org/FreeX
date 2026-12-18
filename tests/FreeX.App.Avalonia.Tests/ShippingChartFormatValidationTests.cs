using Avalonia.Controls;
using System.Reflection;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Model;
using ChartFixture = FreeX.App.Avalonia.Tests.ShippingChartDialogBehaviorTests.ChartFixture;
using static FreeX.App.Avalonia.Tests.ShippingChartDialogBehaviorTests;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Shipping chart consumers, actual owned controls, and WPF-grounded validation targets.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingChartFormatValidationTests
{
    [Fact]
    public Task MoveChart_BlankDestinationWarnsAndKeepsEditorOpen() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenNamedAsync("ShowMoveChartDialog", "MoveChartDialog");
        var target = Find<TextBox>(dialog, "MoveChartTargetBox");
        target.Text = "   ";
        Click(dialog, "MoveChartOkButton");
        await DrainAsync();
        var warning = dialog.OwnedWindows.OfType<AvaloniaUserMessageDialog>().Should().ContainSingle().Which;
        warning.Owner.Should().BeSameAs(dialog);
        warning.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await DrainAsync();
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(target);
        target.SelectionEnd.Should().Be(target.Text!.Length);
        f.AssertUnchanged(before);
        Click(dialog, "MoveChartCancelButton");
        await f.AwaitClosedAsync();
        f.AssertUnchanged(before);
    });

    [Fact]
    public Task LegendText_UsesRepeatableWindowsColorCommand() => Run(async f =>
    {
        var commands = (IReadOnlyDictionary<string, Action>)f.Window.GetType()
            .GetMethod("BuildContextualTabCommands", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(f.Window, null)!;
        var before = f.Capture();
        var first = ChartQuickFormatCycler.NextSeriesColor(f.Chart.LegendTextColor);
        commands["Legend Text"]();
        f.Chart.LegendTextColor.Should().Be(first);
        var second = ChartQuickFormatCycler.NextSeriesColor(first);
        commands["Legend Text"]();
        f.Window.OwnedWindows.Should().BeEmpty();
        await f.AssertHistoryAndRoundTripAsync(before, 2, chart => chart.LegendTextColor.Should().Be(second));
    });

    [Theory]
    [InlineData("Chart Area Fill")]
    [InlineData("Plot Area Fill")]
    [InlineData("Plot Area Border")]
    public Task AreaFormatting_UsesRepeatableWindowsQuickCommands(string name) => Run(async f =>
    {
        var commands = (IReadOnlyDictionary<string, Action>)f.Window.GetType()
            .GetMethod("BuildContextualTabCommands", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(f.Window, null)!;
        var before = f.Capture();
        static FreeX.Core.Model.CellColor? Color(ChartModel chart, string command) => command switch
        {
            "Chart Area Fill" => chart.ChartAreaFillColor,
            "Plot Area Fill" => chart.PlotAreaFillColor,
            _ => chart.PlotAreaBorderColor
        };
        var first = ChartQuickFormatCycler.NextSeriesColor(Color(f.Chart, name));
        commands[name]();
        Color(f.Chart, name).Should().Be(first);
        var second = ChartQuickFormatCycler.NextSeriesColor(first);
        commands[name]();
        Color(f.Chart, name).Should().Be(second);
        await f.AssertHistoryAndRoundTripAsync(before, 2, chart => Color(chart, name).Should().Be(second));
    });

    [Fact]
    public Task DataLabelPosition_OpensTheSameOwnedEditorAsWindows() => Run(async f =>
    {
        var before = f.Capture();
        var commands = (IReadOnlyDictionary<string, Action>)f.Window.GetType()
            .GetMethod("BuildContextualTabCommands", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(f.Window, null)!;
        commands["Data Label Position"]();
        await DrainAsync();
        var dialog = f.Window.OwnedWindows.Should().ContainSingle().Which;
        dialog.Owner.Should().BeSameAs(f.Window);
        Find<ComboBox>(dialog, "ChartDataLabelsPositionCombo").Should().NotBeNull();
        Click(dialog, "ChartDataLabelsCancelButton");
        await DrainAsync();
        f.Window.OwnedWindows.Should().BeEmpty();
        f.AssertUnchanged(before);
    });

    public enum Mode { Labels, Series, Polynomial, MovingAverage, SeriesPolynomial, Bar, Pie, Doughnut, Bubble, Stock, Area }

    [Theory]
    [InlineData(Mode.Labels, "ChartDataLabelsFillColorTextBox", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(Mode.Labels, "ChartDataLabelsBorderColorTextBox", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(Mode.Labels, "ChartDataLabelsTextColorTextBox", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(Mode.Labels, "ChartDataLabelsBorderThicknessBox", "ChartDataLabels_InvalidBorderThicknessMessage")]
    [InlineData(Mode.Labels, "ChartDataLabelsFontSizeBox", "ChartDataLabels_InvalidFontSizeMessage")]
    [InlineData(Mode.Labels, "ChartDataLabelsAngleBox", "ChartDataLabels_InvalidAngleMessage")]
    [InlineData(Mode.Series, "ChartSeriesFormatFillTextBox", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(Mode.Series, "ChartSeriesFormatLineTextBox", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(Mode.Series, "ChartSeriesFormatLineWidthBox", "ChartSeriesFormat_InvalidLineWidthMessage")]
    [InlineData(Mode.Series, "ChartSeriesFormatMarkerSizeBox", "ChartSeriesFormat_InvalidMarkerSizeMessage")]
    [InlineData(Mode.MovingAverage, "ChartTrendlinePeriodBox", "ChartTrendline_InvalidPeriodMessage")]
    [InlineData(Mode.SeriesPolynomial, "ChartTrendlineOrderBox", "ChartTrendline_InvalidOrderMessage")]
    [InlineData(Mode.Polynomial, "ChartTrendlineLineColorTextBox", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(Mode.Polynomial, "ChartTrendlineLineWidthBox", "ChartTrendline_InvalidWidthMessage")]
    [InlineData(Mode.Bar, "ChartBarFormatGapWidthBox", "ChartBarFormat_InvalidGapWidthMessage")]
    [InlineData(Mode.Bar, "ChartBarFormatOverlapBox", "ChartBarFormat_InvalidOverlapMessage")]
    [InlineData(Mode.Pie, "ChartPieFormatAngleBox", "ChartPieFormat_InvalidFirstSliceAngleMessage")]
    [InlineData(Mode.Pie, "ChartPieFormatExplodedIndexBox", "ChartPieFormat_InvalidExplodedSliceIndexMessage")]
    [InlineData(Mode.Pie, "ChartPieFormatExplodedDistanceBox", "ChartPieFormat_InvalidExplodedDistanceMessage")]
    [InlineData(Mode.Doughnut, "ChartPieFormatHoleSizeBox", "ChartPieFormat_InvalidHoleSizeMessage")]
    [InlineData(Mode.Bubble, "ChartBubbleFormatScaleBox", "ChartBubbleFormat_InvalidBubbleScaleMessage")]
    [InlineData(Mode.Stock, "ChartStockFormatGapWidthBox", "ChartStockFormat_InvalidGapWidthMessage")]
    [InlineData(Mode.Stock, "ChartStockFormatThicknessBox", "ChartStockFormat_InvalidLineThicknessMessage")]
    [InlineData(Mode.Area, "ChartAreaFillTextBox", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(Mode.Area, "ChartAreaPlotFillTextBox", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(Mode.Area, "ChartAreaPlotBorderTextBox", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(Mode.Area, "ChartAreaPlotBorderWidthBox", "ChartAreaLegend_InvalidPlotAreaBorderWidthMessage")]
    [InlineData(Mode.Area, "ChartAreaLegendTextColorTextBox", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(Mode.Area, "ChartAreaLegendFillColorTextBox", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(Mode.Area, "ChartAreaLegendBorderColorTextBox", "ChartDialog_InvalidOptionalColorMessage")]
    [InlineData(Mode.Area, "ChartAreaLegendBorderWidthBox", "ChartAreaLegend_InvalidLegendBorderWidthMessage")]
    [InlineData(Mode.Area, "ChartAreaLegendFontSizeBox", "ChartAreaLegend_InvalidLegendFontSizeMessage")]
    public Task InvalidField_ShowsOwnedWarningWithoutMutation_AndSameEditorAcceptsCorrection(
        Mode mode, string inputId, string messageKey) => RunMode(mode, async f =>
    {
        var before = f.Capture();
        var dialog = await OpenAsync(f, mode);
        Configure(dialog, mode);
        var input = Find<TextBox>(dialog, inputId);
        input.Text = "invalid";
        Click(dialog, Prefix(mode) + "OkButton");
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
        dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(input, "WPF selects the invalid {0}", inputId);
        input.SelectionStart.Should().Be(0);
        input.SelectionEnd.Should().Be(input.Text!.Length);
        f.AssertUnchanged(before);
        Configure(dialog, mode);
        Click(dialog, Prefix(mode) + "OkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart => AssertAccepted(chart, mode));
    });

    [Theory]
    [InlineData(Mode.Labels)]
    [InlineData(Mode.Series)]
    [InlineData(Mode.Polynomial)]
    [InlineData(Mode.MovingAverage)]
    [InlineData(Mode.SeriesPolynomial)]
    [InlineData(Mode.Bar)]
    [InlineData(Mode.Pie)]
    [InlineData(Mode.Doughnut)]
    [InlineData(Mode.Bubble)]
    [InlineData(Mode.Stock)]
    [InlineData(Mode.Area)]
    public Task Cancel_DiscardsEveryEditedFormatFieldAndPreservesModelSelectionDirtyAndHistory(Mode mode) => RunMode(mode, async f =>
    {
        var before = f.Capture();
        var dialog = await OpenAsync(f, mode);
        Configure(dialog, mode);
        Click(dialog, Prefix(mode) + "CancelButton");
        await f.AwaitClosedAsync();
        f.AssertUnchanged(before);
    });

    [Theory]
    [InlineData(Mode.Labels)]
    [InlineData(Mode.Series)]
    [InlineData(Mode.Polynomial)]
    [InlineData(Mode.MovingAverage)]
    [InlineData(Mode.SeriesPolynomial)]
    [InlineData(Mode.Bar)]
    [InlineData(Mode.Pie)]
    [InlineData(Mode.Doughnut)]
    [InlineData(Mode.Bubble)]
    [InlineData(Mode.Stock)]
    [InlineData(Mode.Area)]
    public Task Accept_UpdatesOnlyIntendedChartOrSeries_AndSurvivesUndoRedoAndUiProducedXlsx(Mode mode) => RunMode(mode, async f =>
    {
        var before = f.Capture();
        var dialog = await OpenAsync(f, mode);
        Configure(dialog, mode);
        Click(dialog, Prefix(mode) + "OkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart => AssertAccepted(chart, mode));
    });

    private static Task RunMode(Mode mode, Func<ChartFixture, Task> test) => Run(async f =>
    {
        if (mode == Mode.Series)
        {
            // Explicit existing neighbors make accidental changes outside series1 observable.
            f.Chart.SeriesFormats.Add(new ChartSeriesFormat(0, FillColor: new CellColor(200, 10, 20)));
            f.Chart.SeriesFormats.Add(new ChartSeriesFormat(2, FillColor: new CellColor(10, 200, 20)));
        }
        if (mode == Mode.Stock)
        {
            // Valid OHLC source, while retaining the shared fixture's B2/C4/F5 sentinels.
            f.Chart.StockSubtype = StockChartSubtype.OpenHighLowClose;
            f.Chart.ShowHighLowLines = true;
            f.Chart.ShowUpDownBars = true;
            f.Chart.DataRange = new GridRange(CellAddress.Parse("A1", f.Sheet.Id), CellAddress.Parse("E4", f.Sheet.Id));
            var headers = new[] { "Open", "High", "Low", "Close" };
            var columns = new[] { "B", "C", "D", "E" };
            var values = new double[,] { { 20, 30, 4, 25 }, { 30, 35, 6, 32 }, { 15, 20, 8, 17 } };
            for (var col = 0; col < 4; col++)
            {
                f.Sheet.SetCell(CellAddress.Parse(columns[col] + "1", f.Sheet.Id), new TextValue(headers[col]));
                for (var row = 0; row < 3; row++)
                    f.Sheet.SetCell(CellAddress.Parse(columns[col] + (row + 2), f.Sheet.Id), new NumberValue(values[row, col]));
            }
        }
        await test(f);
    }, mode switch
    {
        Mode.Labels or Mode.Pie => ChartType.Pie,
        Mode.Doughnut => ChartType.Doughnut,
        Mode.Series => ChartType.Line,
        Mode.Bar => ChartType.Bar,
        Mode.Bubble => ChartType.Bubble,
        Mode.Stock => ChartType.Stock,
        _ => ChartType.Column,
    });

    private static Task<Window> OpenAsync(ChartFixture f, Mode mode) => f.OpenNamedAsync(mode switch
    {
        Mode.Labels => "ShowChartDataLabelsDialog",
        Mode.Series => "ShowChartSeriesFormatDialog",
        Mode.Polynomial or Mode.MovingAverage or Mode.SeriesPolynomial => "ShowChartTrendlineDialog",
        Mode.Bar => "ShowChartBarFormatDialog",
        Mode.Pie or Mode.Doughnut => "ShowChartPieFormatDialog",
        Mode.Bubble => "ShowChartBubbleFormatDialog",
        Mode.Stock => "ShowChartStockFormatDialog",
        _ => "ShowFormatChartAreaDialog",
    }, mode == Mode.Area ? "FormatChartAreaDialog" : Prefix(mode) + "Dialog", mode == Mode.SeriesPolynomial);

    private static string Prefix(Mode mode) => mode switch
    {
        Mode.Labels => "ChartDataLabels", Mode.Series => "ChartSeriesFormat",
        Mode.Polynomial or Mode.MovingAverage or Mode.SeriesPolynomial => "ChartTrendline",
        Mode.Bar => "ChartBarFormat", Mode.Pie or Mode.Doughnut => "ChartPieFormat",
        Mode.Bubble => "ChartBubbleFormat", Mode.Stock => "ChartStockFormat", _ => "FormatChartArea",
    };

    private static void Configure(Window dialog, Mode mode)
    {
        switch (mode)
        {
            case Mode.Labels:
                SetCheck(dialog, "ChartDataLabelsShowCheck", true);
                SetCheck(dialog, "ChartDataLabelsValueCheck", false);
                foreach (var id in new[] { "ChartDataLabelsLegendKeyCheck", "ChartDataLabelsCategoryCheck", "ChartDataLabelsSeriesCheck", "ChartDataLabelsPercentageCheck", "ChartDataLabelsCalloutsCheck" })
                    SetCheck(dialog, id, true);
                var positions = Find<ComboBox>(dialog, "ChartDataLabelsPositionCombo");
                positions.SelectedItem = positions.Items.OfType<ChartDataLabelPositionChoice>().Single(choice => choice.Position == ChartDataLabelPosition.OutsideEnd);
                Find<ComboBox>(dialog, "ChartDataLabelsSeparatorCombo").SelectedItem = ChartDataLabelSeparator.NewLine;
                Find<ComboBox>(dialog, "ChartDataLabelsNumberFormatCombo").SelectedItem = ChartDataLabelNumberFormat.Percent;
                SetColor(dialog, "ChartDataLabelsFillColorButton", "#112233");
                SetColor(dialog, "ChartDataLabelsBorderColorButton", "#445566");
                SetColor(dialog, "ChartDataLabelsTextColorButton", "#778899");
                SetText(dialog, "ChartDataLabelsBorderThicknessBox", "1.5");
                SetText(dialog, "ChartDataLabelsFontSizeBox", "13");
                SetText(dialog, "ChartDataLabelsAngleBox", "15");
                break;
            case Mode.Series:
                Find<ComboBox>(dialog, "ChartSeriesFormatSeriesCombo").SelectedIndex = 1;
                SetColor(dialog, "ChartSeriesFormatFillButton", "#112233");
                SetColor(dialog, "ChartSeriesFormatLineButton", "#445566");
                SetText(dialog, "ChartSeriesFormatLineWidthBox", "2.5");
                SetText(dialog, "ChartSeriesFormatMarkerSizeBox", "9");
                Find<ComboBox>(dialog, "ChartSeriesFormatDashStyleCombo").SelectedItem = ChartLineDashStyle.Dash;
                Find<ComboBox>(dialog, "ChartSeriesFormatMarkerCombo").SelectedItem = ChartMarkerStyle.Diamond;
                break;
            case Mode.Polynomial:
            case Mode.MovingAverage:
            case Mode.SeriesPolynomial:
                SetCheck(dialog, "ChartTrendlineShowCheck", true);
                var choices = Find<ComboBox>(dialog, "ChartTrendlineTypeCombo");
                choices.SelectedItem = choices.Items.OfType<ChartTrendlineTypeChoice>().Single(choice => choice.Type ==
                    (mode == Mode.MovingAverage ? ChartTrendlineType.MovingAverage : ChartTrendlineType.Polynomial));
                SetText(dialog, "ChartTrendlinePeriodBox", "2");
                SetText(dialog, "ChartTrendlineOrderBox", "2");
                SetCheck(dialog, "ChartTrendlineEquationCheck", mode != Mode.MovingAverage);
                SetCheck(dialog, "ChartTrendlineRSquaredCheck", mode != Mode.MovingAverage);
                SetColor(dialog, "ChartTrendlineLineColorButton", "#112233");
                SetText(dialog, "ChartTrendlineLineWidthBox", "2.5");
                Find<ComboBox>(dialog, "ChartTrendlineDashStyleCombo").SelectedItem = ChartLineDashStyle.Dot;
                break;
            case Mode.Bar:
                SetText(dialog, "ChartBarFormatGapWidthBox", "220");
                SetText(dialog, "ChartBarFormatOverlapBox", "30");
                break;
            case Mode.Pie:
            case Mode.Doughnut:
                SetText(dialog, "ChartPieFormatAngleBox", "45");
                SetText(dialog, "ChartPieFormatExplodedIndexBox", "1");
                SetText(dialog, "ChartPieFormatExplodedDistanceBox", "20");
                if (mode == Mode.Doughnut) SetText(dialog, "ChartPieFormatHoleSizeBox", "65");
                break;
            case Mode.Bubble:
                SetText(dialog, "ChartBubbleFormatScaleBox", "180");
                SetCheck(dialog, "ChartBubbleFormatNegativeCheck", true);
                Find<ComboBox>(dialog, "ChartBubbleFormatSizeCombo").SelectedItem = ChartBubbleSizeRepresents.Width;
                break;
            case Mode.Stock:
                SetText(dialog, "ChartStockFormatGapWidthBox", "220");
                SetColor(dialog, "ChartStockFormatUpFillButton", "#112233");
                SetColor(dialog, "ChartStockFormatUpBorderButton", "#445566");
                SetColor(dialog, "ChartStockFormatDownFillButton", "#778899");
                SetColor(dialog, "ChartStockFormatDownBorderButton", "#AABBCC");
                SetColor(dialog, "ChartStockFormatHighLowButton", "#123456");
                SetText(dialog, "ChartStockFormatThicknessBox", "2.5");
                break;
            case Mode.Area:
                SetColor(dialog, "ChartAreaFillButton", "#F0E0D0");
                SetColor(dialog, "ChartAreaPlotFillButton", "#112233");
                SetColor(dialog, "ChartAreaPlotBorderButton", "#445566");
                SetText(dialog, "ChartAreaPlotBorderWidthBox", "2");
                SetCheck(dialog, "ChartAreaShowLegendCheck", true);
                SetCheck(dialog, "ChartAreaLegendOverlayCheck", true);
                var legend = Find<ComboBox>(dialog, "ChartAreaLegendPositionCombo");
                legend.SelectedItem = legend.Items.OfType<ChartLegendPositionChoice>().Single(choice => choice.Position == ChartLegendPosition.Bottom);
                SetColor(dialog, "ChartAreaLegendTextColorButton", "#778899");
                SetColor(dialog, "ChartAreaLegendFillColorButton", "#CCDDEE");
                SetColor(dialog, "ChartAreaLegendBorderColorButton", "#AABBCC");
                SetText(dialog, "ChartAreaLegendBorderWidthBox", "1.5");
                SetText(dialog, "ChartAreaLegendFontSizeBox", "15");
                break;
        }
    }

    private static void AssertAccepted(ChartModel chart, Mode mode)
    {
        switch (mode)
        {
            case Mode.Labels:
                chart.ShowDataLabels.Should().BeTrue();
                chart.DataLabelPosition.Should().Be(ChartDataLabelPosition.OutsideEnd);
                chart.ShowDataLabelValue.Should().BeFalse();
                chart.ShowDataLabelLegendKey.Should().BeTrue();
                chart.ShowDataLabelCategoryName.Should().BeTrue();
                chart.ShowDataLabelSeriesName.Should().BeTrue();
                chart.ShowDataLabelPercentage.Should().BeTrue();
                chart.ShowDataLabelCallouts.Should().BeTrue();
                chart.DataLabelSeparator.Should().Be(ChartDataLabelSeparator.NewLine);
                chart.DataLabelNumberFormat.Should().Be(ChartDataLabelNumberFormat.Percent);
                chart.DataLabelFillColor.Should().Be(new CellColor(17, 34, 51));
                chart.DataLabelBorderColor.Should().Be(new CellColor(68, 85, 102));
                chart.DataLabelTextColor.Should().Be(new CellColor(119, 136, 153));
                chart.DataLabelBorderThickness.Should().Be(1.5);
                chart.DataLabelFontSize.Should().Be(13);
                chart.DataLabelAngle.Should().Be(15);
                break;
            case Mode.Series:
                var entry = chart.SeriesFormats.Should().ContainSingle(item => item.SeriesIndex == 1).Which;
                entry.FillColor.Should().Be(new CellColor(17, 34, 51));
                entry.StrokeColor.Should().Be(new CellColor(68, 85, 102));
                entry.StrokeThickness.Should().Be(2.5);
                entry.MarkerStyle.Should().Be(ChartMarkerStyle.Diamond);
                entry.MarkerSize.Should().Be(9);
                entry.DashStyle.Should().Be(ChartLineDashStyle.Dash);
                chart.SeriesFormats.Single(item => item.SeriesIndex == 0).FillColor.Should().Be(new CellColor(200, 10, 20));
                chart.SeriesFormats.Single(item => item.SeriesIndex == 2).FillColor.Should().Be(new CellColor(10, 200, 20));
                break;
            case Mode.SeriesPolynomial:
                chart.ShowLinearTrendline.Should().BeTrue();
                var trend = chart.SeriesTrendlines.Should().ContainSingle().Which;
                trend.SeriesIndex.Should().Be(1);
                trend.Type.Should().Be(ChartTrendlineType.Polynomial);
                trend.Order.Should().Be(2);
                trend.ShowEquation.Should().BeTrue();
                trend.ShowRSquared.Should().BeTrue();
                trend.Color.Should().Be(new CellColor(17, 34, 51));
                trend.Thickness.Should().Be(2.5);
                trend.DashStyle.Should().Be(ChartLineDashStyle.Dot);
                break;
            case Mode.Polynomial:
            case Mode.MovingAverage:
                chart.ShowLinearTrendline.Should().BeTrue();
                chart.TrendlineType.Should().Be(mode == Mode.MovingAverage ? ChartTrendlineType.MovingAverage : ChartTrendlineType.Polynomial);
                chart.TrendlinePeriod.Should().Be(2);
                chart.TrendlineOrder.Should().Be(2);
                chart.ShowTrendlineEquation.Should().Be(mode != Mode.MovingAverage);
                chart.ShowTrendlineRSquared.Should().Be(mode != Mode.MovingAverage);
                chart.TrendlineColor.Should().Be(new CellColor(17, 34, 51));
                chart.TrendlineThickness.Should().Be(2.5);
                chart.TrendlineDashStyle.Should().Be(ChartLineDashStyle.Dot);
                break;
            case Mode.Bar:
                chart.BarGapWidth.Should().Be(220);
                chart.BarOverlap.Should().Be(30);
                break;
            case Mode.Pie:
            case Mode.Doughnut:
                chart.FirstSliceAngle.Should().Be(45);
                chart.ExplodedSliceIndex.Should().Be(1);
                chart.ExplodedSliceDistance.Should().Be(0.2);
                if (mode == Mode.Doughnut) chart.DoughnutHoleSize.Should().Be(0.65);
                break;
            case Mode.Bubble:
                chart.BubbleScale.Should().Be(180);
                chart.ShowNegativeBubbles.Should().BeTrue();
                chart.BubbleSizeRepresents.Should().Be(ChartBubbleSizeRepresents.Width);
                break;
            case Mode.Stock:
                chart.StockSubtype.Should().Be(StockChartSubtype.OpenHighLowClose);
                chart.ShowUpDownBars.Should().BeTrue();
                chart.UpDownBarGapWidth.Should().Be(220);
                chart.UpBarFillColor.Should().Be(new CellColor(17, 34, 51));
                chart.UpBarBorderColor.Should().Be(new CellColor(68, 85, 102));
                chart.DownBarFillColor.Should().Be(new CellColor(119, 136, 153));
                chart.DownBarBorderColor.Should().Be(new CellColor(170, 187, 204));
                chart.HighLowLineColor.Should().Be(new CellColor(18, 52, 86));
                chart.HighLowLineThickness.Should().Be(2.5);
                break;
            case Mode.Area:
                chart.ChartAreaFillColor.Should().Be(new CellColor(240, 224, 208));
                chart.PlotAreaFillColor.Should().Be(new CellColor(17, 34, 51));
                chart.PlotAreaBorderColor.Should().Be(new CellColor(68, 85, 102));
                chart.PlotAreaBorderThickness.Should().Be(2);
                chart.ShowLegend.Should().BeTrue();
                chart.LegendOverlay.Should().BeTrue();
                chart.LegendPosition.Should().Be(ChartLegendPosition.Bottom);
                chart.LegendTextColor.Should().Be(new CellColor(119, 136, 153));
                chart.LegendFillColor.Should().Be(new CellColor(204, 221, 238));
                chart.LegendBorderColor.Should().Be(new CellColor(170, 187, 204));
                chart.LegendBorderThickness.Should().Be(1.5);
                chart.LegendFontSize.Should().Be(15);
                break;
        }
    }

    private static void SetColor(Window dialog, string pickerId, string value) => SetText(dialog, ColorTextBoxId(pickerId), value);
    private static void SetText(Window dialog, string id, string value) => Find<TextBox>(dialog, id).Text = value;
    private static void SetCheck(Window dialog, string id, bool value) => Find<CheckBox>(dialog, id).IsChecked = value;
}
