using System.Reflection;
using System.Threading;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

using FreeX.Core.Model;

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
