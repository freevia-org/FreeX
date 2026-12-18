using System.Reflection;
using System.Threading;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

using FreeX.Core.Model;
using FreeX.Core.Calc.AnalysisToolPak;
using FreeX.App.Presentation.DataAnalysis;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class DataAnalysisDialogTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task PickerAndToolDialog_RunDescriptiveStatisticsIntoOutputRange()
    {
        await Session.Dispatch(async () =>
        {
            var owner = new MainWindow([]);
            Task? opener = null;
            try
            {
                owner.Show();
                var sheet = owner.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Sales"));
                double[] values = [12, 15, 11, 18];
                for (var i = 0; i < values.Length; i++)
                    sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 2, 1), new NumberValue(values[i]));

                opener = InvokePrivateTask(owner, "ShowDataAnalysisDialogAsync");
                var picker = await WaitForOwnedDialogAsync(owner, "DataAnalysisDialog");
                picker.Should().NotBeNull();
                var list = Find<ListBox>(picker!, "DataAnalysisToolList");
                list.ItemCount.Should().Be(19);
                list.SelectedIndex = 5;
                Click(Find<Button>(picker!, "DataAnalysisOkButton"));

                var tool = await WaitForOwnedDialogAsync(owner, "DataAnalysisToolDialog");
                tool.Should().NotBeNull();
                tool!.Title.Should().Be("Descriptive Statistics");
                Find<TextBox>(tool, "DataAnalysisInputRangeBox").Text = "$A$1:$A$5";
                Find<CheckBox>(tool, "DataAnalysisLabelsCheck").IsChecked = true;
                Find<CheckBox>(tool, "DataAnalysisSummaryStatisticsCheck").IsChecked = true;
                Find<TextBox>(tool, "DataAnalysisOutputRangeBox").Text = "$C$1";
                Click(Find<Button>(tool, "DataAnalysisOkButton"));

                await Task.WhenAny(opener, Task.Delay(3000));
                opener.IsCompleted.Should().BeTrue();
                sheet.GetValue(1, 3).Should().Be(new TextValue("Sales"));
                sheet.GetValue(3, 3).Should().Be(new TextValue("Mean"));
                sheet.GetValue(3, 4).Should().Be(new NumberValue(14));
            }
            finally
            {
                foreach (var owned in owner.OwnedWindows.ToArray())
                {
                    if (owned.IsVisible)
                        owned.Close();
                }

                if (opener is not null)
                    await Task.WhenAny(opener, Task.Delay(1000));
                owner.AllowCloseWithoutDirtyPromptForParityCapture();
                if (owner.IsVisible)
                    owner.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NewWorkbookOutput_OpensResultInItsOwnWindow()
    {
        await Session.Dispatch(async () =>
        {
            var owner = new MainWindow([]);
            Task? opener = null;
            MainWindow? opened = null;
            try
            {
                owner.Show();
                var sheet = owner.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Sales"));
                double[] values = [12, 15, 11, 18];
                for (var i = 0; i < values.Length; i++)
                    sheet.SetCell(new CellAddress(sheet.Id, (uint)i + 2, 1), new NumberValue(values[i]));
                var before = RegisteredWindows();

                opener = InvokePrivateTask(owner, "ShowDataAnalysisDialogAsync");
                var picker = await WaitForOwnedDialogAsync(owner, "DataAnalysisDialog");
                Find<ListBox>(picker!, "DataAnalysisToolList").SelectedIndex = 5;
                Click(Find<Button>(picker!, "DataAnalysisOkButton"));

                var tool = await WaitForOwnedDialogAsync(owner, "DataAnalysisToolDialog");
                Find<TextBox>(tool!, "DataAnalysisInputRangeBox").Text = "$A$1:$A$5";
                Find<CheckBox>(tool!, "DataAnalysisLabelsCheck").IsChecked = true;
                Find<CheckBox>(tool!, "DataAnalysisSummaryStatisticsCheck").IsChecked = true;
                Find<RadioButton>(tool!, "DataAnalysisNewWorkbookOption").IsChecked = true;
                Click(Find<Button>(tool!, "DataAnalysisOkButton"));

                await Task.WhenAny(opener, Task.Delay(3000));
                opener.IsCompleted.Should().BeTrue();
                opened = RegisteredWindows().Except(before).Should().ContainSingle().Subject;
                opened.Session.Workbook.Should().NotBeSameAs(owner.Session.Workbook);
                var output = opened.Session.Workbook.Sheets[0];
                output.GetValue(1, 1).Should().Be(new TextValue("Sales"));
                output.GetValue(3, 2).Should().Be(new NumberValue(14));
                sheet.GetCell(new CellAddress(sheet.Id, 1, 3)).Should().BeNull("the source workbook is left alone");
            }
            finally
            {
                foreach (var owned in owner.OwnedWindows.ToArray())
                {
                    if (owned.IsVisible)
                        owned.Close();
                }

                if (opener is not null)
                    await Task.WhenAny(opener, Task.Delay(1000));
                foreach (var window in new[] { opened, owner })
                {
                    if (window is null)
                        continue;
                    window.AllowCloseWithoutDirtyPromptForParityCapture();
                    if (window.IsVisible)
                        window.Close();
                }
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task LongToolDialog_KeepsActionsOutsideScrollableForm()
    {
        await Session.Dispatch(async () =>
        {
            var owner = new MainWindow([]);
            Task? opener = null;
            try
            {
                owner.Show();
                opener = InvokePrivateTask(owner, "ShowDataAnalysisToolDialogAsync", AnalysisToolKind.Regression);
                var tool = await WaitForOwnedDialogAsync(owner, "DataAnalysisToolDialog");
                tool.Should().NotBeNull();
                var scroll = Find<ScrollViewer>(tool!, "DataAnalysisFormScroll");
                scroll.MaxHeight.Should().BeGreaterThan(0);
                scroll.VerticalScrollBarVisibility.Should().Be(global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
                var ok = Find<Button>(tool, "DataAnalysisOkButton");
                ok.GetVisualAncestors().Should().NotContain(scroll);
                scroll.MaxHeight = 120;
                tool.UpdateLayout();
                scroll.Extent.Height.Should().BeGreaterThan(scroll.Viewport.Height);
                tool.Close();
                await opener;
            }
            finally
            {
                foreach (var owned in owner.OwnedWindows.ToArray())
                    if (owned.IsVisible)
                        owned.Close();
                if (opener is not null)
                    await Task.WhenAny(opener, Task.Delay(1000));
                owner.AllowCloseWithoutDirtyPromptForParityCapture();
                if (owner.IsVisible)
                    owner.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    public static IEnumerable<object[]> AllTools =>
        Enum.GetValues<AnalysisToolKind>().Select(kind => new object[] { kind });

    [Theory]
    [MemberData(nameof(AllTools))]
    public async Task EveryTool_AcceptsValidDialogInputAndWritesWorksheetOutput(AnalysisToolKind kind)
    {
        await Session.Dispatch(async () =>
        {
            var owner = new MainWindow([]);
            Task? opener = null;
            try
            {
                owner.Show();
                var sheet = owner.Session.ActiveSheet;
                for (uint row = 1; row <= 8; row++)
                {
                    var i = (int)row - 1;
                    sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(2 + i * i));
                    sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(1 + 3 * i + i % 2));
                    sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(5 + (i % 3) * 2 + i));
                }

                sheet.SetCell(new CellAddress(sheet.Id, 1, 6), new TextValue("Factor 1"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 7), new TextValue("Factor 2"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 5), new TextValue("Sample 1"));
                sheet.SetCell(new CellAddress(sheet.Id, 4, 5), new TextValue("Sample 2"));
                for (uint row = 2; row <= 5; row++)
                {
                    sheet.SetCell(new CellAddress(sheet.Id, row, 6), new NumberValue(row * 2));
                    sheet.SetCell(new CellAddress(sheet.Id, row, 7), new NumberValue(row * 3 + row % 2));
                }

                opener = InvokePrivateTask(owner, "ShowDataAnalysisDialogAsync");
                var picker = await WaitForOwnedDialogAsync(owner, "DataAnalysisDialog");
                picker.Should().NotBeNull();
                Find<ListBox>(picker!, "DataAnalysisToolList").SelectedIndex =
                    DataAnalysisToolCatalog.Tools.ToList().FindIndex(tool => tool.Kind == kind);
                Click(Find<Button>(picker!, "DataAnalysisOkButton"));
                var tool = await WaitForOwnedDialogAsync(owner, "DataAnalysisToolDialog");
                tool.Should().NotBeNull();
                var schema = DataAnalysisDialogSchema.Build(kind);
                bool Has(string id) => schema.Any(row => row.Id == id);
                void SetText(string id, string value)
                {
                    if (Has(id))
                        Find<TextBox>(tool!, "DataAnalysis" + id + "Box").Text = value;
                }

                var input = kind switch
                {
                    AnalysisToolKind.AnovaTwoFactorWithReplication => "$E$1:$G$5",
                    AnalysisToolKind.AnovaSingleFactor or AnalysisToolKind.AnovaTwoFactorWithoutReplication
                        or AnalysisToolKind.Correlation or AnalysisToolKind.Covariance
                        or AnalysisToolKind.RankAndPercentile => "$A$1:$C$8",
                    _ => "$A$1:$A$8"
                };
                SetText(DataAnalysisDialogSchema.InputRange, input);
                if (kind != AnalysisToolKind.Histogram)
                    SetText(DataAnalysisDialogSchema.SecondRange,
                        kind == AnalysisToolKind.Regression ? "$B$1:$C$8" : "$B$1:$B$8");
                SetText(DataAnalysisDialogSchema.RowsPerSample, "2");
                SetText(DataAnalysisDialogSchema.Variable1Variance, "2");
                SetText(DataAnalysisDialogSchema.Variable2Variance, "3");
                SetText(DataAnalysisDialogSchema.Period, "2");
                SetText(DataAnalysisDialogSchema.NumberOfVariables, "2");
                SetText(DataAnalysisDialogSchema.NumberOfRandomNumbers, "4");
                SetText(DataAnalysisDialogSchema.OutputRange, "$J$1");
                if (Has(DataAnalysisDialogSchema.SummaryStatistics))
                    Find<CheckBox>(tool!, "DataAnalysisSummaryStatisticsCheck").IsChecked = true;

                if (Has(DataAnalysisDialogSchema.ChartOutput))
                    Find<CheckBox>(tool!, "DataAnalysisChartOutputCheck").IsChecked = true;

                Click(Find<Button>(tool!, "DataAnalysisOkButton"));
                await Task.WhenAny(opener, Task.Delay(3000));
                var warnings = tool!.OwnedWindows.Where(window => window.IsVisible)
                    .SelectMany(window => window.GetVisualDescendants().OfType<TextBlock>())
                    .Select(block => block.Text).Where(text => !string.IsNullOrEmpty(text));
                opener.IsCompleted.Should().BeTrue(string.Join(" | ", warnings));
                await opener;
                // Matrix outputs reserve their top-left cell for the corner heading.
                var outputRow = kind is AnalysisToolKind.Correlation or AnalysisToolKind.Covariance ? 2u : 1u;
                sheet.GetCell(new CellAddress(sheet.Id, outputRow, 10)).Should().NotBeNull();
                sheet.GetValue(1, 1).Should().Be(new NumberValue(2));
                var chartIds = sheet.Charts.Select(chart => chart.Id).ToArray();
                if (Has(DataAnalysisDialogSchema.ChartOutput))
                {
                    chartIds.Should().ContainSingle();
                    var overlay = new Canvas();
                    var render = typeof(MainWindow).GetMethod("AddChartOverlays", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    render.Invoke(owner, [overlay, owner.Session.Viewport]);
                    overlay.Children.Should().ContainSingle(control =>
                        AutomationProperties.GetAutomationId(control) == $"Chart{chartIds[0]:N}");
                }
                else
                {
                    chartIds.Should().BeEmpty();
                }

                owner.Session.UndoLastEdit().Success.Should().BeTrue();
                sheet.GetCell(new CellAddress(sheet.Id, outputRow, 10)).Should().BeNull();
                sheet.Charts.Should().BeEmpty();
                owner.Session.RedoLastEdit().Success.Should().BeTrue();
                sheet.GetCell(new CellAddress(sheet.Id, outputRow, 10)).Should().NotBeNull();
                sheet.Charts.Select(chart => chart.Id).Should().Equal(chartIds);
            }
            finally
            {
                foreach (var owned in owner.OwnedWindows.ToArray())
                {
                    foreach (var child in owned.OwnedWindows.ToArray())
                        if (child.IsVisible)
                            child.Close();
                    if (owned.IsVisible)
                        owned.Close();
                }
                if (opener is not null)
                    await Task.WhenAny(opener, Task.Delay(1000));
                owner.AllowCloseWithoutDirtyPromptForParityCapture();
                if (owner.IsVisible)
                    owner.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static IReadOnlyList<MainWindow> RegisteredWindows()
    {
        var registry = typeof(MainWindow).GetField("WindowRegistry", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var windows = (IEnumerable<MainWindow>)registry.GetType()
            .GetProperty("Windows", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public)!
            .GetValue(registry)!;
        return windows.ToList();
    }

    [Fact]
    public async Task RandomNumberGeneration_DistributionSwitchRelabelsParameters()
    {
        await Session.Dispatch(async () =>
        {
            var owner = new MainWindow([]);
            Task? opener = null;
            try
            {
                owner.Show();
                opener = InvokePrivateTask(owner, "ShowDataAnalysisToolDialogAsync", FreeX.Core.Calc.AnalysisToolPak.AnalysisToolKind.RandomNumberGeneration);
                var tool = await WaitForOwnedDialogAsync(owner, "DataAnalysisToolDialog");
                tool.Should().NotBeNull();

                var parameter0 = Find<TextBox>(tool!, "DataAnalysisParameter0Box");
                var parameter2 = Find<TextBox>(tool!, "DataAnalysisParameter2Box");
                AutomationProperties.GetName(parameter0).Should().Be("Between");
                parameter2.IsEffectivelyVisible.Should().BeFalse();

                Find<ComboBox>(tool!, "DataAnalysisDistributionCombo").SelectedIndex = 5;

                AutomationProperties.GetName(parameter0).Should().Be("From");
                parameter2.IsEffectivelyVisible.Should().BeTrue();
                Find<TextBox>(tool!, "DataAnalysisSecondRangeBox").IsEffectivelyVisible.Should().BeFalse();
            }
            finally
            {
                foreach (var owned in owner.OwnedWindows.ToArray())
                {
                    if (owned.IsVisible)
                        owned.Close();
                }

                if (opener is not null)
                    await Task.WhenAny(opener, Task.Delay(1000));
                owner.AllowCloseWithoutDirtyPromptForParityCapture();
                if (owner.IsVisible)
                    owner.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static Task InvokePrivateTask(MainWindow owner, string methodName, params object[] args)
    {
        var method = typeof(MainWindow).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Missing production method {methodName}.");
        return method.Invoke(owner, args) as Task
            ?? throw new InvalidOperationException($"Production method {methodName} did not return a Task.");
    }

    private static async Task<Window?> WaitForOwnedDialogAsync(MainWindow owner, string automationId)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var dialog = owner.OwnedWindows.FirstOrDefault(window =>
                window.IsVisible &&
                string.Equals(AutomationProperties.GetAutomationId(window), automationId, StringComparison.Ordinal));
            if (dialog is not null)
                return dialog;

            await Task.Delay(10);
        }

        return null;
    }

    private static T Find<T>(Window dialog, string automationId)
        where T : Control =>
        dialog.GetVisualDescendants()
            .OfType<T>()
            .Single(control => string.Equals(AutomationProperties.GetAutomationId(control), automationId, StringComparison.Ordinal));
}
