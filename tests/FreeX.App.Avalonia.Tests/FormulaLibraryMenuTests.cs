using System.Reflection;
using System.Threading;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FluentAssertions;

using FreeX.App.Presentation.Dialogs;
using Free.Shared.Ribbon;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormulaLibraryMenuTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ChoosingLibraryFunction_OpensArgumentsAndPromotesItInRecentMenu()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var createMenu = typeof(MainWindow).GetMethod("CreateFormulaLibraryFlyout",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                var names = InsertFunctionCatalogPlanner.FunctionLibraryNames("Math & Trig");
                names.Should().Contain("ABS");
                var menu = (MenuFlyout)createMenu.Invoke(window, [names])!;
                menu.Items.OfType<MenuItem>().Select(item => item.Header).Should().Equal(names.Cast<object>());
                var abs = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "ABS"));
                abs.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await DrainAsync();

                var dialog = window.OwnedWindows.Single(child =>
                    AutomationProperties.GetAutomationId(child) == "FunctionArgumentsDialog");
                var argument = dialog.GetVisualDescendants().OfType<TextBox>().Single(box =>
                    AutomationProperties.GetAutomationId(box) == "FunctionArgumentBox0");
                argument.Text = "A1";
                var ok = dialog.GetVisualDescendants().OfType<Button>().Single(button =>
                    AutomationProperties.GetAutomationId(button) == "FunctionArgumentsOkButton");
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                var recent = (IReadOnlyList<string>)typeof(MainWindow)
                    .GetField("_insertFunctionMostRecentlyUsed", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(window)!;
                recent[0].Should().Be("ABS");
                var registry = (IRibbonCommandRegistry)typeof(MainWindow)
                    .GetField("_ribbonCommandRegistry", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(window)!;
                registry.TryGet(new RibbonCommandId("Recently Used"), out var command).Should().BeTrue();
                command!.Execute(RibbonCommandContext.Empty);
                await DrainAsync();
                var recentMenu = (MenuFlyout)typeof(MainWindow)
                    .GetField("_formulaLibraryFlyout", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(window)!;
                recentMenu.IsOpen.Should().BeTrue();
                recentMenu.Items.OfType<MenuItem>().Select(item => item.Header).Should().Equal(recent.Cast<object>());
                recentMenu.Hide();
                var formulaBox = (TextBox)typeof(MainWindow)
                    .GetField("_formulaBox", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
                formulaBox.Text.Should().Be("=ABS(A1)");
            }
            finally
            {
                foreach (var child in window.OwnedWindows.ToArray())
                    child.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
        await VerifySumifsArgumentsAsync();
    }

    private static async Task VerifySumifsArgumentsAsync()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var function = InsertFunctionCatalogPlanner.BuildCatalog().Single(entry => entry.Name == "SUMIFS");
                var show = typeof(MainWindow).GetMethod("ShowFunctionArgumentsDialogAsync",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                var result = (Task<string?>)show.Invoke(window, [function])!;
                await DrainAsync();
                var dialog = window.OwnedWindows.Single(child =>
                    AutomationProperties.GetAutomationId(child) == "FunctionArgumentsDialog");
                var values = new[] { "A1:A3", "B1:B3", "\">5\"", "C1:C3", "\"East\"" };
                for (var i = 0; i < values.Length; i++)
                {
                    var id = $"FunctionArgumentBox{i}";
                    var box = dialog.GetVisualDescendants().OfType<TextBox>().Single(item =>
                        AutomationProperties.GetAutomationId(item) == id);
                    box.Text = values[i];
                }

                await DrainAsync();
                var thirdRange = dialog.GetVisualDescendants().OfType<TextBox>().Single(item =>
                    AutomationProperties.GetAutomationId(item) == "FunctionArgumentBox5");
                AutomationProperties.GetName(thirdRange).Should().Be("Criteria_range3");
                thirdRange.Text = "D1:D3";
                dialog.GetVisualDescendants().OfType<TextBox>().Single(item =>
                    AutomationProperties.GetAutomationId(item) == "FunctionArgumentBox6").Text = "\"Yes\"";
                await DrainAsync();
                dialog.GetVisualDescendants().OfType<TextBox>().Should().Contain(item =>
                    AutomationProperties.GetAutomationId(item) == "FunctionArgumentBox7");
                var preview = dialog.GetVisualDescendants().OfType<TextBlock>().Single(item =>
                    AutomationProperties.GetAutomationId(item) == "FunctionArgumentsPreviewText");
                preview.Text.Should().Be("=SUMIFS(A1:A3, B1:B3, \">5\", C1:C3, \"East\", D1:D3, \"Yes\")");
                var ok = dialog.GetVisualDescendants().OfType<Button>().Single(button =>
                    AutomationProperties.GetAutomationId(button) == "FunctionArgumentsOkButton");
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                (await result).Should().Be(preview.Text);

                var aggregate = InsertFunctionCatalogPlanner.BuildCatalog().Single(entry => entry.Name == "AGGREGATE");
                var aggregateResult = (Task<string?>)show.Invoke(window, [aggregate])!;
                await DrainAsync();
                var aggregateDialog = window.OwnedWindows.Single(child =>
                    AutomationProperties.GetAutomationId(child) == "FunctionArgumentsDialog");
                var aggregateValues = new[] { "14", "6", "A1:A10", "2" };
                for (var i = 0; i < aggregateValues.Length; i++)
                {
                    var id = $"FunctionArgumentBox{i}";
                    aggregateDialog.GetVisualDescendants().OfType<TextBox>().Single(item =>
                        AutomationProperties.GetAutomationId(item) == id).Text = aggregateValues[i];
                }

                await DrainAsync();
                var aggregatePreview = aggregateDialog.GetVisualDescendants().OfType<TextBlock>().Single(item =>
                    AutomationProperties.GetAutomationId(item) == "FunctionArgumentsPreviewText");
                aggregatePreview.Text.Should().Be("=AGGREGATE(14, 6, A1:A10, 2)");
                aggregateDialog.GetVisualDescendants().OfType<Button>().Single(button =>
                    AutomationProperties.GetAutomationId(button) == "FunctionArgumentsOkButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                (await aggregateResult).Should().Be(aggregatePreview.Text);
            }
            finally
            {
                foreach (var child in window.OwnedWindows.ToArray())
                    child.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static async Task DrainAsync()
    {
        for (var i = 0; i < 4; i++)
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    }
}
