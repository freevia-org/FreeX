using System.Threading;
using System.Threading.Tasks;
using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FluentAssertions;

using FreeX.App.Presentation.QuickAnalysis;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class QuickAnalysisSelectionAffordanceTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(0, 3, Key.Right, 2)]
    [InlineData(2, 3, Key.Left, 0)]
    [InlineData(2, 3, Key.Right, null)]
    [InlineData(0, 3, Key.Down, 3)]
    [InlineData(2, 3, Key.Down, 4)]
    [InlineData(4, 3, Key.Up, 0)]
    [InlineData(4, 3, Key.Down, null)]
    public void QuickAnalysisUnarrangedTilesNavigateWithinTheirWrapRows(
        int current, int columns, Key key, int? expected)
    {
        var find = typeof(MainWindow).GetMethod("FindQuickAnalysisUnarrangedNeighbor",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var enabled = new[] { true, false, true, true, true };
        find.Invoke(null, [enabled, current, columns, key]).Should().Be(expected);
    }

    [Fact]
    public void QuickAnalysisGeometryUsesDisplayedSizesAndSplitPanes()
    {
        var viewport = new ViewportModel([],
            [new RowMetric(5, 0.5, 100), new RowMetric(6, 12, 100.5)],
            [new ColMetric(5, 1, 200), new ColMetric(6, 40, 201)],
            SplitPanes: new SplitPaneState(1, 1,
                [new RowMetric(1, 10, 0)], [new ColMetric(1, 20, 0)]));
        var project = typeof(MainWindow).GetMethod("CreateQuickAnalysisDisplayViewport",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var displayed = (ViewportModel)project.Invoke(null, [viewport, 2d])!;
        displayed.RowMetrics.Select(row => (row.Row, row.TopOffset, row.Height))
            .Should().Equal((1u, 0d, 20d), (5u, 20d, 4d), (6u, 24d, 24d));
        displayed.ColMetrics.Select(col => (col.Col, col.LeftOffset, col.Width))
            .Should().Equal((1u, 0d, 40d), (5u, 40d, 4d), (6u, 44d, 80d));
        var sheet = SheetId.New();
        var selection = new GridRange(new CellAddress(sheet, 5, 5), new CellAddress(sheet, 6, 6));
        QuickAnalysisMenuPlacementPlanner.BuildAnchor(selection, displayed, 30, 20)
            .Should().Be(new QuickAnalysisMenuAnchor(158, 72));
    }

    [Fact]
    public void QuickAnalysisAnchorUsesTheLastDisplayedSelectionInSplitPanes()
    {
        var viewport = new ViewportModel([],
            [new RowMetric(1, 10, 0), new RowMetric(5, 10, 10), new RowMetric(6, 10, 20),
             new RowMetric(2, 10, 30), new RowMetric(3, 10, 40), new RowMetric(4, 10, 50)],
            [new ColMetric(1, 20, 0), new ColMetric(5, 20, 20), new ColMetric(6, 20, 40),
             new ColMetric(2, 20, 60), new ColMetric(3, 20, 80), new ColMetric(4, 20, 100)]);
        var sheet = SheetId.New();
        var selection = new GridRange(new CellAddress(sheet, 2, 2), new CellAddress(sheet, 3, 3));
        QuickAnalysisMenuPlacementPlanner.BuildAnchor(selection, viewport, 30, 20)
            .Should().Be(new QuickAnalysisMenuAnchor(134, 74));
        var pinned = new GridRange(new CellAddress(sheet, 5, 5), new CellAddress(sheet, 6, 6));
        QuickAnalysisMenuPlacementPlanner.BuildAnchor(pinned, viewport, 30, 20)
            .Should().Be(new QuickAnalysisMenuAnchor(94, 54));
    }

    [Fact]
    public async Task QuickAnalysisPreviewOutlinesEachVisibleSplitPaneFragment()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var session = window.Session;
                var sheet = session.ActiveSheet;
                var selection = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(2));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(3));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(4));
                session.UpdateViewportSize(881, 1440);
                session.SetSplitPanes(4, 4).Success.Should().BeTrue();
                session.SetViewportOrigin(1, 1);
                session.SelectRange(selection);
                window.RebuildSheetGridForTest();
                var item = new QuickAnalysisShellSession().FindOpenItem(sheet, selection,
                    QuickAnalysisShellCapabilities.DialogBacked, "format.colorscale");
                item.Should().NotBeNull();
                typeof(MainWindow).GetMethod("ShowQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [item]);
                var layer = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer")!;
                var outlines = layer.Children.OfType<Border>().Where(border => border.BorderThickness == new Thickness(2)).ToArray();
                outlines.Should().HaveCount(4, "each visible pane fragment needs its own outline");

                var sparkline = new QuickAnalysisShellSession().FindOpenItem(sheet, selection,
                    QuickAnalysisShellCapabilities.DialogBacked, "sparkline.line");
                sparkline.Should().NotBeNull();
                typeof(MainWindow).GetMethod("ShowQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [sparkline]);
                layer = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer")!;
                var panels = layer.Children.OfType<SparklineCellPanel>().ToArray();
                panels.Should().HaveCount(8, "both source rows and both destination column copies are visible");
                panels.Select(Canvas.GetLeft).Distinct().Should().HaveCount(2);
                panels.Select(Canvas.GetTop).Distinct().Should().HaveCount(4);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("format.colorscale")]
    [InlineData("total.sum")]
    [InlineData("sparkline.line")]
    public async Task QuickAnalysisPreview_PaintsEachSelectedArea(string itemId)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var first = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2));
                var second = new GridRange(new CellAddress(sheet.Id, 5, 5), new CellAddress(sheet.Id, 6, 6));
                foreach (var area in new[] { first, second })
                for (var row = area.Start.Row; row <= area.End.Row; row++)
                for (var col = area.Start.Col; col <= area.End.Col; col++)
                    sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * col));

                window.Session.SelectRange(second);
                window.Session.UpdateViewportSize(881, 1440);
                var refresh = typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!;
                refresh.Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();
                var item = new QuickAnalysisShellSession().FindOpenItem(sheet, second,
                    QuickAnalysisShellCapabilities.DialogBacked, itemId);
                item.Should().NotBeNull();
                var show = typeof(MainWindow).GetMethod("ShowQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!;
                show.Invoke(window, [item]);
                var singleCount = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer")!.Children.Count;
                singleCount.Should().BeGreaterThan(0);

                window.Session.SelectRanges(second, [first, second]);
                refresh.Invoke(window, ["Ready"]);
                show.Invoke(window, [item]);
                var layer = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer");
                layer.Should().NotBeNull();
                layer!.Children.Count.Should().Be(singleCount * 2);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisCardsFollowTheLastDisplayedSplitPaneFragment()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var session = window.Session;
                var sheet = session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Product"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("B"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
                var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2));
                session.UpdateViewportSize(881, 1440);
                session.SetSplitPanes(4, 4).Success.Should().BeTrue();
                session.SetViewportOrigin(1, 1);
                session.SelectRange(range);
                window.RebuildSheetGridForTest();
                var show = typeof(MainWindow).GetMethod("ShowQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!;
                foreach (var id in new[] { "chart.clusteredcolumn", "table.pivottable" })
                {
                    var item = new QuickAnalysisShellSession().FindOpenItem(sheet, range,
                        QuickAnalysisShellCapabilities.DialogBacked, id);
                    item.Should().NotBeNull();
                    show.Invoke(window, [item]);
                    var layer = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer")!;
                    var outlines = layer.Children.OfType<Border>().Where(b => b.BorderThickness == new Thickness(2)).ToArray();
                    outlines.Should().HaveCount(4);
                    var fragment = outlines[^1];
                    var card = layer.Children.OfType<Border>().Single(b => b.Child is Viewbox);
                    var left = Canvas.GetLeft(fragment);
                    var top = Canvas.GetTop(fragment);
                    var bottom = top + fragment.Height;
                    Canvas.GetLeft(card).Should().BeApproximately(
                        Math.Clamp(left, 0, Math.Max(0, layer.Width - card.Width)), 0.01);
                    var preferredTop = bottom + card.Height <= layer.Height ? bottom : top - card.Height;
                    Canvas.GetTop(card).Should().BeApproximately(
                        Math.Clamp(preferredTop, 0, Math.Max(0, layer.Height - card.Height)), 0.01);
                }
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisChartPreviewUsesLiveSelectionWithoutInsertingAChart()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
                var value = new CellAddress(sheet.Id, 2, 2);
                sheet.SetCell(value, new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
                var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2));
                window.Session.SelectRange(range);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();
                var item = new QuickAnalysisShellSession().FindOpenItem(sheet, range,
                    QuickAnalysisShellCapabilities.DialogBacked, "chart.clusteredcolumn");
                item.Should().NotBeNull();
                var show = typeof(MainWindow).GetMethod("ShowQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!;
                double[] BarHeights()
                {
                    show.Invoke(window, [item]);
                    var layer = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer")!;
                    var border = layer.Children.OfType<Border>().Single(b => b.Child is Viewbox);
                    var chart = (Canvas)((Viewbox)border.Child!).Child!;
                    chart.Children.OfType<TextBlock>().Select(t => t.Text).Should().Contain("Q1");
                    return chart.Children.OfType<global::Avalonia.Controls.Shapes.Rectangle>()
                        .Where(r => r.Fill is global::Avalonia.Media.ISolidColorBrush && r.Width > 2 && r.Height > 2)
                        .Select(r => r.Height).Order().ToArray();
                }
                var before = BarHeights();
                before.Should().NotBeEmpty();
                sheet.SetCell(value, new NumberValue(18));
                BarHeights().Should().NotEqual(before);
                sheet.Charts.Should().BeEmpty();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("total.sum", "30.00", "70")]
    [InlineData("total.percenttotal", "30%", "70%")]
    public async Task QuickAnalysisTotalPreviewShowsCalculatedValuesWithoutEditingCells(
        string itemId, string first, string second)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(20));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(30));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 3), new NumberValue(40));
                var destination = new CellAddress(sheet.Id, 2, 4);
                var originalStyle = window.Session.Workbook.GetStyle(StyleId.Default).Clone();
                originalStyle.NumberFormat = "0.00";
                originalStyle.Bold = true;
                originalStyle.Italic = true;
                var originalStyleId = window.Session.Workbook.RegisterStyle(originalStyle);
                sheet.SetStyleOnly(destination.Row, destination.Col, originalStyleId);
                var range = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 3, 3));
                window.Session.SelectRange(range);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();
                var item = new QuickAnalysisShellSession().FindOpenItem(sheet, range,
                    QuickAnalysisShellCapabilities.DialogBacked, itemId);
                item.Should().NotBeNull();
                typeof(MainWindow).GetMethod("ShowQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [item]);
                var layer = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer")!;
                var labels = layer.GetVisualDescendants().OfType<TextBlock>().ToArray();
                labels.Select(t => t.Text).Should().BeEquivalentTo([first, second]);
                labels.Single(t => t.Text == first).FontWeight.Should().Be(global::Avalonia.Media.FontWeight.Bold);
                labels.Single(t => t.Text == first).FontStyle.Should().Be(global::Avalonia.Media.FontStyle.Italic);
                sheet.GetCell(2, 4).Should().BeNull();
                sheet.GetCell(3, 4).Should().BeNull();
                sheet.GetEffectiveStyleId(destination.Row, destination.Col).Should().Be(originalStyleId);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisColorScalePreviewKeepsCellValuesVisible()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                for (uint row = 1; row <= 3; row++)
                    sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row * 10));
                var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1));
                window.Session.SelectRange(range);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();
                var item = new QuickAnalysisShellSession().FindOpenItem(sheet, range,
                    QuickAnalysisShellCapabilities.DialogBacked, "format.colorscale");
                item.Should().NotBeNull();
                typeof(MainWindow).GetMethod("ShowQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [item]);
                var layer = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer")!;
                var cells = layer.Children.OfType<Border>().Where(border => border.Child is not null).ToArray();
                cells.Should().HaveCount(3);
                cells.SelectMany(cell => cell.GetVisualDescendants().OfType<TextBlock>())
                    .Select(label => label.Text).Should().Contain(["10", "20", "30"]);
                cells.Select(cell => cell.Background?.ToString()).Distinct().Should().HaveCount(3);
                sheet.ConditionalFormats.Should().BeEmpty();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisClearPreviewRestoresStoredCellAppearanceWithoutEditingRules()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var address = new CellAddress(sheet.Id, 1, 1);
                var cell = Cell.FromValue(new NumberValue(0.75));
                cell.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle { NumberFormat = "0.00" });
                sheet.SetCell(address, cell);
                sheet.ConditionalFormats.Add(new ConditionalFormat
                {
                    AppliesTo = new GridRange(address, address), RuleType = CfRuleType.CellValue,
                    Operator = CfOperator.GreaterThan, Value1 = "0",
                    FormatIfTrue = new CellStyle { Bold = true, FillColor = new CellColor(200, 30, 40) }
                });
                var range = new GridRange(address, new CellAddress(sheet.Id, 2, 1));
                window.Session.SelectRange(range);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();
                var item = new QuickAnalysisShellSession().FindOpenItem(sheet, range,
                    QuickAnalysisShellCapabilities.DialogBacked, "format.clear");
                item.Should().NotBeNull();
                typeof(MainWindow).GetMethod("ShowQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [item]);
                var layer = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer")!;
                layer.Children.OfType<Border>().Where(border => border.Child is not null).Should().ContainSingle();
                window.Session.ResolveDisplayCellWithoutConditionalFormats(address)!.Value.Style!.Bold.Should().BeFalse();
                window.Session.ResolveDisplayCell(address)!.Value.Style!.Bold.Should().BeTrue();
                sheet.ConditionalFormats.Should().ContainSingle();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisTablePreviewShowsHeaderAndBandsWithoutCreatingATable()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Product"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
                var styledCell = sheet.GetCell(2, 1)!;
                styledCell.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle
                {
                    Italic = true, WrapText = true, HorizontalAlignment = HorizontalAlignment.Center
                });
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("B"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
                var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2));
                window.Session.SelectRange(range);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();
                var item = new QuickAnalysisShellSession().FindOpenItem(sheet, range,
                    QuickAnalysisShellCapabilities.DialogBacked, "table.table");
                item.Should().NotBeNull();
                typeof(MainWindow).GetMethod("ShowQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [item]);
                var layer = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer")!;
                var labels = layer.GetVisualDescendants().OfType<TextBlock>().ToArray();
                labels.Select(t => t.Text).Should().Contain(["Product", "Sales", "A", "B"]);
                labels.Single(t => t.Text == "Product").FontWeight.Should().Be(global::Avalonia.Media.FontWeight.Bold);
                labels.Single(t => t.Text == "A").FontStyle.Should().Be(global::Avalonia.Media.FontStyle.Italic);
                layer.Children.OfType<global::Avalonia.Controls.Shapes.Line>().Should().HaveCount(4);
                sheet.StructuredTables.Should().BeEmpty();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisPivotPreviewShowsAggregatedOutputWithoutCreatingAPivot()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Product"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("A"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(5));
                var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2));
                window.Session.SelectRange(range);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();
                var item = new QuickAnalysisShellSession().FindOpenItem(sheet, range,
                    QuickAnalysisShellCapabilities.DialogBacked, "table.pivottable");
                item.Should().NotBeNull();
                typeof(MainWindow).GetMethod("ShowQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [item]);
                var layer = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer")!;
                var card = layer.Children.OfType<Border>().Single(b => b.Child is Viewbox);
                var content = (StackPanel)((Viewbox)card.Child!).Child!;
                var cells = content.Children.OfType<StackPanel>().SelectMany(row => row.Children)
                    .OfType<Border>().Select(cell => ((TextBlock)cell.Child!).Text);
                cells.Should().Contain("15");
                sheet.PivotTables.Should().BeEmpty();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SelectionEdgeQuickAnalysisButton_OpensMenuForSelectedData()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(2));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(3));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(4));
                window.Session.SelectRange(new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 2)));
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();

                var button = GetPrivateField<Button>(window, "_quickAnalysisSelectionButton");
                button.Should().NotBeNull();
                AutomationProperties.GetAutomationId(button).Should().Be("QuickAnalysisSelectionButton");
                var icon = button!.Content.Should().BeOfType<global::Avalonia.Controls.Shapes.Path>().Subject;
                icon.Data.Should().NotBeNull("the icon must render without a platform symbol font");
                button!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                var popup = GetPrivateField<Popup>(window, "_quickAnalysisPopup");
                popup.Should().NotBeNull("the selection-edge affordance should open Quick Analysis");
                popup!.IsOpen.Should().BeTrue();

                var content = popup.Child.Should().BeOfType<Border>().Subject;
                var escape = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Escape,
                };
                content.RaiseEvent(escape);
                await DrainAsync();

                escape.Handled.Should().BeTrue("Escape should be consumed by the Quick Analysis popup");
                popup.IsOpen.Should().BeFalse("Escape should dismiss Quick Analysis");
                GetPrivateField<Popup>(window, "_quickAnalysisPopup").Should().BeNull();
                GetPrivateField<Control>(window, "_sheetGridHost")!.IsFocused.Should().BeTrue(
                    "dismissal should return keyboard focus to the worksheet");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisOpening_DoesNotRefocusAfterKeyboardInput()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(2));
                window.Session.SelectRange(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 1)));
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();
                GetPrivateField<Button>(window, "_quickAnalysisSelectionButton")!
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var popup = GetPrivateField<Popup>(window, "_quickAnalysisPopup")!;
                var content = (Control)popup.Child!;
                var close = content.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == "QuickAnalysisCloseButton");
                content.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Tab });
                close.Focus().Should().BeTrue();
                await DrainAsync();
                close.IsFocused.Should().BeTrue("the opening focus retry must respect keyboard input");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisArrowKeys_MoveFocusBetweenTilesAndRefreshThePreview()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(2));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(3));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(4));
                window.Session.SelectRange(new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 2)));
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();

                GetPrivateField<Button>(window, "_quickAnalysisSelectionButton")!
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                var popup = GetPrivateField<Popup>(window, "_quickAnalysisPopup");
                popup.Should().NotBeNull();
                var buttons = popup!.Child!.GetVisualDescendants().OfType<Button>().ToArray();
                var dataBars = buttons.Single(button => AutomationProperties.GetName(button) == "Data Bars");
                var colorScale = buttons.Single(button => AutomationProperties.GetName(button) == "Color Scale");
                dataBars.IsFocused.Should().BeTrue(
                    "the first enabled Quick Analysis action should receive keyboard focus when the popup opens");
                GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer").Should().NotBeNull(
                    "initial keyboard focus should display the focused action's preview without requiring pointer movement");
                var previewBeforeHover = GetPrivateField<TextBlock>(window, "_statusText")!.Text;
                var colorScaleCenter = colorScale.TranslatePoint(
                    new Point(colorScale.Bounds.Width / 2, colorScale.Bounds.Height / 2), window);
                colorScaleCenter.Should().NotBeNull();
                window.MouseMove(colorScaleCenter!.Value, RawInputModifiers.None);
                await DrainAsync();
                colorScale.IsPointerOver.Should().BeTrue();
                dataBars.IsFocused.Should().BeTrue();
                GetPrivateField<TextBlock>(window, "_statusText")!.Text.Should().NotBe(previewBeforeHover);

                window.MouseMove(new Point(1, 1), RawInputModifiers.None);
                await DrainAsync();
                colorScale.IsPointerOver.Should().BeFalse();
                GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer").Should().NotBeNull();
                GetPrivateField<TextBlock>(window, "_statusText")!.Text.Should().Be(previewBeforeHover,
                    "leaving a hovered action should restore the keyboard-focused preview");

                var moveRight = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    Key = Key.Right,
                };

                dataBars.RaiseEvent(moveRight);
                await DrainAsync();

                moveRight.Handled.Should().BeTrue("the next enabled action in the same visual row should receive focus");
                colorScale.IsFocused.Should().BeTrue("arrow navigation should move native focus to the adjacent tile");
                dataBars.IsFocused.Should().BeFalse();
                var colorScalePreview = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer");
                colorScalePreview.Should().NotBeNull(
                    "the focused tile should continue to show its Quick Analysis preview");

                var moveDown = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down };
                colorScale.RaiseEvent(moveDown);
                await DrainAsync();
                moveDown.Handled.Should().BeTrue();
                var verticalTarget = buttons.Single(button => button.IsFocused);
                verticalTarget.Should().NotBe(colorScale, "vertical navigation should move focus to another action tile");
                verticalTarget.Parent.Should().BeSameAs(colorScale.Parent,
                    "vertical navigation should stay within the active category's tile grid");
                GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer").Should().NotBeSameAs(colorScalePreview,
                    "moving focus should replace the preview with the newly focused action's preview");

                var moveUp = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up };
                verticalTarget.RaiseEvent(moveUp);
                await DrainAsync();
                moveUp.Handled.Should().BeTrue();
                colorScale.IsFocused.Should().BeTrue();

                var moveLeft = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left };
                colorScale.RaiseEvent(moveLeft);
                await DrainAsync();
                moveLeft.Handled.Should().BeTrue();
                dataBars.IsFocused.Should().BeTrue();

                var tabs = popup.Child!.GetVisualDescendants().OfType<TabControl>().Single();
                tabs.SelectedIndex = 1;
                await DrainAsync();
                var selectedTab = tabs.Items.OfType<TabItem>().ElementAt(1);
                selectedTab.Focus().Should().BeTrue();
                var enterCategory = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down };
                selectedTab.RaiseEvent(enterCategory);
                await DrainAsync();
                enterCategory.Handled.Should().BeTrue();
                var firstTile = ((ScrollViewer)selectedTab.Content!).GetVisualDescendants()
                    .OfType<Button>().First(button => button.IsEnabled);
                firstTile.IsFocused.Should().BeTrue();
                var returnToCategory = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up };
                firstTile.RaiseEvent(returnToCategory);
                await DrainAsync();
                returnToCategory.Handled.Should().BeTrue();
                selectedTab.IsFocused.Should().BeTrue();
                GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer").Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SelectionEdgeQuickAnalysisButton_RespectsAndRefreshesTheInstancePreference()
    {
        await Session.Dispatch(async () =>
        {
            var options = new AppOptions { ShowQuickAnalysisOptionsOnSelection = false };
            var runtimeSession = new FreeXOptionsRuntimeSession(
                options,
                load: () => options.Clone(),
                save: _ => true);
            var window = new MainWindow([], null!, runtimeSession);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(2));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(3));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(4));
                window.Session.SelectRange(new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 2)));
                window.Session.UpdateViewportSize(881, 1440);
                var refreshShell = typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!;
                refreshShell.Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();

                GetPrivateField<Button>(window, "_quickAnalysisSelectionButton").Should().BeNull();

                options.ShowQuickAnalysisOptionsOnSelection = true;
                refreshShell.Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();
                GetPrivateField<Button>(window, "_quickAnalysisSelectionButton").Should().NotBeNull();

                options.ShowQuickAnalysisOptionsOnSelection = false;
                refreshShell.Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();
                GetPrivateField<Button>(window, "_quickAnalysisSelectionButton").Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(1u, 1u, false, false)]
    [InlineData(1u, 80u, true, false)]
    [InlineData(1000u, 1u, false, true)]
    [InlineData(1000u, 80u, true, true)]
    public async Task QuickAnalysisPopup_AtViewportEdges_ClampsAndCapsItsScrollableContent(
        uint topRow,
        uint leftColumn,
        bool expectRightClamp,
        bool expectBottomClamp)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window, 900, 760);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var host = GetPrivateField<Control>(window, "_sheetGridHost");
                host.Should().NotBeNull();
                host!.Bounds.Width.Should().BeGreaterThan(0);
                host.Bounds.Height.Should().BeGreaterThan(0);
                window.Session.UpdateViewportSize(host.Bounds.Height, host.Bounds.Width);
                window.Session.SetViewportOrigin(topRow, leftColumn);
                var viewport = window.Session.Viewport;
                viewport.RowMetrics.Should().HaveCountGreaterThan(2);
                viewport.ColMetrics.Should().HaveCountGreaterThan(1);

                var startRow = expectBottomClamp ? viewport.RowMetrics[^3].Row : viewport.RowMetrics[0].Row;
                var endRow = expectBottomClamp ? viewport.RowMetrics[^1].Row : viewport.RowMetrics[2].Row;
                var startColumn = expectRightClamp ? viewport.ColMetrics[^2].Col : viewport.ColMetrics[0].Col;
                var endColumn = expectRightClamp ? viewport.ColMetrics[^1].Col : viewport.ColMetrics[1].Col;
                sheet.SetCell(new CellAddress(sheet.Id, startRow, startColumn), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, startRow, endColumn), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, startRow + 1, startColumn), new TextValue("Q1"));
                sheet.SetCell(new CellAddress(sheet.Id, startRow + 1, endColumn), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, startRow + 2, startColumn), new TextValue("Q2"));
                sheet.SetCell(new CellAddress(sheet.Id, startRow + 2, endColumn), new NumberValue(20));
                window.Session.SelectRange(new GridRange(
                    new CellAddress(sheet.Id, startRow, startColumn),
                    new CellAddress(sheet.Id, endRow, endColumn)));
                window.Session.UpdateViewportSize(host.Bounds.Height, host.Bounds.Width);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window, 900, 760);
                await DrainAsync();

                var open = typeof(MainWindow).GetMethod("ShowQuickAnalysisDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await ((Task)open.Invoke(window, null)!).ConfigureAwait(true);
                var popup = GetPrivateField<Popup>(window, "_quickAnalysisPopup");
                popup.Should().NotBeNull("a supported edge selection should open the palette");
                popup!.IsOpen.Should().BeTrue();
                var content = popup.Child.Should().BeOfType<Border>().Subject;
                content.Width.Should().BeLessThanOrEqualTo(host.Bounds.Width);
                content.MaxHeight.Should().BeLessThanOrEqualTo(host.Bounds.Height);

                var tabs = content.GetVisualDescendants().OfType<TabControl>().Single();
                tabs.MaxHeight.Should().BeLessThanOrEqualTo(Math.Max(0, content.MaxHeight - 92));
                tabs.Items.OfType<TabItem>()
                    .Select(item => item.Content)
                    .OfType<ScrollViewer>()
                    .Should().NotBeEmpty()
                    .And.OnlyContain(scroll => scroll.VerticalScrollBarVisibility == ScrollBarVisibility.Auto);

                popup.PlacementRect.Should().NotBeNull();
                var placement = popup.PlacementRect!.Value;
                placement.X.Should().BeGreaterThanOrEqualTo(0);
                placement.Y.Should().BeGreaterThanOrEqualTo(0);
                (placement.Right).Should().BeLessThanOrEqualTo(host.Bounds.Width + 0.1);
                (placement.Bottom).Should().BeLessThanOrEqualTo(host.Bounds.Height + 0.1);
                if (expectRightClamp)
                    placement.X.Should().BeApproximately(Math.Max(0, host.Bounds.Width - content.Width), 0.1,
                        "a right-edge selection should move the palette left when its anchor would overflow the host");
                else
                    placement.X.Should().BeLessThan(host.Bounds.Width - content.Width - 1,
                        "a left-edge selection should leave available room to its right");

                if (expectBottomClamp)
                    placement.Y.Should().BeApproximately(Math.Max(0, host.Bounds.Height - content.MaxHeight), 0.1,
                        "a bottom-edge selection should move the palette up when its anchor would overflow the host");
                else
                    placement.Y.Should().BeLessThanOrEqualTo(host.Bounds.Height - content.MaxHeight + 0.1,
                        "a top-edge selection should leave available room below it");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisTotalsSum_ClickInPopup_WritesAndCalculatesAdjacentFormulas()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(2));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(3));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(4));
                window.Session.SelectRange(new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 2, 2)));
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();

                var open = typeof(MainWindow).GetMethod("ShowQuickAnalysisDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await ((Task)open.Invoke(window, null)!).ConfigureAwait(true);
                var popup = GetPrivateField<Popup>(window, "_quickAnalysisPopup");
                popup.Should().NotBeNull();
                popup!.IsOpen.Should().BeTrue();
                SelectQuickAnalysisCategory(popup, 2);
                await DrainAsync();
                var sumButton = GetQuickAnalysisButton(popup, "QuickAnalysis_total.sum");
                sumButton.IsEnabled.Should().BeTrue();
                sumButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                popup.IsOpen.Should().BeFalse("choosing Sum should dismiss the Quick Analysis popup");
                sheet.GetCell(1, 3)!.FormulaText.Should().Be("SUM(A1:B1)");
                sheet.GetCell(2, 3)!.FormulaText.Should().Be("SUM(A2:B2)");
                sheet.GetCell(1, 3)!.Value.Should().BeOfType<NumberValue>().Which.Value.Should().Be(3);
                sheet.GetCell(2, 3)!.Value.Should().BeOfType<NumberValue>().Which.Value.Should().Be(7);
                window.Session.SelectedRange.Should().Be(new GridRange(
                    new CellAddress(sheet.Id, 2, 3),
                    new CellAddress(sheet.Id, 2, 3)));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("QuickAnalysis_total.average", "AVERAGE(A1:B1)", "AVERAGE(A2:B2)", 1.5, 3.5)]
    [InlineData("QuickAnalysis_total.count", "COUNT(A1:B1)", "COUNT(A2:B2)", 2, 2)]
    [InlineData("QuickAnalysis_total.percenttotal", "SUM(A1:B1)/SUM($A$1:$B$2)", "SUM(A2:B2)/SUM($A$1:$B$2)", 0.3, 0.7)]
    [InlineData("QuickAnalysis_total.runningtotal", "SUM($A$1:$B$1)", "SUM($A$1:$B$2)", 3, 10)]
    public async Task QuickAnalysisTotal_ClickInPopup_WritesAndCalculatesExpectedFormulas(
        string automationId,
        string firstFormula,
        string secondFormula,
        double firstResult,
        double secondResult)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(2));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(3));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(4));
                window.Session.SelectRange(new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 2, 2)));
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();

                var open = typeof(MainWindow).GetMethod("ShowQuickAnalysisDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await ((Task)open.Invoke(window, null)!).ConfigureAwait(true);
                var popup = GetPrivateField<Popup>(window, "_quickAnalysisPopup");
                popup.Should().NotBeNull();
                SelectQuickAnalysisCategory(popup!, 2);
                await DrainAsync();
                var totalButton = GetQuickAnalysisButton(popup!, automationId);
                totalButton.IsEnabled.Should().BeTrue();
                totalButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                popup.IsOpen.Should().BeFalse("choosing a total should dismiss Quick Analysis");
                sheet.GetCell(1, 3)!.FormulaText.Should().Be(firstFormula);
                sheet.GetCell(2, 3)!.FormulaText.Should().Be(secondFormula);
                sheet.GetCell(1, 3)!.Value.Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(firstResult, 1e-10);
                sheet.GetCell(2, 3)!.Value.Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(secondResult, 1e-10);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("QuickAnalysis_chart.clusteredcolumn", ChartType.Column)]
    [InlineData("QuickAnalysis_chart.line", ChartType.Line)]
    [InlineData("QuickAnalysis_chart.pie", ChartType.Pie)]
    [InlineData("QuickAnalysis_chart.bar", ChartType.Bar)]
    public async Task QuickAnalysisChartSuggestion_ClickInPopup_InsertsExpectedChart(
        string automationId,
        ChartType expectedType)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
                var selectedRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 2));
                window.Session.SelectRange(selectedRange);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();

                var open = typeof(MainWindow).GetMethod("ShowQuickAnalysisDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await ((Task)open.Invoke(window, null)!).ConfigureAwait(true);
                var popup = GetPrivateField<Popup>(window, "_quickAnalysisPopup");
                popup.Should().NotBeNull();
                popup!.IsOpen.Should().BeTrue();
                SelectQuickAnalysisCategory(popup, 1);
                await DrainAsync();
                var chartButton = GetQuickAnalysisButton(popup, automationId);
                chartButton.IsEnabled.Should().BeTrue();
                chartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                popup.IsOpen.Should().BeFalse("choosing a chart suggestion should dismiss Quick Analysis");
                var chart = sheet.Charts.Should().ContainSingle().Subject;
                chart.Type.Should().Be(expectedType);
                chart.DataRange.Should().Be(selectedRange);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisMoreCharts_ClickInPopup_OpensFullChartPicker()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
                window.Session.SelectRange(new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 2)));
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();

                var open = typeof(MainWindow).GetMethod("ShowQuickAnalysisDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await ((Task)open.Invoke(window, null)!).ConfigureAwait(true);
                var popup = GetPrivateField<Popup>(window, "_quickAnalysisPopup");
                popup.Should().NotBeNull();
                SelectQuickAnalysisCategory(popup!, 1);
                await DrainAsync();
                var pickerButton = GetQuickAnalysisButton(popup!, "QuickAnalysis_chart.more");
                pickerButton.IsEnabled.Should().BeTrue();
                pickerButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                popup!.IsOpen.Should().BeFalse("the full chart picker opens after dismissing Quick Analysis");
                var dialog = window.OwnedWindows.OfType<Window>().Single(candidate =>
                    AutomationProperties.GetAutomationId(candidate) == "InsertChartDialog");
                dialog.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == "InsertChartCancelButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();
                window.OwnedWindows.Should().BeEmpty();
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("QuickAnalysis_format.databars", CfRuleType.DataBar)]
    [InlineData("QuickAnalysis_format.colorscale", CfRuleType.ColorScale)]
    [InlineData("QuickAnalysis_format.iconset", CfRuleType.IconSet)]
    public async Task QuickAnalysisDirectConditionalFormat_ClickInPopup_AppliesRuleToSelectedRange(
        string automationId,
        CfRuleType expectedRuleType)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(1));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(2));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(3));
                var selectedRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 1));
                window.Session.SelectRange(selectedRange);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();

                var open = typeof(MainWindow).GetMethod("ShowQuickAnalysisDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await ((Task)open.Invoke(window, null)!).ConfigureAwait(true);
                var popup = GetPrivateField<Popup>(window, "_quickAnalysisPopup");
                popup.Should().NotBeNull();
                var formatButton = popup!.Child!.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == automationId);
                formatButton.IsEnabled.Should().BeTrue();
                formatButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                popup.IsOpen.Should().BeFalse("choosing a direct conditional format should dismiss Quick Analysis");
                var rule = sheet.ConditionalFormats.Should().ContainSingle().Subject;
                rule.RuleType.Should().Be(expectedRuleType);
                rule.AppliesTo.Should().Be(selectedRange);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("format.textcontains", CfRuleType.ContainsText)]
    [InlineData("format.dateoccurring", CfRuleType.DateOccurring)]
    [InlineData("format.duplicatevalues", CfRuleType.DuplicateValues)]
    [InlineData("format.aboveaverage", CfRuleType.AboveAverage)]
    [InlineData("format.belowaverage", CfRuleType.AboveAverage)]
    public async Task QuickAnalysisContextualRulesUsePreviewDefaults(string itemId, CfRuleType expectedType)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var first = new CellAddress(sheet.Id, 1, 1);
                var last = new CellAddress(sheet.Id, 3, 1);
                for (uint row = 1; row <= 3; row++)
                    sheet.SetCell(new CellAddress(sheet.Id, row, 1), expectedType switch
                    {
                        CfRuleType.DateOccurring => new DateTimeValue(DateTime.Today.ToOADate()),
                        CfRuleType.AboveAverage => new NumberValue(row),
                        _ => new TextValue("Apple")
                    });
                window.Session.SelectRange(new GridRange(first, last));
                await window.ApplyQuickAnalysisConditionalFormatItemForTestAsync(itemId, probe =>
                {
                    if (expectedType == CfRuleType.ContainsText)
                        probe.FindControl("ConditionalFormatTextBox").Should().BeOfType<TextBox>()
                            .Subject.Text.Should().Be("a");
                    probe.OkButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, probe.OkButton));
                });
                var rule = sheet.ConditionalFormats.Should().ContainSingle().Subject;
                rule.RuleType.Should().Be(expectedType);
                if (expectedType == CfRuleType.DateOccurring)
                    rule.DateOccurringPeriod.Should().Be("today");
                if (expectedType == CfRuleType.AboveAverage)
                    rule.AboveAverage.Should().Be(itemId == "format.aboveaverage");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData("format.greaterthan", CfRuleType.CellValue, CfOperator.GreaterThan, 0)]
    [InlineData("format.top10", CfRuleType.Top10, null, 10)]
    public async Task QuickAnalysisDialogConditionalFormat_AppliesRuleToSelectedRange(
        string itemId,
        CfRuleType expectedRuleType,
        CfOperator? expectedOperator,
        int expectedRank)
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                for (var row = 1; row <= 3; row++)
                    sheet.SetCell(new CellAddress(sheet.Id, (uint)row, 1), new NumberValue(row * 10));

                var selectedRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 1));
                window.Session.SelectRange(selectedRange);
                await window.ApplyQuickAnalysisConditionalFormatItemForTestAsync(
                    itemId,
                    probe =>
                    {
                        if (itemId == "format.greaterthan")
                        {
                            probe.FindControl("ConditionalFormatValue1Box")
                                .Should().BeOfType<TextBox>().Subject.Text = "15";
                        }

                        probe.OkButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, probe.OkButton));
                    });

                var rule = sheet.ConditionalFormats.Should().ContainSingle().Subject;
                rule.RuleType.Should().Be(expectedRuleType);
                rule.AppliesTo.Should().Be(selectedRange);
                if (expectedRuleType == CfRuleType.CellValue)
                {
                    rule.Operator.Should().Be(expectedOperator!.Value);
                    rule.Value1.Should().Be("15", "the entered dialog threshold should be applied");
                }
                else if (expectedRuleType == CfRuleType.Top10)
                {
                    rule.TopBottomRank.Should().Be(expectedRank);
                    rule.TopBottomPercent.Should().BeFalse();
                }
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisTable_ClickInPopup_CreatesStructuredTableForSelection()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
                var selectedRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 2));
                window.Session.SelectRange(selectedRange);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();

                var open = typeof(MainWindow).GetMethod("ShowQuickAnalysisDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await ((Task)open.Invoke(window, null)!).ConfigureAwait(true);
                var popup = GetPrivateField<Popup>(window, "_quickAnalysisPopup");
                popup.Should().NotBeNull();
                SelectQuickAnalysisCategory(popup!, 3);
                await DrainAsync();
                var tableButton = GetQuickAnalysisButton(popup!, "QuickAnalysis_table.table");
                tableButton.IsEnabled.Should().BeTrue();
                tableButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                popup.IsOpen.Should().BeFalse("choosing Table should dismiss Quick Analysis before opening its prompt");
                var dialog = window.OwnedWindows.OfType<Window>().Single();
                AutomationProperties.GetAutomationId(dialog).Should().Be("CreateTableDialog");
                var accept = dialog.GetVisualDescendants().OfType<Button>().Single(button => button.IsDefault);
                accept.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                window.OwnedWindows.Should().BeEmpty("accepting the suggested range should close the table prompt");
                var table = sheet.StructuredTables.Should().ContainSingle().Subject;
                table.Range.Should().Be(selectedRange);
                table.HeaderRowCount.GetValueOrDefault(1).Should().Be(1);
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisSparklinePreviewUsesWorksheetZoom()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                for (uint col = 1; col <= 3; col++)
                    sheet.SetCell(new CellAddress(sheet.Id, 1, col), new NumberValue(col * 10));
                window.Session.SetZoomPercent(200);
                var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 3));
                window.Session.SelectRange(range);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();
                var item = new QuickAnalysisShellSession().FindOpenItem(sheet, range,
                    QuickAnalysisShellCapabilities.DialogBacked, "sparkline.line");
                item.Should().NotBeNull();
                typeof(MainWindow).GetMethod("ShowQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [item]);
                var layer = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer")!;
                var panel = layer.Children.OfType<SparklineCellPanel>().Single();
                var size = new Size(panel.Width, panel.Height);
                panel.Measure(size);
                panel.Arrange(new Rect(size));
                var lines = panel.Children.OfType<global::Avalonia.Controls.Shapes.Line>().ToArray();
                lines.Should().HaveCount(2);
                lines.Should().OnlyContain(line => Math.Abs(line.StrokeThickness - 2) < 0.001);
                sheet.Sparklines.Should().BeEmpty();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisLineSparklines_ClickInPopup_InsertsOneSparklinePerDataRow()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("North"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("South"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(15));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(12));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 3), new NumberValue(9));
                var selectedRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 3));
                window.Session.SelectRange(selectedRange);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();

                var open = typeof(MainWindow).GetMethod("ShowQuickAnalysisDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await ((Task)open.Invoke(window, null)!).ConfigureAwait(true);
                var popup = GetPrivateField<Popup>(window, "_quickAnalysisPopup");
                popup.Should().NotBeNull();
                SelectQuickAnalysisCategory(popup!, 4);
                await DrainAsync();
                var sparklineButton = GetQuickAnalysisButton(popup!, "QuickAnalysis_sparkline.line");
                sparklineButton.IsEnabled.Should().BeTrue();
                sparklineButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                popup.IsOpen.Should().BeFalse("choosing Line should dismiss Quick Analysis");
                sheet.Sparklines.Should().HaveCount(2);
                sheet.Sparklines.Select(sparkline => sparkline.Location.Col).Should().OnlyContain(column => column == 4);
                sheet.Sparklines.Select(sparkline => sparkline.Location.Row).Should().BeEquivalentTo([2u, 3u]);
                sheet.Sparklines.Should().OnlyContain(sparkline => sparkline.DataRange.ColCount == 2);
                sheet.Sparklines.Select(sparkline => sparkline.GroupId).Distinct().Should().ContainSingle().Which.Should().NotBe(0);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task QuickAnalysisPivotTable_ClickInPopup_CreatesPivotFromSelectedRange()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            Layout(window);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
                var selectedRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 2));
                window.Session.SelectRange(selectedRange);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                Layout(window);
                await DrainAsync();

                var open = typeof(MainWindow).GetMethod("ShowQuickAnalysisDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await ((Task)open.Invoke(window, null)!).ConfigureAwait(true);
                var popup = GetPrivateField<Popup>(window, "_quickAnalysisPopup");
                popup.Should().NotBeNull();
                SelectQuickAnalysisCategory(popup!, 3);
                await DrainAsync();
                var pivotButton = GetQuickAnalysisButton(popup!, "QuickAnalysis_table.pivottable");
                pivotButton.IsEnabled.Should().BeTrue();
                pivotButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                popup.IsOpen.Should().BeFalse("choosing PivotTable should dismiss Quick Analysis before opening its prompt");
                var dialog = window.OwnedWindows.OfType<Window>().Single(candidate =>
                    AutomationProperties.GetAutomationId(candidate) == "InsertPivotTableDialog");
                var create = dialog.GetVisualDescendants().OfType<Button>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == "InsertPivotTableOkButton");
                create.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                window.OwnedWindows.OfType<Window>().Should().NotContain(dialog);
                var pivotSheet = window.Session.Workbook.Sheets
                    .Single(candidate => candidate.Id != sheet.Id && candidate.PivotTables.Count > 0);
                var pivot = pivotSheet.PivotTables.Should().ContainSingle().Subject;
                pivot.SourceRange.Should().Be(selectedRange);
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
    }

    private static void Layout(Window window, double width = 1120, double height = 720)
    {
        window.Measure(new Size(width, height));
        window.Arrange(new Rect(0, 0, width, height));
    }

    private static void SelectQuickAnalysisCategory(Popup popup, int categoryIndex)
    {
        var tabs = popup.Child!.GetVisualDescendants().OfType<TabControl>().Single();
        tabs.Items.Count.Should().BeGreaterThan(categoryIndex,
            "the fixture should expose the Quick Analysis category needed by this action");
        tabs.SelectedIndex = categoryIndex;
    }

    private static Button GetQuickAnalysisButton(Popup popup, string automationId)
    {
        var tabs = popup.Child!.GetVisualDescendants().OfType<TabControl>().Single();
        tabs.SelectedIndex.Should().BeGreaterThanOrEqualTo(0);
        var selectedTab = (TabItem)tabs.Items[tabs.SelectedIndex]!;
        var scroll = selectedTab.Content.Should().BeOfType<ScrollViewer>().Subject;
        var row = scroll.Content.Should().BeOfType<WrapPanel>().Subject;
        return row.Children.OfType<Button>()
            .Single(button => AutomationProperties.GetAutomationId(button) == automationId);
    }

    private static T? GetPrivateField<T>(object owner, string name) where T : class =>
        owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(owner) as T;

    private static async Task DrainAsync()
    {
        for (var i = 0; i < 6; i++)
        {
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        }
    }
}
