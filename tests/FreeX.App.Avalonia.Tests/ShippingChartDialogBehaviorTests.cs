extern alias ProductionAvalonia;

using System.Collections;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Line = Avalonia.Controls.Shapes.Line;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.AppServices;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.App.Services;
using FreeX.Core.IO;
using FreeX.Core.Model;
using FreeX.Core.Commands;
using ShippingMainWindow = ProductionAvalonia::FreeX.App.Avalonia.MainWindow;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Natural acceptance/cancellation of shipping chart editors, not capture dialog facsimiles.</summary>
[Collection("AvaloniaHeadless")]
public sealed class ShippingChartDialogBehaviorTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public Task SeriesDialog_UsesStoredDefaultUnlessASelectedSeriesIsRequested(bool requested, int expected) => Run(async f =>
    {
        f.Chart.SeriesFormats = [new ChartSeriesFormat(2, StrokeThickness: 3)];
        var dialog = requested
            ? await f.OpenNamedAsync("ShowChartSeriesFormatForSelectionAsync", "ChartSeriesFormatDialog", seriesTarget: true)
            : await f.OpenNamedAsync("ShowChartSeriesFormatDialog", "ChartSeriesFormatDialog");
        Find<ComboBox>(dialog, "ChartSeriesFormatSeriesCombo").SelectedIndex.Should().Be(expected);
        if (!requested)
            Find<TextBox>(dialog, "ChartSeriesFormatLineWidthBox").Text.Should().Be("3");
        Click(dialog, "ChartSeriesFormatCancelButton");
        await f.AwaitClosedAsync();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SeriesDialog_PreservesDraftsAcrossSwitchesAndAppliesTogetherOrCancels(bool accept) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenNamedAsync("ShowChartSeriesFormatDialog", "ChartSeriesFormatDialog");
        var series = Find<ComboBox>(dialog, "ChartSeriesFormatSeriesCombo");
        var width = Find<TextBox>(dialog, "ChartSeriesFormatLineWidthBox");
        series.SelectedIndex = 0;
        width.Text = "2.5";
        series.SelectedIndex = 1;
        width.Text = "4.5";
        series.SelectedIndex = 0;
        width.Text.Should().Be("2.5");
        series.SelectedIndex = 1;
        width.Text.Should().Be("4.5");
        Click(dialog, accept ? "ChartSeriesFormatOkButton" : "ChartSeriesFormatCancelButton");
        await f.AwaitClosedAsync();
        if (!accept)
        {
            f.Session.UndoStackDepth.Should().Be(before.UndoDepth);
            return;
        }
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.SeriesFormats.Single(format => format.SeriesIndex == 0).StrokeThickness.Should().Be(2.5);
            chart.SeriesFormats.Single(format => format.SeriesIndex == 1).StrokeThickness.Should().Be(4.5);
        });
    });

    [Fact]
    public Task ComboDialog_ChangesFirstSeriesAndPreservesAssignmentsThroughHistoryAndXlsx() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenNamedAsync("ShowChartComboDialog", "ChartComboDialog");
        var line = Find<CheckBox>(dialog, "ChartComboLineCheck0");
        var secondary = Find<CheckBox>(dialog, "ChartComboSecondaryCheck0");
        line.IsEnabled.Should().BeTrue();
        secondary.IsEnabled.Should().BeTrue();
        line.IsChecked = true;
        secondary.IsChecked = true;
        Click(dialog, "ChartComboOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.UseComboLineForSecondarySeries.Should().BeTrue();
            chart.ComboLineSeriesIndexes.Should().Equal(0);
            chart.ShowSecondaryAxis.Should().BeTrue();
            chart.SecondaryAxisSeriesIndexes.Should().Equal(0);
        });
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task CellStylePreview_CreatesIndependentTextDecorations(bool underline) => Run(async f =>
    {
        var style = new CellStyle { Underline = underline, Strikethrough = !underline };
        var create = typeof(ShippingMainWindow).GetMethod("CreateCellStyleTile", BindingFlags.Static | BindingFlags.NonPublic)!;
        TextDecorationCollection Decorations()
        {
            var tile = (Button)create.Invoke(null, ["Preview", style, WorkbookTheme.Office])!;
            var preview = (Grid)tile.Content!;
            return preview.Children.OfType<StackPanel>().Single().Children.OfType<TextBlock>().First().TextDecorations!;
        }

        var first = Decorations();
        var second = Decorations();
        first.Should().NotBeSameAs(second);
        first.Single().Should().NotBeSameAs(second.Single());
        first.Single().Location.Should().Be(underline ? TextDecorationLocation.Underline : TextDecorationLocation.Strikethrough);
        second.Single().Location.Should().Be(underline ? TextDecorationLocation.Underline : TextDecorationLocation.Strikethrough);
        await Task.CompletedTask;
    });

    [Fact]
    public Task CellStylePreview_UsesWorksheetBorderPatternsAndDiagonals() => Run(async f =>
    {
        var style = new CellStyle
        {
            BorderTop = new CellBorder(BorderStyle.Dashed),
            BorderDiagonalDown = new CellBorder(BorderStyle.Double),
            BorderDiagonalUp = new CellBorder(BorderStyle.Dotted),
        };
        var create = typeof(ShippingMainWindow).GetMethod("CreateCellStyleTile", BindingFlags.Static | BindingFlags.NonPublic)!;
        var tile = (Button)create.Invoke(null, ["Borders", style, WorkbookTheme.Office])!;
        var preview = (Grid)tile.Content!;
        var border = preview.Children.OfType<Panel>().Single(panel => panel.GetType().Name == "CellBorderPanel");
        border.Measure(new Size(116, 42));
        border.Arrange(new Rect(0, 0, 116, 42));
        var lines = border.Children.OfType<Line>().ToArray();
        lines.Should().HaveCount(4, "the double diagonal uses two lines");
        lines.Count(line => line.StrokeDashArray is { Count: > 0 }).Should().Be(2);
        lines.Count(line => line.StartPoint.X != line.EndPoint.X && line.StartPoint.Y != line.EndPoint.Y).Should().Be(3);
        await Task.CompletedTask;
    });

    [Fact]
    public Task CellStylesGallery_PreviewsAndAppliesPreset() => Run(async f =>
    {
        var depth = f.Session.UndoStackDepth;
        var dialog = await f.OpenNamedAsync("ShowCellStylesGalleryAsync", "CellStylesGalleryDialog");
        var good = Find<Button>(dialog, "CellStylePreset_Good");
        var bad = Find<Button>(dialog, "CellStylePreset_Bad");
        var percent = Find<Button>(dialog, "CellStylePreset_Percent");
        var goodPreview = (Grid)good.Content!;
        var badPreview = (Grid)bad.Content!;
        ((ISolidColorBrush)goodPreview.Background!).Color.Should().NotBe(((ISolidColorBrush)badPreview.Background!).Color);
        var percentText = ((Grid)percent.Content!).Children.OfType<StackPanel>().Single().Children.OfType<TextBlock>().ToArray();
        percentText.Should().HaveCount(2);
        percentText[1].Text.Should().Contain("%");
        Click(dialog, "CellStylePreset_Good");
        await f.AwaitClosedAsync();
        f.Session.UndoStackDepth.Should().Be(depth + 1);
    });

    [Fact]
    public Task IndividualDataLabelCustomNumberFormatSurvivesHistoryAndXlsx() => Run(async f =>
    {
        f.Chart.ShowDataLabels = true;
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, ChartElementRef.ForDataLabel(1, 1));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var before = f.Capture();
        var dialog = await f.OpenNamedAsync("ShowChartDataLabelsDialog", "ChartDataLabelsDialog");
        Find<TextBox>(dialog, "ChartDataLabelsCustomNumberFormatBox").Text = "0.000%";
        Click(dialog, "ChartDataLabelsOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.PointDataLabelFormats.Single(p => p.SeriesIndex == 1 && p.PointIndex == 1)
                .NumberFormatCode.Should().Be("0.000%");
            chart.SeriesDataLabelFormats.Should().BeEmpty();
        });
    });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public Task DataLabelSourceLinkCanBeEnabledAndDisabled(int scope) => Run(async f =>
    {
        f.Chart.ShowDataLabels = true;
        if (scope == 2)
        {
            var type = typeof(ShippingMainWindow);
            type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(f.Window, ChartElementRef.ForDataLabel(1, 1));
            type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(f.Window, f.Chart.Id);
        }

        bool? ReadLink(ChartModel chart) => scope switch
        {
            0 => chart.DataLabelNumberFormatSourceLinked,
            1 => chart.SeriesDataLabelFormats.Single(item => item.SeriesIndex == 1).NumberFormatSourceLinked,
            _ => chart.PointDataLabelFormats.Single(item => item.SeriesIndex == 1 && item.PointIndex == 1).NumberFormatSourceLinked
        };

        foreach (var linked in new[] { true, false })
        {
            if (scope == 2)
            {
                var type = typeof(ShippingMainWindow);
                type.GetField("_selectedDrawingObjectKind", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(f.Window, SelectionPaneObjectKind.Chart);
                type.GetField("_selectedDrawingObjectId", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(f.Window, f.Chart.Id);
                type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(f.Window, ChartElementRef.ForDataLabel(1, 1));
                type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(f.Window, f.Chart.Id);
            }
            var before = f.Capture();
            var dialog = await f.OpenNamedAsync(scope == 1 ? "ShowChartDataLabelsDialogForSeries" : "ShowChartDataLabelsDialog",
                "ChartDataLabelsDialog", seriesTarget: scope == 1);
            var checkbox = Find<CheckBox>(dialog, "ChartDataLabelsLinkedNumberFormatCheck");
            (checkbox.IsChecked == true).Should().Be(!linked);
            checkbox.IsChecked = linked;
            Find<TextBox>(dialog, "ChartDataLabelsCustomNumberFormatBox").IsEnabled.Should().Be(!linked);
            Click(dialog, "ChartDataLabelsOkButton");
            await f.AwaitClosedAsync();
            await f.AssertHistoryAndRoundTripAsync(before, 1, chart => ReadLink(chart).Should().Be(linked));
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DataLabelCustomNumberFormatSurvivesHistoryAndXlsx(bool perSeries) => Run(async f =>
    {
        f.Chart.ShowDataLabels = true;
        var before = f.Capture();
        var dialog = await f.OpenNamedAsync(perSeries ? "ShowChartDataLabelsDialogForSeries" : "ShowChartDataLabelsDialog",
            "ChartDataLabelsDialog", seriesTarget: perSeries);
        Find<TextBox>(dialog, "ChartDataLabelsCustomNumberFormatBox").Text = "#,##0.000";
        Click(dialog, "ChartDataLabelsOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            if (perSeries)
                chart.SeriesDataLabelFormats.Single(p => p.SeriesIndex == 1).NumberFormatCode.Should().Be("#,##0.000");
            else
                chart.DataLabelNumberFormatCode.Should().Be("#,##0.000");
        });
    });

    [Fact]
    public Task IndividualDataLabelDialog_ChangesOnlySelectedPoint() => Run(async f =>
    {
        f.Chart.ShowDataLabels = true;
        f.Chart.PointDataLabelFormats = [new ChartPointDataLabelFormat(0, 0, FontSize: 12)];
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, ChartElementRef.ForDataLabel(1, 1));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var before = f.Capture();
        var dialog = await f.OpenNamedAsync("ShowChartDataLabelsDialog", "ChartDataLabelsDialog");
        Find<TextBox>(dialog, "ChartDataLabelsFontSizeBox").Text = "17";
        Click(dialog, "ChartDataLabelsOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.PointDataLabelFormats.Should().ContainSingle(p => p.SeriesIndex == 1 && p.PointIndex == 1 && p.FontSize == 17);
            chart.PointDataLabelFormats.Should().ContainSingle(p => p.SeriesIndex == 0 && p.PointIndex == 0 && p.FontSize == 12);
            chart.SeriesDataLabelFormats.Should().BeEmpty();
        });
    }, ChartType.Line);

    [Theory]
    [InlineData(ChartType.Line, ChartElementKind.CategoryAxisTitle, true, true, false)]
    [InlineData(ChartType.Line, ChartElementKind.CategoryAxisTitle, false, true, false)]
    [InlineData(ChartType.Line, ChartElementKind.ValueAxisTitle, true, false, false)]
    [InlineData(ChartType.Line, ChartElementKind.ValueAxisTitle, false, false, false)]
    [InlineData(ChartType.Line, ChartElementKind.SecondaryAxisTitle, true, false, true)]
    [InlineData(ChartType.Line, ChartElementKind.SecondaryAxisTitle, false, false, true)]
    [InlineData(ChartType.Bar, ChartElementKind.CategoryAxisTitle, true, false, false)]
    [InlineData(ChartType.Bar, ChartElementKind.ValueAxisTitle, false, true, false)]
    public Task AxisTitleQuickFormatting_ChangesOnlySelectedTitle(
        ChartType type, ChartElementKind kind, bool color, bool horizontal, bool secondary) => Run(async f =>
    {
        f.Chart.XAxisTitle = "X";
        f.Chart.YAxisTitle = "Y";
        f.Chart.SecondaryAxisTitle = "Secondary";
        f.Chart.ShowSecondaryAxis = true;
        f.Chart.SecondaryAxisSeriesIndexes = [1];
        f.Chart.XAxisTitleFontSize = 10;
        f.Chart.YAxisTitleFontSize = 13;
        f.Chart.SecondaryAxisTitleFontSize = 16;
        f.Chart.XAxisTitleTextColor = new CellColor(0, 114, 178);
        f.Chart.YAxisTitleTextColor = new CellColor(213, 94, 0);
        f.Chart.SecondaryAxisTitleTextColor = new CellColor(0, 158, 115);
        var oldSize = ChartAxisTitleStyle.FontSize(f.Chart, horizontal, secondary);
        var oldColor = ChartAxisTitleStyle.Color(f.Chart, WorkbookTheme.Office, horizontal, secondary);
        var windowType = typeof(ShippingMainWindow);
        windowType.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, new ChartElementRef(kind));
        windowType.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var before = f.Capture();
        windowType.GetMethod(color ? "CycleChartAxisTitleColor" : "CycleChartAxisTitleSize",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, null);
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            var sizes = new[] { chart.XAxisTitleFontSize, chart.YAxisTitleFontSize, chart.SecondaryAxisTitleFontSize };
            var colors = new[] { chart.XAxisTitleTextColor, chart.YAxisTitleTextColor, chart.SecondaryAxisTitleTextColor };
            var target = secondary ? 2 : horizontal ? 0 : 1;
            double?[] expectedSizes = [10, 13, 16];
            CellColor?[] expectedColors = [new(0, 114, 178), new(213, 94, 0), new(0, 158, 115)];
            if (color)
                expectedColors[target] = ChartQuickFormatCycler.NextSeriesColor(oldColor);
            else
                expectedSizes[target] = ChartQuickFormatCycler.NextAxisTitleFontSize(oldSize);
            sizes.Should().Equal(expectedSizes);
            colors.Should().Equal(expectedColors);
        });
    }, type);

    [Theory]
    [InlineData("CycleChartDataLabelFill", true)]
    [InlineData("CycleChartDataLabelText", false)]
    [InlineData("CycleChartDataLabelBorder", false)]
    public Task DataLabelQuickFormatting_UsesSelectedSeriesWithoutChangingOtherLabels(string method, bool hidden) => Run(async f =>
    {
        f.Chart.ShowDataLabels = true;
        var existing = new ChartSeriesDataLabelFormat(0, FontSize: 12);
        var point = new ChartPointDataLabelFormat(0, 0, FontSize: 14);
        f.Chart.SeriesDataLabelFormats = hidden ? [existing, new ChartSeriesDataLabelFormat(1, IsDeleted: true)] : [existing];
        f.Chart.PointDataLabelFormats = [point];
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, ChartElementRef.ForSeries(1));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var before = f.Capture();
        type.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, null);
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.SeriesDataLabelFormats.Should().Contain(existing);
            chart.PointDataLabelFormats.Should().Contain(point);
            var actual = chart.SeriesDataLabelFormats.Single(format => format.SeriesIndex == 1);
            if (method == "CycleChartDataLabelFill")
                actual.FillColor.Should().Be(ChartQuickFormatCycler.DefaultSeriesColor);
            else if (method == "CycleChartDataLabelText")
                actual.TextColor.Should().Be(ChartQuickFormatCycler.DefaultSeriesColor);
            else
                actual.BorderColor.Should().Be(ChartQuickFormatCycler.DefaultSeriesColor);
            ChartDataLabelTextPlanner.ShouldRenderLabel(chart, 1, 0).Should().BeTrue();
            chart.ShowDataLabels.Should().BeTrue();
        });
    }, ChartType.Line);

    [Theory]
    [InlineData("CycleChartDataLabelFill", true)]
    [InlineData("CycleChartDataLabelText", false)]
    [InlineData("CycleChartDataLabelBorder", false)]
    public Task DataLabelQuickFormatting_UsesSelectedDataPoint(string method, bool hidden) => Run(async f =>
    {
        f.Chart.ShowDataLabels = !hidden;
        var existing = new ChartPointDataLabelFormat(0, 0, FontSize: 12);
        f.Chart.PointDataLabelFormats = [existing];
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, ChartElementRef.ForDataPoint(1, 2));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var before = f.Capture();
        type.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, null);
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.PointDataLabelFormats.Should().Contain(existing);
            var actual = chart.PointDataLabelFormats.Single(format => format.SeriesIndex == 1 && format.PointIndex == 2);
            if (method == "CycleChartDataLabelFill")
                actual.FillColor.Should().Be(ChartQuickFormatCycler.DefaultSeriesColor);
            else if (method == "CycleChartDataLabelText")
                actual.TextColor.Should().Be(ChartQuickFormatCycler.DefaultSeriesColor);
            else
                actual.BorderColor.Should().Be(ChartQuickFormatCycler.DefaultSeriesColor);
            ChartDataLabelTextPlanner.ShouldRenderLabel(chart, 1, 2).Should().BeTrue();
            chart.ShowDataLabels.Should().Be(!hidden);
            chart.SeriesDataLabelFormats.Should().BeEmpty();
        });
    }, ChartType.Line);

    [Theory]
    [InlineData("CycleChartDataLabelText", ChartQuickCommand.DataLabelTextColor)]
    [InlineData("CycleChartDataLabelBorder", ChartQuickCommand.DataLabelBorder)]
    public Task DataLabelQuickFormatting_UsesSelectedSeries(string method, ChartQuickCommand command) => Run(async f =>
    {
        f.Chart.ShowDataLabels = true;
        var first = new ChartSeriesDataLabelFormat(0, FontSize: 12);
        f.Chart.SeriesDataLabelFormats = [first, new ChartSeriesDataLabelFormat(1, FontSize: 13)];
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, ChartElementRef.ForDataLabels(1));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var before = f.Capture();
        type.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, null);
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.SeriesDataLabelFormats.Single(format => format.SeriesIndex == 0).FontSize.Should().Be(12);
            var actual = chart.SeriesDataLabelFormats.Single(format => format.SeriesIndex == 1);
            actual.FontSize.Should().Be(13);
            if (command == ChartQuickCommand.DataLabelTextColor)
                actual.TextColor.Should().Be(ChartQuickFormatCycler.DefaultSeriesColor);
            else
                actual.BorderColor.Should().Be(ChartQuickFormatCycler.DefaultSeriesColor);
        });
    }, ChartType.Line);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ChartTitles_OnlyApplyToTheChartThatOpenedTheDialog(bool changeSelection) => Run(async f =>
    {
        var original = f.Chart;
        var other = new ChartModel { Title = "Other chart", Type = ChartType.Column, DataRange = original.DataRange };
        f.Sheet.Charts.Add(other);
        var before = f.Capture();
        var dialog = await f.OpenNamedAsync("ShowChartTitlesDialog", "ChartTitlesDialog");
        Find<TextBox>(dialog, "ChartTitleBox").Text = "Edited title";
        Find<CheckBox>(dialog, "ChartTitleOverlayCheck").IsChecked = true;
        if (changeSelection)
            typeof(ShippingMainWindow).GetField("_selectedDrawingObjectId", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(f.Window, other.Id);
        Click(dialog, "ChartTitlesOkButton");
        await f.AwaitClosedAsync();
        other.Title.Should().Be("Other chart");
        if (changeSelection)
            f.AssertUnchanged(before);
        else
        {
            original.Title.Should().Be("Edited title");
            original.TitleOverlay.Should().BeTrue();
            f.Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        }
    });
    [Theory]
    [InlineData("none")]
    [InlineData("title")]
    [InlineData("axis")]
    public Task ChartTitles_ShowLiveValuesAndPreserveUneditedLinks(string replace) => Run(async f =>
    {
        f.Sheet.SetCell(CellAddress.Parse("F1", f.Sheet.Id), new TextValue("Current title"));
        f.Sheet.SetCell(CellAddress.Parse("F2", f.Sheet.Id), new TextValue("Current axis"));
        f.Chart.Title = "Cached title";
        f.Chart.TitleFormula = "ChartDialogs!$F$1";
        f.Chart.XAxisTitle = "Cached axis";
        const string axisLink = """
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
              <c:tx><c:strRef><c:f>ChartDialogs!$F$2</c:f></c:strRef></c:tx>
            </c:title>
            """;
        f.Chart.XAxisTitleVerbatimXml = axisLink;
        var dialog = await f.OpenNamedAsync("ShowChartTitlesDialog", "ChartTitlesDialog");
        Find<TextBox>(dialog, "ChartTitleBox").Text.Should().Be("Current title");
        Find<TextBox>(dialog, "ChartXAxisTitleBox").Text.Should().Be("Current axis");
        if (replace == "title")
            Find<TextBox>(dialog, "ChartTitleBox").Text = "Cached title";
        if (replace == "axis")
            Find<TextBox>(dialog, "ChartXAxisTitleBox").Text = "Cached axis";
        Find<CheckBox>(dialog, "ChartTitleOverlayCheck").IsChecked = true;
        Click(dialog, "ChartTitlesOkButton");
        await f.AwaitClosedAsync();
        f.Chart.TitleFormula.Should().Be(replace == "title" ? null : "ChartDialogs!$F$1");
        f.Chart.XAxisTitleVerbatimXml.Should().Be(replace == "axis" ? null : axisLink);
        f.Chart.TitleOverlay.Should().BeTrue();
    });

    private static readonly HeadlessUnitTestSession Headless =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData("ShowChartDataLabelsDialog", "ChartDataLabels", "ChartDataLabelsCategoryCheck")]
    [InlineData("ShowChartTrendlineDialog", "ChartTrendline", "ChartTrendlineShowCheck")]
    [InlineData("ShowChartErrorBarsDialog", "ChartErrorBars", "ChartErrorBarsShowCheck")]
    public Task RibbonAdornmentDialogs_KeepEditsOnSelectedSeries(string method, string prefix, string checkId) => Run(async f =>
    {
        f.Chart.ShowDataLabels = true;
        f.Chart.ShowLinearTrendline = true;
        f.Chart.SeriesTrendlines = [new ChartSeriesTrendline { SeriesIndex = 0, Type = ChartTrendlineType.Polynomial, Order = 3 }];
        f.Chart.ShowErrorBars = true;
        f.Chart.SeriesErrorBars = [new ChartSeriesErrorBars { SeriesIndex = 0, Kind = ChartErrorBarKind.Percentage, Value = 7 }];
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, ChartElementRef.ForDataPoint(1, 0));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var before = f.Capture();
        var opener = type.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null, types: Type.EmptyTypes, modifiers: null)!;
        var pending = (Task)opener.Invoke(f.Window, null)!;
        await DrainAsync();
        var dialog = f.Window.OwnedWindows.Should().ContainSingle().Which;
        var check = Find<CheckBox>(dialog, checkId);
        check.IsChecked.Should().BeFalse();
        check.IsChecked = true;
        Click(dialog, prefix + "OkButton");
        await pending.WaitAsync(TimeSpan.FromSeconds(10));
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            if (prefix == "ChartDataLabels")
            {
                chart.ShowDataLabelCategoryName.Should().BeFalse();
                chart.SeriesDataLabelFormats.Should().ContainSingle(format => format.SeriesIndex == 1 && format.ShowCategoryName == true);
            }
            else if (prefix == "ChartTrendline")
            {
                chart.SeriesTrendlines.Should().ContainSingle(entry => entry.SeriesIndex == 0 && entry.Order == 3);
                chart.SeriesTrendlines.Should().ContainSingle(entry => entry.SeriesIndex == 1);
            }
            else
            {
                chart.SeriesErrorBars.Should().ContainSingle(entry => entry.SeriesIndex == 0 && entry.Value == 7);
                chart.SeriesErrorBars.Should().ContainSingle(entry => entry.SeriesIndex == 1);
            }
        });
    }, ChartType.Line);

    [Fact]
    public Task SeriesLabelDialog_FormatsOnlySelectedSeries() => Run(async f =>
    {
        f.Chart.ShowDataLabels = true;
        var type = typeof(ShippingMainWindow);
        var before = f.Capture();
        var pending = (Task)type.GetMethod("OpenChartElementFormatDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(f.Window, [f.Chart, ChartElementRef.ForDataLabels(1)])!;
        await DrainAsync();
        var dialog = f.Window.OwnedWindows.Should().ContainSingle().Which;
        Find<CheckBox>(dialog, "ChartDataLabelsCategoryCheck").IsChecked = true;
        Click(dialog, "ChartDataLabelsOkButton");
        await pending.WaitAsync(TimeSpan.FromSeconds(10));
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.ShowDataLabelCategoryName.Should().BeFalse();
            chart.SeriesDataLabelFormats.Should().ContainSingle(format => format.SeriesIndex == 1 && format.ShowCategoryName == true);
        });
    }, ChartType.Line);

    [Fact]
    public Task AxisPane_ChangesLabelColorAndPersistsIt() => Run(async f =>
    {
        var type = typeof(ShippingMainWindow);
        var axis = new ChartElementRef(ChartElementKind.ValueAxis);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, axis);
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, f.Chart.Id);
        type.GetMethod("ShowChartFormatPane", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, [f.Chart, axis]);
        await DrainAsync();
        var body = (StackPanel)type.GetField("_chartFormatPaneBody", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Window)!;
        var editor = body.GetVisualDescendants().OfType<TextBox>().Single(box =>
            global::Avalonia.Automation.AutomationProperties.GetName(box) == "Label text color");
        var before = f.Capture();
        editor.Focus().Should().BeTrue();
        editor.Text = "#123456";
        body.GetVisualDescendants().OfType<TextBox>().First().Focus().Should().BeTrue();
        await DrainAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
            chart.YAxisLabelTextColor.Should().Be(new CellColor(0x12, 0x34, 0x56)));
    }, ChartType.Line);

    [Fact]
    public Task ChartTitlePane_ChangesWeightAndPersistsIt() => Run(async f =>
    {
        var type = typeof(ShippingMainWindow);
        var title = new ChartElementRef(ChartElementKind.ChartTitle);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, title);
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, f.Chart.Id);
        type.GetMethod("ShowChartFormatPane", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, [f.Chart, title]);
        var body = (StackPanel)type.GetField("_chartFormatPaneBody", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Window)!;
        var before = f.Capture();
        body.Children.OfType<CheckBox>().Single().IsChecked = false;
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart => chart.ChartTitleBold.Should().BeFalse());
    }, ChartType.Line);

    [Fact]
    public Task ChartFormatPane_RefreshPreservesFocusedDraftWithoutCommitting() => Run(async f =>
    {
        var type = typeof(ShippingMainWindow);
        var element = new ChartElementRef(ChartElementKind.ChartTitle);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, element);
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, f.Chart.Id);
        type.GetMethod("ShowChartFormatPane", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, [f.Chart, element]);
        await DrainAsync();
        var body = (StackPanel)type.GetField("_chartFormatPaneBody", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Window)!;
        var editor = body.GetVisualDescendants().OfType<TextBox>().ElementAt(1);
        editor.Focus().Should().BeTrue();
        editor.Text = "24";
        editor.SelectionStart = 0;
        editor.SelectionEnd = 2;
        var before = f.Capture();
        type.GetMethod("RefreshChartFormatPane", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, null);
        await DrainAsync();
        var restored = body.GetVisualDescendants().OfType<TextBox>().ElementAt(1);
        restored.Text.Should().Be("24");
        restored.IsFocused.Should().BeTrue();
        restored.SelectionStart.Should().Be(0);
        restored.SelectionEnd.Should().Be(2);
        f.AssertUnchanged(before);
        body.GetVisualDescendants().OfType<TextBox>().First().Focus().Should().BeTrue();
        await DrainAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart => chart.ChartTitleFontSize.Should().Be(24));
    }, ChartType.Line);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task LegendPane_EditsFontFamilyAtTheSelectedLevel(bool entrySelected) => Run(async f =>
    {
        f.Chart.LegendFontFamily = "Arial";
        f.Chart.LegendEntries = [new ChartLegendEntryModel(0, null, TextFontFamily: "Courier New")];
        var type = typeof(ShippingMainWindow);
        var selected = entrySelected ? ChartElementRef.ForLegendEntry(0) : new ChartElementRef(ChartElementKind.Legend);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, selected);
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, f.Chart.Id);
        type.GetMethod("ShowChartFormatPane", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, [f.Chart, selected]);
        var body = (StackPanel)type.GetField("_chartFormatPaneBody", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Window)!;
        var editor = body.Children.OfType<StackPanel>().SelectMany(panel => panel.Children.OfType<TextBox>())
            .Single(box => box.Text == (entrySelected ? "Courier New" : "Arial"));
        var before = f.Capture();
        editor.Text = "Georgia";
        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.LegendFontFamily.Should().Be(entrySelected ? "Arial" : "Georgia");
            chart.LegendEntries.Single().TextFontFamily.Should().Be(entrySelected ? "Georgia" : "Courier New");
        });
    }, ChartType.Line);

    [Fact]
    public Task LegendPane_FormatsDefaultsWithoutChangingEntryOverrides() => Run(async f =>
    {
        f.Chart.LegendEntries = [new ChartLegendEntryModel(0, null, TextBold: false)];
        var type = typeof(ShippingMainWindow);
        var legend = new ChartElementRef(ChartElementKind.Legend);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, legend);
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, f.Chart.Id);
        type.GetMethod("ShowChartFormatPane", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, [f.Chart, legend]);
        var body = (StackPanel)type.GetField("_chartFormatPaneBody", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Window)!;
        var before = f.Capture();
        body.Children.OfType<CheckBox>().ElementAt(2).IsChecked = true;
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.LegendBold.Should().BeTrue();
            ChartLegendTextStyle.Bold(chart, ChartLegendTextStyle.Entry(chart, 0)).Should().BeFalse();
            ChartLegendTextStyle.Bold(chart, ChartLegendTextStyle.Entry(chart, 1)).Should().BeTrue();
        });
    }, ChartType.Line);

    [Fact]
    public Task LegendEntryQuickFontSize_ChangesOnlySelectedEntry() => Run(async f =>
    {
        f.Chart.LegendFontSize = 12;
        f.Chart.LegendEntries =
        [
            new ChartLegendEntryModel(0, null, TextFontSize: 10, TextItalic: true),
            new ChartLegendEntryModel(1, null, TextFontSize: 16, TextBold: true)
        ];
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, ChartElementRef.ForLegendEntry(1));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var before = f.Capture();
        type.GetMethod("CycleChartLegendFontSize", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, null);
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.LegendFontSize.Should().Be(12);
            chart.LegendEntries.Single(e => e.Index == 0).TextFontSize.Should().Be(10);
            chart.LegendEntries.Single(e => e.Index == 0).TextItalic.Should().BeTrue();
            var selected = chart.LegendEntries.Single(e => e.Index == 1);
            selected.TextFontSize.Should().Be(9);
            selected.TextBold.Should().BeTrue();
        });
    }, ChartType.Line);

    [Fact]
    public Task LegendEntryQuickFontSize_InheritsLegendSizeWhenNoOverrideExists() => Run(async f =>
    {
        f.Chart.LegendFontSize = 14;
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, ChartElementRef.ForLegendEntry(1));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var before = f.Capture();
        type.GetMethod("CycleChartLegendFontSize", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, null);
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.LegendFontSize.Should().Be(14);
            chart.LegendEntries.Single(e => e.Index == 1).TextFontSize.Should().Be(15);
        });
    }, ChartType.Line);

    [Fact]
    public Task LegendEntryPane_FormatsOnlyTheSelectedEntry() => Run(async f =>
    {
        f.Chart.LegendEntries = [new ChartLegendEntryModel(0, null, TextItalic: true)];
        var type = typeof(ShippingMainWindow);
        var entry = ChartElementRef.ForLegendEntry(1);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, entry);
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, f.Chart.Id);
        type.GetMethod("ShowChartFormatPane", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, [f.Chart, entry]);
        var body = (StackPanel)type.GetField("_chartFormatPaneBody", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Window)!;
        var before = f.Capture();
        body.Children.OfType<CheckBox>().First().IsChecked = true;
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.LegendBold.Should().BeNull();
            chart.LegendEntries.Single(e => e.Index == 0).TextItalic.Should().BeTrue();
            var selected = chart.LegendEntries.Single(e => e.Index == 1);
            selected.TextBold.Should().BeTrue();
            ChartLegendTextStyle.Bold(chart, selected).Should().BeTrue();
        });
    }, ChartType.Line);

    [Fact]
    public Task SeriesLabelPane_ChangesOnlySelectedSeries() => Run(async f =>
    {
        f.Chart.ShowDataLabels = true;
        var type = typeof(ShippingMainWindow);
        var labels = ChartElementRef.ForDataLabels(1);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, labels);
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, f.Chart.Id);
        type.GetMethod("ShowChartFormatPane", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, [f.Chart, labels]);
        var body = (StackPanel)type.GetField("_chartFormatPaneBody", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Window)!;
        var before = f.Capture();
        body.Children.OfType<CheckBox>().ElementAt(2).IsChecked = true;
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.ShowDataLabelCategoryName.Should().BeFalse();
            chart.SeriesDataLabelFormats.Should().ContainSingle(format => format.SeriesIndex == 1 && format.ShowCategoryName == true);
            ChartDataLabelTextPlanner.ShouldRenderLabel(chart, 1, 0).Should().BeTrue();
        });
    }, ChartType.Line);

    [Fact]
    public Task PointFormatPane_ChangesOnlySelectedMarker() => Run(async f =>
    {
        f.Chart.PointMarkerFormats.Add(new ChartPointMarkerFormat(0, 0, ChartMarkerStyle.Diamond));
        var type = typeof(ShippingMainWindow);
        var point = ChartElementRef.ForDataPoint(1, 2);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, point);
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, f.Chart.Id);
        type.GetMethod("ShowChartFormatPane", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, [f.Chart, point]);
        var body = (StackPanel)type.GetField("_chartFormatPaneBody", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Window)!;
        var style = body.GetVisualDescendants().OfType<ComboBox>().Single();
        var before = f.Capture();
        style.SelectedIndex = 3; // Automatic, None, Circle, Square
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.PointMarkerFormats.Should().ContainSingle(format => format.SeriesIndex == 1 && format.PointIndex == 2 && format.MarkerStyle == ChartMarkerStyle.Square);
            chart.PointMarkerFormats.Should().ContainSingle(format => format.SeriesIndex == 0 && format.PointIndex == 0 && format.MarkerStyle == ChartMarkerStyle.Diamond);
            chart.SeriesFormats.Should().BeEmpty();
        });
    }, ChartType.Line);

    [Fact]
    public Task PointLabelPane_ChangesOnlySelectedPoint() => Run(async f =>
    {
        f.Chart.PointDataLabelFormats.Add(new ChartPointDataLabelFormat(0, 0, FontSize: 12));
        var type = typeof(ShippingMainWindow);
        var point = ChartElementRef.ForDataLabel(1, 2);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, point);
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, f.Chart.Id);
        type.GetMethod("ShowChartFormatPane", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, [f.Chart, point]);
        var body = (StackPanel)type.GetField("_chartFormatPaneBody", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(f.Window)!;
        var category = body.Children.OfType<CheckBox>().ElementAt(2);
        var before = f.Capture();
        category.IsChecked = true;
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.PointDataLabelFormats.Should().ContainSingle(format => format.SeriesIndex == 1 && format.PointIndex == 2 && format.ShowCategoryName == true);
            chart.PointDataLabelFormats.Should().ContainSingle(format => format.SeriesIndex == 0 && format.PointIndex == 0 && format.FontSize == 12);
            ChartDataLabelTextPlanner.ShouldRenderLabel(chart, 1, 2).Should().BeTrue();
            chart.ShowDataLabels.Should().BeFalse();
        });
    }, ChartType.Line);

    [Fact]
    public Task PointLabelQuickCommand_FormatsSelectedPointAndKeepsOtherLabels() => Run(async f =>
    {
        var existing = new ChartPointDataLabelFormat(0, 0, FontSize: 12);
        f.Chart.PointDataLabelFormats.Add(existing);
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, ChartElementRef.ForDataPoint(1, 2));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        type.GetMethod("ShowChartFormatPane", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(f.Window, [f.Chart, ChartElementRef.ForDataPoint(1, 2)]);
        var body = (StackPanel)type.GetField("_chartFormatPaneBody", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(f.Window)!;
        var button = body.Children.OfType<Button>()
            .Single(control => AutomationProperties.GetAutomationId(control) == "FormatSelectedPointLabel");
        var before = f.Capture();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        body.Children.OfType<Button>().Single(control => AutomationProperties.GetAutomationId(control) == "FormatSelectedPointLabel")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await f.AssertHistoryAndRoundTripAsync(before, 2, chart =>
        {
            chart.PointDataLabelFormats.Should().Contain(existing);
            chart.PointDataLabelFormats.Should().ContainSingle(format =>
                format.SeriesIndex == 1 && format.PointIndex == 2 && format.FontSize == 10);
        });
    }, ChartType.Line);

    [Fact]
    public Task SecondaryAxisToggle_EnablesLastSeriesAndSurvivesHistoryAndSave() => Run(async f =>
    {
        f.Chart.ShowSecondaryAxis.Should().BeFalse();
        var before = f.Capture();
        var invoke = typeof(ShippingMainWindow).GetMethod("CycleChartSecondaryAxis", BindingFlags.Instance | BindingFlags.NonPublic)!;
        invoke.Invoke(f.Window, null);
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.ShowSecondaryAxis.Should().BeTrue();
            chart.SecondaryAxisSeriesIndexes.Should().Equal(2);
        });
    });

    [Theory]
    [InlineData(ChartElementKind.Series)]
    [InlineData(ChartElementKind.DataPoint)]
    public Task SecondaryAxisQuickCommand_TogglesSelectedSeriesOnly(ChartElementKind kind) => Run(async f =>
    {
        f.Chart.ShowSecondaryAxis = true;
        f.Chart.SecondaryAxisSeriesIndexes = [2];
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, new ChartElementRef(kind, 1));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var before = f.Capture();
        var invoke = type.GetMethod("CycleChartSecondaryAxisSeries", BindingFlags.Instance | BindingFlags.NonPublic)!;
        invoke.Invoke(f.Window, null);
        f.Chart.SecondaryAxisSeriesIndexes.Should().Equal(1, 2);
        invoke.Invoke(f.Window, null);
        await f.AssertHistoryAndRoundTripAsync(before, 2, chart =>
        {
            chart.ShowSecondaryAxis.Should().BeTrue();
            chart.SecondaryAxisSeriesIndexes.Should().Equal(2);
        });
    }, ChartType.Line);

    [Theory]
    [InlineData(ChartElementKind.Series)]
    [InlineData(ChartElementKind.DataPoint)]
    public Task ComboSeriesQuickCommand_TogglesSelectedSeriesOnly(ChartElementKind kind) => Run(async f =>
    {
        f.Chart.UseComboLineForSecondarySeries = true;
        f.Chart.ComboLineSeriesIndexes = [2];
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, new ChartElementRef(kind, 1));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var before = f.Capture();
        var invoke = type.GetMethod("CycleChartComboSeries", BindingFlags.Instance | BindingFlags.NonPublic)!;
        invoke.Invoke(f.Window, null);
        f.Chart.ComboLineSeriesIndexes.Should().Equal(1, 2);
        invoke.Invoke(f.Window, null);
        await f.AssertHistoryAndRoundTripAsync(before, 2, chart =>
        {
            chart.UseComboLineForSecondarySeries.Should().BeTrue();
            chart.ComboLineSeriesIndexes.Should().Equal(2);
        });
    });

    [Theory]
    [InlineData("CycleChartSeriesWidth", ChartElementKind.Series)]
    [InlineData("CycleChartSeriesDash", ChartElementKind.DataPoint)]
    [InlineData("CycleChartMarkerSize", ChartElementKind.Series)]
    public Task QuickSeriesFormatting_UsesSelectedSeries(string method, ChartElementKind kind) => Run(async f =>
    {
        var first = new ChartSeriesFormat(0, StrokeThickness: 2, DashStyle: ChartLineDashStyle.Solid, MarkerSize: 5);
        var second = new ChartSeriesFormat(1, StrokeThickness: 2.25, DashStyle: ChartLineDashStyle.Dash, MarkerSize: 7);
        f.Chart.SeriesFormats.AddRange([first, second]);
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, new ChartElementRef(kind, 1));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var before = f.Capture();
        type.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, null);
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            var unchanged = chart.SeriesFormats.Single(format => format.SeriesIndex == 0);
            unchanged.StrokeThickness.Should().Be(first.StrokeThickness);
            unchanged.MarkerSize.Should().Be(first.MarkerSize);
            var actual = chart.SeriesFormats.Single(format => format.SeriesIndex == 1);
            actual.StrokeThickness.Should().Be(method == "CycleChartSeriesWidth" ? 3 : second.StrokeThickness);
            actual.DashStyle.Should().Be(method == "CycleChartSeriesDash" ? ChartLineDashStyle.Dot : second.DashStyle);
            actual.MarkerSize.Should().Be(method == "CycleChartMarkerSize" ? 9 : second.MarkerSize);
        });
    }, ChartType.Line);

    [Fact]
    public Task ChartTypePicker_SelectsAndReturnsVolumeStockSubtype() => Run(async f =>
    {
        var method = typeof(ShippingMainWindow).GetMethod("ShowChartTypePickerAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var pending = (Task<ChartTypePickerOptionPlan?>)method.Invoke(f.Window, [f.Chart])!;
        await DrainAsync();
        var dialog = f.Window.OwnedWindows.Should().ContainSingle().Which;
        var categories = Find<ListBox>(dialog, "ChangeChartTypeCategoryList");
        categories.SelectedItem = categories.Items.OfType<ChartTypePickerCategoryPlan>()
            .Single(item => item.NameKey == "ChartTypeCategory_Stock");
        var options = Find<ListBox>(dialog, "ChangeChartTypeSubtypeGallery");
        options.Items.OfType<ChartTypePickerOptionPlan>().Should().HaveCount(4);
        options.SelectedItem = options.Items.OfType<ChartTypePickerOptionPlan>()
            .Single(item => item.StockSubtype == StockChartSubtype.VolumeOpenHighLowClose);
        Click(dialog, "ChangeChartTypeOkButton");
        (await pending.WaitAsync(TimeSpan.FromSeconds(5)))!.StockSubtype.Should()
            .Be(StockChartSubtype.VolumeOpenHighLowClose);
    });

    [Theory]
    [InlineData(ChartElementKind.Series)]
    [InlineData(ChartElementKind.DataPoint)]
    public Task FormatSelectedSeries_OpensAtItsSeriesIndex(ChartElementKind kind) => Run(async f =>
    {
        var type = typeof(ShippingMainWindow);
        type.GetField("_selectedChartElement", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, new ChartElementRef(kind, 1));
        type.GetField("_selectedChartElementChartId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(f.Window, f.Chart.Id);
        var dialog = await f.OpenNamedAsync("ShowChartSeriesFormatDialog", "ChartSeriesFormatDialog");
        Find<ComboBox>(dialog, "ChartSeriesFormatSeriesCombo").SelectedIndex.Should().Be(1);
        dialog.Close();
        await f.AwaitClosedAsync();
    });

    [Theory]
    [InlineData(ChartElementKind.Series)]
    [InlineData(ChartElementKind.DataPoint)]
    public Task FormatElement_UsesRequestedTargetEvenWithoutStoredSelection(ChartElementKind kind) => Run(async f =>
    {
        var method = typeof(ShippingMainWindow).GetMethod("OpenChartElementFormatDialogAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var element = kind == ChartElementKind.DataPoint
            ? ChartElementRef.ForDataPoint(2, 1)
            : new ChartElementRef(kind, 2);
        var pending = (Task)method.Invoke(f.Window, [f.Chart, element])!;
        await DrainAsync();
        var dialog = f.Window.OwnedWindows.Should().ContainSingle().Which;
        try
        {
            if (kind == ChartElementKind.DataPoint)
                AutomationProperties.GetAutomationId(dialog).Should().Be("ChartPointFormatDialog");
            else
                Find<ComboBox>(dialog, "ChartSeriesFormatSeriesCombo").SelectedIndex.Should().Be(2);
        }
        finally
        {
            dialog.Close();
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FormatComboPoint_UsesOverlayMarkerControls(bool scatter) => Run(async f =>
    {
        if (scatter)
            f.Chart.ComboScatterSeriesIndexes = [1];
        else
        {
            f.Chart.UseComboLineForSecondarySeries = true;
            f.Chart.ComboLineSeriesIndexes = [1];
        }
        var method = typeof(ShippingMainWindow).GetMethod("OpenChartElementFormatDialogAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var pending = (Task)method.Invoke(f.Window, [f.Chart, ChartElementRef.ForDataPoint(1, 2)])!;
        await DrainAsync();
        var dialog = f.Window.OwnedWindows.Should().ContainSingle().Which;
        var style = Find<ComboBox>(dialog, "ChartPointMarkerStyle");
        style.IsEffectivelyVisible.Should().BeTrue();
        style.SelectedItem = ChartMarkerStyle.Diamond;
        Click(dialog, "ChartPointFormatOkButton");
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        f.Chart.PointMarkerFormats.Should().ContainSingle(p => p.SeriesIndex == 1 && p.PointIndex == 2 && p.MarkerStyle == ChartMarkerStyle.Diamond);
    }, ChartType.Column);

    [Theory]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Column)]
    public Task FormatDataPoint_ChangesOnlyRequestedPoint_AndSupportsUndoAndSave(ChartType type) => Run(async f =>
    {
        f.Chart.PointFillColors.Add(new ChartPointFillFormat(0, 0, new CellColor(1, 2, 3)));
        var before = f.Capture();
        var method = typeof(ShippingMainWindow).GetMethod("OpenChartElementFormatDialogAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var pending = (Task)method.Invoke(f.Window, [f.Chart, ChartElementRef.ForDataPoint(1, 2)])!;
        await DrainAsync();
        var dialog = f.Window.OwnedWindows.Should().ContainSingle().Which;
        AutomationProperties.GetAutomationId(dialog).Should().Be("ChartPointFormatDialog");
        if (type == ChartType.Line)
        {
            Find<TextBox>(dialog, "ChartPointMarkerFillTextBox").Text = "#445566";
            Find<TextBox>(dialog, "ChartPointMarkerBorderTextBox").Text = "#778899";
            Find<TextBox>(dialog, "ChartPointMarkerBorderWidth").Text = "2";
            Find<TextBox>(dialog, "ChartPointMarkerSize").Text = "8";
            Find<ComboBox>(dialog, "ChartPointMarkerStyle").SelectedItem = ChartMarkerStyle.Diamond;
        }
        else
            Find<TextBox>(dialog, "ChartPointFillTextBox").Text = "#112233";
        Click(dialog, "ChartPointFormatOkButton");
        await DrainAsync();
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        f.Window.OwnedWindows.Should().BeEmpty();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.PointFillColors.Should().ContainSingle(p => p.SeriesIndex == 0 && p.PointIndex == 0).Which.FillColor.Should().Be(new CellColor(1, 2, 3));
            if (type == ChartType.Column)
            {
                chart.PointFillColors.Should().ContainSingle(p => p.SeriesIndex == 1 && p.PointIndex == 2).Which.FillColor.Should().Be(new CellColor(17, 34, 51));
                return;
            }
            var marker = chart.PointMarkerFormats.Should().ContainSingle(p => p.SeriesIndex == 1 && p.PointIndex == 2).Which;
            marker.MarkerStyle.Should().Be(ChartMarkerStyle.Diamond);
            marker.MarkerSize.Should().Be(8);
            marker.FillColor.Should().Be(new CellColor(68, 85, 102));
            marker.BorderColor.Should().Be(new CellColor(119, 136, 153));
            marker.BorderThickness.Should().Be(2);
        });
    }, type);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Trendline_NameForecastAndInterceptSurviveHistoryAndXlsx(bool clear) => Run(async f =>
    {
        f.Chart.ShowLinearTrendline = true;
        f.Chart.SeriesTrendlines = [new ChartSeriesTrendline
        {
            SeriesIndex = 1, Name = "Original", Forward = 2, Backward = 1, Intercept = 3,
        }];
        var before = f.Capture();
        var dialog = await f.OpenNamedAsync("ShowChartTrendlineDialog", "ChartTrendlineDialog", seriesTarget: true);
        Find<TextBox>(dialog, "ChartTrendlineNameBox").Text.Should().Be("Original");
        Find<TextBox>(dialog, "ChartTrendlineNameBox").Text = clear ? "" : "Forecast";
        Find<TextBox>(dialog, "ChartTrendlineForwardBox").Text = clear ? "" : "4.5";
        Find<TextBox>(dialog, "ChartTrendlineBackwardBox").Text = clear ? "" : "2";
        Find<TextBox>(dialog, "ChartTrendlineInterceptBox").Text = clear ? "" : "-3";
        Click(dialog, "ChartTrendlineOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            var trend = chart.ResolveTrendline(1)!;
            trend.TrendlineName.Should().Be(clear ? null : "Forecast");
            trend.TrendlineForward.Should().Be(clear ? null : 4.5);
            trend.TrendlineBackward.Should().Be(clear ? null : 2);
            trend.TrendlineIntercept.Should().Be(clear ? null : -3);
        });
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Trendline_LabelNumberFormatSurvivesHistoryAndXlsx(bool clear) => Run(async f =>
    {
        f.Chart.ShowLinearTrendline = true;
        f.Chart.SeriesTrendlines = [new ChartSeriesTrendline
        {
            SeriesIndex = 1, ShowEquation = true, ShowRSquared = true,
            LabelNumberFormatCode = "0.000", LabelNumberFormatSourceLinked = true
        }];
        var before = f.Capture();
        var dialog = await f.OpenNamedAsync("ShowChartTrendlineDialog", "ChartTrendlineDialog", seriesTarget: true);
        var format = Find<TextBox>(dialog, "ChartTrendlineLabelFormatBox");
        format.Text.Should().Be("0.000");
        format.Text = clear ? "" : "0.00%";
        Click(dialog, "ChartTrendlineOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            var trend = chart.ResolveTrendline(1)!;
            trend.TrendlineLabelNumberFormatCode.Should().Be(clear ? null : "0.00%");
            trend.TrendlineLabelNumberFormatSourceLinked.Should().Be(clear ? null : false);
        });
    });

    [Fact]
    public Task Trendline_AdditionalForecastEditsPreserveOtherTrendlines() => Run(async f =>
    {
        f.Chart.ShowLinearTrendline = true;
        f.Chart.SeriesTrendlines = [new ChartSeriesTrendline { SeriesIndex = 1, Name = "Primary" }];
        f.Chart.AdditionalSeriesTrendlinesXml = [new ChartSeriesRawXmlEntry(1,
            """<trendline xmlns="http://schemas.openxmlformats.org/drawingml/2006/chart"><name>Extra</name><trendlineType val="linear"/><forward val="1"/><extLst><ext uri="test"/></extLst></trendline>""")];
        var before = f.Capture();
        var method = typeof(ShippingMainWindow).GetMethod("ShowChartTrendlineDialog", BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null, types: [typeof(int?), typeof(int)], modifiers: null)!;
        var pending = (Task)method.Invoke(f.Window, [(int?)1, 1])!;
        await DrainAsync();
        var dialog = f.Window.OwnedWindows.Should().ContainSingle().Which;
        Find<TextBox>(dialog, "ChartTrendlineNameBox").Text = "Extra forecast";
        Find<TextBox>(dialog, "ChartTrendlineForwardBox").Text = "3";
        Find<TextBox>(dialog, "ChartTrendlineLabelFormatBox").Text = "0.00";
        Click(dialog, "ChartTrendlineOkButton");
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.ResolveTrendline(1)!.TrendlineName.Should().Be("Primary");
            var raw = chart.AdditionalSeriesTrendlinesXml.Should().ContainSingle().Which.RawXml;
            raw.Should().Contain("extLst");
            var extra = ChartTrendlineXmlReader.Read(raw, 1)!;
            extra.Name.Should().Be("Extra forecast");
            extra.Forward.Should().Be(3);
            extra.LabelNumberFormatCode.Should().Be("0.00");
            extra.LabelNumberFormatSourceLinked.Should().BeFalse();
        });
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ErrorBars_PreservedScatterAxisCanBeEditedOrRemoved(bool remove) => Run(async f =>
    {
        f.Chart.Type = ChartType.Scatter;
        f.Chart.ShowErrorBars = true;
        f.Chart.SeriesErrorBars = [new ChartSeriesErrorBars
        {
            SeriesIndex = 1, AxisDirection = ChartErrorBarAxisDirection.Y,
            Kind = ChartErrorBarKind.FixedValue, Value = 3,
        }];
        f.Chart.AdditionalSeriesErrorBarsXml = [new ChartSeriesRawXmlEntry(1,
            """<errBars xmlns="http://schemas.openxmlformats.org/drawingml/2006/chart"><errDir val="x"/><errBarType val="both"/><errValType val="fixedVal"/><val val="6"/></errBars>""")];
        var before = f.Capture();
        var dialog = await f.OpenAsync("error", perSeries: true);
        Find<ComboBox>(dialog, "ChartErrorBarsAxisCombo").SelectedItem = ChartErrorBarAxisDirection.X;
        Find<TextBox>(dialog, "ChartErrorBarsValueBox").Text.Should().Be("6");
        if (remove)
            Find<CheckBox>(dialog, "ChartErrorBarsShowCheck").IsChecked = false;
        else
            Find<TextBox>(dialog, "ChartErrorBarsValueBox").Text = "8";
        Click(dialog, "ChartErrorBarsOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            var bars = chart.SeriesErrorBars.Concat(chart.AdditionalSeriesErrorBarsXml
                .Select(entry => ChartErrorBarXmlReader.Read(entry.RawXml, entry.SeriesIndex))
                .OfType<ChartSeriesErrorBars>()).Where(entry => entry.SeriesIndex == 1).ToArray();
            bars.Single(entry => entry.AxisDirection == ChartErrorBarAxisDirection.Y).Value.Should().Be(3);
            if (remove)
                bars.Should().NotContain(entry => entry.AxisDirection == ChartErrorBarAxisDirection.X);
            else
                bars.Single(entry => entry.AxisDirection == ChartErrorBarAxisDirection.X).Value.Should().Be(8);
        });
    });

    [Fact]
    public Task ErrorBars_ScatterAxesCanBeEditedTogetherAndRoundTrip() => Run(async f =>
    {
        f.Chart.Type = ChartType.Scatter;
        f.Chart.ShowErrorBars = true;
        f.Chart.SeriesErrorBars = [new ChartSeriesErrorBars
        {
            SeriesIndex = 1, AxisDirection = ChartErrorBarAxisDirection.Y,
            Kind = ChartErrorBarKind.FixedValue, Value = 3,
        }];
        var before = f.Capture();
        var dialog = await f.OpenAsync("error", perSeries: true);
        var axis = Find<ComboBox>(dialog, "ChartErrorBarsAxisCombo");
        var kind = Find<ComboBox>(dialog, "ChartErrorBarsKindCombo");
        var value = Find<TextBox>(dialog, "ChartErrorBarsValueBox");
        axis.SelectedItem.Should().Be(ChartErrorBarAxisDirection.Y);
        value.Text.Should().Be("3");
        axis.SelectedItem = ChartErrorBarAxisDirection.X;
        Find<CheckBox>(dialog, "ChartErrorBarsShowCheck").IsChecked = true;
        kind.SelectedItem = kind.Items.OfType<ChartErrorBarKindChoice>().Single(item => item.Kind == ChartErrorBarKind.FixedValue);
        value.Text = "7";
        axis.SelectedItem = ChartErrorBarAxisDirection.Y;
        value.Text = "4";
        axis.SelectedItem = ChartErrorBarAxisDirection.X;
        value.Text.Should().Be("7", "switching axes retains pending edits");
        Click(dialog, "ChartErrorBarsOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            var bars = chart.SeriesErrorBars
                .Concat(chart.AdditionalSeriesErrorBarsXml.Select(entry => ChartErrorBarXmlReader.Read(entry.RawXml, entry.SeriesIndex))
                    .OfType<ChartSeriesErrorBars>())
                .Where(entry => entry.SeriesIndex == 1).ToArray();
            bars.Should().HaveCount(2);
            bars.Single(entry => entry.AxisDirection == ChartErrorBarAxisDirection.X).Value.Should().Be(7);
            bars.Single(entry => entry.AxisDirection == ChartErrorBarAxisDirection.Y).Value.Should().Be(4);
        });
    });

    [Fact]
    public Task ErrorBars_SwitchingAxesPreservesAmountsForEachKind() => Run(async f =>
    {
        f.Chart.Type = ChartType.Scatter;
        var dialog = await f.OpenAsync("error");
        var axis = Find<ComboBox>(dialog, "ChartErrorBarsAxisCombo");
        var kind = Find<ComboBox>(dialog, "ChartErrorBarsKindCombo");
        var value = Find<TextBox>(dialog, "ChartErrorBarsValueBox");
        void SelectKind(ChartErrorBarKind selected) =>
            kind.SelectedItem = kind.Items.OfType<ChartErrorBarKindChoice>().Single(item => item.Kind == selected);

        SelectKind(ChartErrorBarKind.FixedValue);
        value.Text = "7";
        SelectKind(ChartErrorBarKind.Percentage);
        value.Text = "12";
        axis.SelectedItem = ChartErrorBarAxisDirection.X;
        SelectKind(ChartErrorBarKind.FixedValue);
        value.Text = "9";
        axis.SelectedItem = ChartErrorBarAxisDirection.Y;
        value.Text.Should().Be("12");
        SelectKind(ChartErrorBarKind.FixedValue);
        value.Text.Should().Be("7");
        axis.SelectedItem = ChartErrorBarAxisDirection.X;
        SelectKind(ChartErrorBarKind.FixedValue);
        value.Text.Should().Be("9");
        Click(dialog, "ChartErrorBarsCancelButton");
        await f.AwaitClosedAsync();
    });

    [Fact]
    public Task ErrorBars_EditingImportedAxesPreservesUnmodeledXml() => Run(async f =>
    {
        const string yXml = """<errBars xmlns="http://schemas.openxmlformats.org/drawingml/2006/chart"><errDir val="y"/><errBarType val="both"/><errValType val="fixedVal"/><val val="3"/><extLst><ext uri="y-extension"/></extLst></errBars>""";
        const string xXml = """<errBars xmlns="http://schemas.openxmlformats.org/drawingml/2006/chart"><errDir val="x"/><errBarType val="both"/><errValType val="fixedVal"/><val val="6"/><extLst><ext uri="x-extension"/></extLst></errBars>""";
        f.Chart.Type = ChartType.Scatter;
        f.Chart.ShowErrorBars = true;
        f.Chart.SeriesErrorBars = [ChartErrorBarXmlReader.Read(yXml, 1)!];
        f.Chart.AdditionalSeriesErrorBarsXml = [new ChartSeriesRawXmlEntry(1, xXml)];
        var before = f.Capture();
        var dialog = await f.OpenAsync("error", perSeries: true);
        Find<TextBox>(dialog, "ChartErrorBarsValueBox").Text = "4";
        Find<ComboBox>(dialog, "ChartErrorBarsAxisCombo").SelectedItem = ChartErrorBarAxisDirection.X;
        Find<TextBox>(dialog, "ChartErrorBarsValueBox").Text = "8";
        Click(dialog, "ChartErrorBarsOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            var bars = chart.SeriesErrorBars.Concat(chart.AdditionalSeriesErrorBarsXml
                .Select(entry => ChartErrorBarXmlReader.Read(entry.RawXml, entry.SeriesIndex))
                .OfType<ChartSeriesErrorBars>()).Where(entry => entry.SeriesIndex == 1).ToArray();
            var y = bars.Single(entry => entry.AxisDirection == ChartErrorBarAxisDirection.Y);
            var x = bars.Single(entry => entry.AxisDirection == ChartErrorBarAxisDirection.X);
            y.Value.Should().Be(4);
            x.Value.Should().Be(8);
            y.PreservedXml.Should().Contain("y-extension");
            x.PreservedXml.Should().Contain("x-extension");
        });
    });

    [Fact]
    public Task ErrorBars_StandardDeviationMultiplierSurvivesHistoryAndXlsx() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("error");
        var kind = Find<ComboBox>(dialog, "ChartErrorBarsKindCombo");
        var amount = Find<TextBox>(dialog, "ChartErrorBarsValueBox");
        kind.SelectedItem = kind.Items.OfType<ChartErrorBarKindChoice>().Single(item => item.Kind == ChartErrorBarKind.StdDev);
        amount.IsVisible.Should().BeTrue();
        amount.Text.Should().Be("1");
        amount.Text = "2.5";
        kind.SelectedItem = kind.Items.OfType<ChartErrorBarKindChoice>().Single(item => item.Kind == ChartErrorBarKind.StandardError);
        amount.IsVisible.Should().BeFalse();
        kind.SelectedItem = kind.Items.OfType<ChartErrorBarKindChoice>().Single(item => item.Kind == ChartErrorBarKind.StdDev);
        amount.Text.Should().Be("2.5");
        Find<CheckBox>(dialog, "ChartErrorBarsShowCheck").IsChecked = true;
        Click(dialog, "ChartErrorBarsOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.ErrorBarKind.Should().Be(ChartErrorBarKind.StdDev);
            chart.ErrorBarValue.Should().Be(2.5);
        });
    });

    [Fact]
    public Task ErrorBars_CustomRangesCanBePickedAcrossSheets() => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("error");
        var kind = Find<ComboBox>(dialog, "ChartErrorBarsKindCombo");
        kind.SelectedItem = kind.Items.OfType<ChartErrorBarKindChoice>().Single(item => item.Kind == ChartErrorBarKind.Custom);
        var source = f.Session.Workbook.Sheets.Single(sheet => sheet.Name == "OtherCharts");
        foreach (var (pickerId, boxId, range) in new[]
        {
            ("ChartErrorBarsPlusPicker", "ChartErrorBarsPlusRange", "B2:B4"),
            ("ChartErrorBarsMinusPicker", "ChartErrorBarsMinusRange", "C2:C4"),
        })
        {
            Click(dialog, pickerId);
            f.Session.SelectSheet(source.Id);
            f.Session.SelectRange(GridRange.Parse(range, source.Id));
            f.Window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            Find<TextBox>(dialog, boxId).Text.Should().StartWith("OtherCharts!");
            f.Session.ActiveSheet.Id.Should().Be(f.Sheet.Id);
        }
        Find<CheckBox>(dialog, "ChartErrorBarsShowCheck").IsChecked = true;
        Click(dialog, "ChartErrorBarsOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.ErrorBarKind.Should().Be(ChartErrorBarKind.Custom);
            chart.ErrorBarPlusRangeFormula.Should().Contain("OtherCharts!");
            chart.ErrorBarMinusRangeFormula.Should().Contain("OtherCharts!");
        });
    });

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

    [Fact]
    public Task SecondaryAxisDialogEditsLabelAndLineStylesIndependently() => Run(async f =>
    {
        f.Chart.ShowSecondaryAxis = true;
        f.Chart.SecondaryAxisSeriesIndexes = [1];
        f.Chart.YAxisLabelTextColor = new CellColor(1, 2, 3);
        f.Chart.YAxisLineColor = new CellColor(4, 5, 6);
        var before = f.Capture();
        var method = typeof(ShippingMainWindow).GetMethod("ShowChartAxisFormatDialog", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var pending = (Task)method.Invoke(f.Window, [false, "Axis", true])!;
        await DrainAsync();
        var dialog = f.Window.OwnedWindows.Should().ContainSingle().Which;
        Find<TextBox>(dialog, ColorTextBoxId("ChartAxisLabelColorBox")).Text = "#112233";
        Find<TextBox>(dialog, "ChartAxisLabelFontSizeBox").Text = "18";
        Find<TextBox>(dialog, ColorTextBoxId("ChartAxisLineColorBox")).Text = "#445566";
        Find<TextBox>(dialog, "ChartAxisLineWidthBox").Text = "3.5";
        Find<CheckBox>(dialog, "ChartAxisLabelsCheck").IsChecked = false;
        Click(dialog, "ChartAxisFormatOkButton");
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.SecondaryAxisLabelTextColor.Should().Be(new CellColor(0x11, 0x22, 0x33));
            chart.SecondaryAxisLabelFontSize.Should().Be(18);
            chart.SecondaryAxisLineColor.Should().Be(new CellColor(0x44, 0x55, 0x66));
            chart.SecondaryAxisLineThickness.Should().Be(3.5);
            chart.SecondaryAxisShowLabels.Should().BeFalse();
            chart.YAxisLabelTextColor.Should().Be(new CellColor(1, 2, 3));
            chart.YAxisLineColor.Should().Be(new CellColor(4, 5, 6));
            chart.ShowYAxisLabels.Should().BeTrue();
        });
    });

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public Task AxisSourceLinkCanBeEnabledAndDisabled(bool xAxis, bool secondary) => Run(async f =>
    {
        f.Chart.Type = ChartType.Scatter;
        f.Chart.ShowSecondaryAxis = true;
        f.Chart.SecondaryAxisSeriesIndexes = [1];
        bool? ReadLink(ChartModel chart) => secondary ? chart.SecondaryAxisNumberFormatSourceLinked
            : xAxis ? chart.XAxisNumberFormatSourceLinked : chart.YAxisNumberFormatSourceLinked;

        foreach (var linked in new[] { true, false })
        {
            var before = f.Capture();
            var method = typeof(ShippingMainWindow).GetMethod("ShowChartAxisFormatDialog", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var pending = (Task)method.Invoke(f.Window, [xAxis, "Axis", secondary])!;
            await DrainAsync();
            var dialog = f.Window.OwnedWindows.Should().ContainSingle().Which;
            var checkbox = Find<CheckBox>(dialog, "ChartAxisLinkedNumberFormatCheck");
            (checkbox.IsChecked == true).Should().Be(!linked);
            checkbox.IsChecked = linked;
            Find<TextBox>(dialog, "ChartAxisCustomNumberFormatBox").IsEnabled.Should().Be(!linked);
            Click(dialog, "ChartAxisFormatOkButton");
            await pending.WaitAsync(TimeSpan.FromSeconds(5));
            await f.AssertHistoryAndRoundTripAsync(before, 1, chart => ReadLink(chart).Should().Be(linked));
        }
    });

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public Task AxisCustomNumberFormatSurvivesHistoryAndXlsx(bool xAxis, bool secondary) => Run(async f =>
    {
        f.Chart.Type = ChartType.Scatter;
        f.Chart.ShowSecondaryAxis = true;
        f.Chart.SecondaryAxisSeriesIndexes = [1];
        var before = f.Capture();
        var method = typeof(ShippingMainWindow).GetMethod("ShowChartAxisFormatDialog", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var pending = (Task)method.Invoke(f.Window, [xAxis, "Axis", secondary])!;
        await DrainAsync();
        var dialog = f.Window.OwnedWindows.Should().ContainSingle().Which;
        Find<TextBox>(dialog, "ChartAxisCustomNumberFormatBox").Text = "0.000";
        Click(dialog, "ChartAxisFormatOkButton");
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            (secondary ? chart.SecondaryAxisNumberFormatCode : xAxis ? chart.XAxisNumberFormatCode : chart.YAxisNumberFormatCode)
                .Should().Be("0.000");
            (xAxis ? chart.YAxisNumberFormatCode : chart.XAxisNumberFormatCode).Should().NotBe("0.000");
        });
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
    public Task Axis_PositionAndReverseOrderRoundTripAndUndo(bool useXAxis) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync(useXAxis ? "x" : "y");
        Find<ComboBox>(dialog, "ChartAxisCrossesCombo").SelectedIndex = 3;
        Find<TextBox>(dialog, "ChartAxisCrossesAtBox").Text = "2.5";
        Find<CheckBox>(dialog, "ChartAxisReverseOrderCheck").IsChecked = true;
        Click(dialog, "ChartAxisFormatOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
            ChartAxisPositionSettings.Read(chart, useXAxis).Should()
                .Be(new ChartAxisPositionSettings(ChartAxisCrosses.Custom, 2.5, true)));
    }, useXAxis ? ChartType.Scatter : ChartType.Column);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Axis_DisplayUnits_CustomCaptionRoundTripsAndUndoes(bool useXAxis) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync(useXAxis ? "x" : "y");
        Find<ComboBox>(dialog, "ChartAxisDisplayUnitCombo").SelectedIndex = 1;
        var custom = Find<TextBox>(dialog, "ChartAxisCustomDisplayUnitBox");
        custom.Text = "-1";
        Click(dialog, "ChartAxisFormatOkButton");
        await DismissWarningAndAssertFocusAsync(f, dialog, custom, "ChartFormatPane_InvalidCustomDisplayUnit", before);
        custom.Text = "2500";
        Find<CheckBox>(dialog, "ChartAxisShowDisplayUnitLabelCheck").IsChecked = true;
        Click(dialog, "ChartAxisFormatOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            var settings = ChartAxisDisplayUnitSettings.Read(chart, useXAxis);
            settings.Unit.Should().BeNull();
            settings.CustomUnit.Should().Be(2500);
            settings.ShowLabel.Should().BeTrue();
        });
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
    public Task SelectData_CanUseNamedRangeOnAnotherWorksheet() => Run(async f =>
    {
        var before = f.Capture();
        var other = f.Session.Workbook.GetSheet("OtherCharts")!;
        var source = new GridRange(CellAddress.Parse("A1", other.Id), CellAddress.Parse("B2", other.Id));
        f.Session.Workbook.DefineNamedRange("OtherData", source);
        var dialog = await f.OpenAsync("data");
        Find<TextBox>(dialog, "SelectChartDataRangeBox").Text = "OtherData";
        await DrainAsync();
        Find<ListBox>(dialog, "SelectChartDataSeriesList").Items.Should().HaveCount(1);
        Click(dialog, "SelectChartDataOkButton");
        await f.AwaitClosedAsync();
        f.Chart.DataRange.Should().Be(source);
        f.Session.ActiveSheet.Id.Should().Be(f.Sheet.Id);
        f.Session.SelectedRange.Should().Be(before.Selection);
        f.Session.UndoStackDepth.Should().Be(before.UndoDepth + 1);
        var read = FreeX.Core.Calc.ViewportService.CreateChartDataCellReader(f.Session.Workbook, f.Chart);
        read(2, 2).Value.Should().Be(new NumberValue(999));

        using var stream = new MemoryStream();
        var adapter = new XlsxFileAdapter();
        adapter.Save(f.Session.Workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream);
        var loadedChart = loaded.Sheets.Single(sheet => sheet.Name == f.Sheet.Name).Charts.Single();
        loadedChart.DataRange.Start.Sheet.Should().Be(loaded.Sheets.Single(sheet => sheet.Name == other.Name).Id);
        f.Session.UndoLastEdit().Success.Should().BeTrue();
        f.Chart.DataRange.Should().NotBe(source);
        f.Session.ActiveSheet.Id.Should().Be(f.Sheet.Id);
        f.Session.RedoLastEdit().Success.Should().BeTrue();
        f.Chart.DataRange.Should().Be(source);
        f.Session.ActiveSheet.Id.Should().Be(f.Sheet.Id);
    });

    [Fact]
    public Task SelectData_DefinedRangeUpdatesPreviewAndApplies() => Run(async f =>
    {
        var before = f.Capture();
        f.Session.Workbook.DefineNamedRange("SalesData", f.Chart.DataRange);
        var shorter = new GridRange(CellAddress.Parse("A1", f.Sheet.Id), CellAddress.Parse("C3", f.Sheet.Id));
        f.Session.Workbook.DefineNamedRange("ShortData", shorter, null, f.Sheet.Id);
        var dialog = await f.OpenAsync("data");
        var range = Find<TextBox>(dialog, "SelectChartDataRangeBox");
        range.Text = "SalesData";
        await DrainAsync();
        Find<Button>(dialog, "SelectChartDataEditSeriesButton").IsEnabled.Should().BeTrue();
        range.Text = "ShortData";
        await DrainAsync();
        Find<ListBox>(dialog, "SelectChartDataSeriesList").Items.Should().HaveCount(2);
        Click(dialog, "SelectChartDataOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart => AssertSource(chart, "C3", true, false));
    });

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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SelectData_SeriesNameReference_IsPendingUntilParentAccepts(bool accept) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        Find<ListBox>(dialog, "SelectChartDataSeriesList").SelectedIndex = 1;
        Click(dialog, "SelectChartDataEditSeriesButton");
        await DrainAsync();
        var child = dialog.OwnedWindows.Should().ContainSingle().Which;
        AutomationProperties.GetAutomationId(child).Should().Be("ChartSeriesNameDialog");
        var box = Find<TextBox>(child, "ChartSeriesNameReferenceBox");
        box.Text = "'ChartDialogs'!$F$5";
        Click(child, "ChartSeriesNameOkButton");
        await DrainAsync();
        dialog.OwnedWindows.Should().BeEmpty();
        f.AssertUnchanged(before);
        Click(dialog, accept ? "SelectChartDataOkButton" : "SelectChartDataCancelButton");
        await f.AwaitClosedAsync();
        if (!accept)
        {
            f.AssertUnchanged(before);
            return;
        }
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
            chart.SeriesNameOverrides.Should().Contain(new ChartSeriesNameOverride(1, "'ChartDialogs'!$F$5")));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SelectData_IndependentValues_ArePendingUntilParentAccepts(bool accept) => Run(async f =>
    {
        f.Sheet.SetCell(CellAddress.Parse("H5", f.Sheet.Id), new NumberValue(42));
        f.Sheet.SetCell(CellAddress.Parse("H6", f.Sheet.Id), new NumberValue(84));
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        Find<ListBox>(dialog, "SelectChartDataSeriesList").SelectedIndex = 1;
        Click(dialog, "SelectChartDataEditSeriesButton");
        await DrainAsync();
        var child = dialog.OwnedWindows.Should().ContainSingle().Which;
        Find<TextBox>(child, "ChartSeriesValuesReferenceBox").Text = "'ChartDialogs'!$H$5:$H$6";
        Click(child, "ChartSeriesNameOkButton");
        await DrainAsync();
        f.AssertUnchanged(before);
        Click(dialog, accept ? "SelectChartDataOkButton" : "SelectChartDataCancelButton");
        await f.AwaitClosedAsync();
        if (!accept)
        {
            f.AssertUnchanged(before);
            return;
        }
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
            chart.VerbatimSeriesFormulas.Should().Contain(entry => entry.SeriesIndex == 1 &&
                entry.ValFormula == "'ChartDialogs'!$H$5:$H$6"));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SelectData_AddIndependentSeries_RespectsParentAcceptanceAndUndo(bool accept) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        Click(dialog, "SelectChartDataAddSeriesButton");
        await DrainAsync();
        var child = dialog.OwnedWindows.Should().ContainSingle().Which;
        Find<TextBox>(child, "ChartSeriesNameReferenceBox").Text = "'ChartDialogs'!$B$1";
        Find<TextBox>(child, "ChartSeriesValuesReferenceBox").Text = "'ChartDialogs'!$H$5:$H$6";
        Click(child, "ChartSeriesNameOkButton");
        await DrainAsync();
        Find<ListBox>(dialog, "SelectChartDataSeriesList").Items.Should().HaveCount(4);
        f.AssertUnchanged(before);
        Click(dialog, accept ? "SelectChartDataOkButton" : "SelectChartDataCancelButton");
        await f.AwaitClosedAsync();
        if (!accept)
        {
            f.AssertUnchanged(before);
            return;
        }
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.VerbatimSeriesFormulas.Should().Contain(entry => entry.SeriesIndex == 3 &&
                entry.ValFormula == "'ChartDialogs'!$H$5:$H$6");
            chart.SeriesNameOverrides.Should().Contain(entry => entry.SeriesIndex == 3 &&
                entry.Formula == "'ChartDialogs'!$B$1");
        });
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SelectData_CategoryReference_RespectsParentAcceptanceAndUndo(bool accept) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        Click(dialog, "SelectChartDataEditAxisLabelsButton");
        await DrainAsync();
        var child = dialog.OwnedWindows.Should().ContainSingle().Which;
        Find<TextBox>(child, "ChartCategoryReferenceBox").Text = "'ChartDialogs'!$H$5:$H$7";
        Click(child, "ChartCategoryReferenceOkButton");
        await DrainAsync();
        f.AssertUnchanged(before);
        Click(dialog, accept ? "SelectChartDataOkButton" : "SelectChartDataCancelButton");
        await f.AwaitClosedAsync();
        if (!accept)
        {
            f.AssertUnchanged(before);
            return;
        }
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
            chart.VerbatimSeriesFormulas.Should().NotBeNull().And.OnlyContain(entry =>
                entry.CatFormula == "'ChartDialogs'!$H$5:$H$7"));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SelectData_StockReferences_SurviveUndoAndXlsx(bool categories) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        var list = Find<ListBox>(dialog, "SelectChartDataSeriesList");
        list.Items.Should().HaveCount(3);
        list.SelectedIndex = 0;
        Click(dialog, categories ? "SelectChartDataEditAxisLabelsButton" : "SelectChartDataEditSeriesButton");
        await DrainAsync();
        var child = dialog.OwnedWindows.Should().ContainSingle().Which;
        if (categories)
        {
            Find<TextBox>(child, "ChartCategoryReferenceBox").Text = "'OtherCharts'!$A$2:$A$3";
            Click(child, "ChartCategoryReferenceOkButton");
        }
        else
        {
            Find<TextBox>(child, "ChartSeriesNameReferenceBox").Text = "'ChartDialogs'!$B$1";
            Find<TextBox>(child, "ChartSeriesValuesReferenceBox").Text = "'OtherCharts'!$B$2:$B$3";
            Click(child, "ChartSeriesNameOkButton");
        }
        await DrainAsync();
        f.AssertUnchanged(before);
        Click(dialog, "SelectChartDataOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            chart.StockDataReferences.Should().HaveCount(3);
            if (categories)
                chart.StockDataReferences.Should().OnlyContain(item => item.CategoryFormula == "'OtherCharts'!$A$2:$A$3");
            else
                chart.StockDataReferences.Should().Contain(item => item.Dimension == StockChartDimension.High &&
                    item.ValuesFormula == "'OtherCharts'!$B$2:$B$3");
        });
    }, ChartType.Stock);

    [Fact]
    public Task SelectData_StockSeriesNameReferenceCanBeCleared() => Run(async f =>
    {
        var references = ChartStockReferencePlanner.GetReferences(f.Session.Workbook, f.Chart).ToList();
        references[0] = references[0] with { NameFormula = "'ChartDialogs'!$B$1" };
        f.Chart.StockDataReferences = references;
        var dimension = references[0].Dimension;
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        Find<ListBox>(dialog, "SelectChartDataSeriesList").SelectedIndex = 0;
        Click(dialog, "SelectChartDataEditSeriesButton");
        await DrainAsync();
        var child = dialog.OwnedWindows.Should().ContainSingle().Which;
        Find<TextBox>(child, "ChartSeriesNameReferenceBox").Text.Should().Be("'ChartDialogs'!$B$1");
        Find<TextBox>(child, "ChartSeriesNameReferenceBox").Text = "";
        Click(child, "ChartSeriesNameOkButton");
        await DrainAsync();
        f.AssertUnchanged(before);
        Click(dialog, "SelectChartDataOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
            chart.StockDataReferences.Single(item => item.Dimension == dimension).NameFormula.Should().BeNull());
    }, ChartType.Stock);

    [Theory]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public Task SelectData_XyReferences_RespectsAcceptanceAndRoundTrip(ChartType type) => Run(async f =>
    {
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        Find<ListBox>(dialog, "SelectChartDataSeriesList").SelectedIndex = 0;
        Click(dialog, "SelectChartDataEditSeriesButton");
        await DrainAsync();
        var child = dialog.OwnedWindows.Should().ContainSingle().Which;
        Find<TextBox>(child, "ChartXyNameReferenceBox").Text = "'ChartDialogs'!$B$1";
        Find<TextBox>(child, "ChartXyXReferenceBox").Text = "'ChartDialogs'!$A$2:$A$4";
        Find<TextBox>(child, "ChartXyYReferenceBox").Text = "'ChartDialogs'!$C$2:$C$4";
        if (type == ChartType.Bubble)
            Find<TextBox>(child, "ChartXySizeReferenceBox").Text = "'ChartDialogs'!$D$2:$D$4";
        Click(child, "ChartXyReferencesOkButton");
        await DrainAsync();
        f.AssertUnchanged(before);
        Click(dialog, "SelectChartDataOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            var entry = chart.VerbatimSeriesFormulas.Should().ContainSingle(item => item.SeriesIndex == 0).Which;
            entry.CatFormula.Should().Be("'ChartDialogs'!$A$2:$A$4");
            entry.ValFormula.Should().Be("'ChartDialogs'!$C$2:$C$4");
            entry.BubbleSizeFormula.Should().Be(type == ChartType.Bubble ? "'ChartDialogs'!$D$2:$D$4" : null);
        });
    }, type);

    [Theory]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public Task SelectData_XyAddAndRemove_SurviveUndoAndXlsx(ChartType type) => Run(async f =>
    {
        f.Chart.DataRange = Range(f.Sheet, "A1", "E4");
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        var list = Find<ListBox>(dialog, "SelectChartDataSeriesList");
        list.SelectedIndex = 0;
        Click(dialog, "SelectChartDataRemoveSeriesButton");
        Click(dialog, "SelectChartDataAddSeriesButton");
        await DrainAsync();
        var child = dialog.OwnedWindows.Should().ContainSingle().Which;
        Find<TextBox>(child, "ChartXyNameReferenceBox").Text = "'ChartDialogs'!$B$1";
        Find<TextBox>(child, "ChartXyXReferenceBox").Text = "'ChartDialogs'!$A$2:$A$4";
        Find<TextBox>(child, "ChartXyYReferenceBox").Text = "'ChartDialogs'!$C$2:$C$4";
        if (type == ChartType.Bubble)
            Find<TextBox>(child, "ChartXySizeReferenceBox").Text = "'ChartDialogs'!$D$2:$D$4";
        Click(child, "ChartXyReferencesOkButton");
        await DrainAsync();
        f.AssertUnchanged(before);
        Click(dialog, "SelectChartDataOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 2, chart =>
            chart.VerbatimSeriesFormulas.Should().Contain(item => item.ValFormula == "'ChartDialogs'!$C$2:$C$4"));
    }, type);

    [Theory]
    [InlineData("edit")]
    [InlineData("add")]
    [InlineData("remove")]
    [InlineData("category")]
    public Task SelectData_TransposedSeries_ChangesSurviveUndoAndXlsx(string operation) => Run(async f =>
    {
        f.Chart.SeriesInRows = true;
        var before = f.Capture();
        var dialog = await f.OpenAsync("data");
        var list = Find<ListBox>(dialog, "SelectChartDataSeriesList");
        list.Items.Should().HaveCount(3);
        list.SelectedIndex = 1;
        if (operation == "remove")
            Click(dialog, "SelectChartDataRemoveSeriesButton");
        else
        {
            Click(dialog, operation == "add" ? "SelectChartDataAddSeriesButton" :
                operation == "category" ? "SelectChartDataEditAxisLabelsButton" : "SelectChartDataEditSeriesButton");
            await DrainAsync();
            var child = dialog.OwnedWindows.Should().ContainSingle().Which;
            if (operation == "category")
            {
                Find<TextBox>(child, "ChartCategoryReferenceBox").Text = "'OtherCharts'!$A$2:$A$3";
                Click(child, "ChartCategoryReferenceOkButton");
            }
            else
            {
                if (operation == "add")
                    Find<TextBox>(child, "ChartSeriesNameReferenceBox").Text = "'ChartDialogs'!$A$2";
                Find<TextBox>(child, "ChartSeriesValuesReferenceBox").Text = "'OtherCharts'!$A$2:$A$3";
                Click(child, "ChartSeriesNameOkButton");
            }
            await DrainAsync();
        }
        f.AssertUnchanged(before);
        Click(dialog, "SelectChartDataOkButton");
        await f.AwaitClosedAsync();
        await f.AssertHistoryAndRoundTripAsync(before, 1, chart =>
        {
            if (operation == "remove")
                chart.VerbatimSeriesFormulas.Should().HaveCount(2);
            else if (operation == "category")
                chart.VerbatimSeriesFormulas.Should().OnlyContain(entry => entry.CatFormula == "'OtherCharts'!$A$2:$A$3");
            else
                chart.VerbatimSeriesFormulas.Should().Contain(entry => entry.ValFormula == "'OtherCharts'!$A$2:$A$3");
        });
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
            // Series-targeted openers take the series index first and may add optional parameters
            // (the trendline opener also takes a trendline index), so match on the first parameter
            // and fill the rest with their defaults.
            var method = typeof(ShippingMainWindow).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(m => m.Name == opener && (seriesTarget
                    ? m.GetParameters() is [{ ParameterType: var first }, ..] rest && first == typeof(int?) &&
                      rest.Skip(1).All(p => p.IsOptional)
                    : m.GetParameters().Length == 0));
            var arguments = seriesTarget
                ? method.GetParameters().Select((p, i) => i == 0 ? (object?)(int?)1 : p.DefaultValue).ToArray()
                : null;
            PendingOpener = (Task)method.Invoke(_window, arguments)!;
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
