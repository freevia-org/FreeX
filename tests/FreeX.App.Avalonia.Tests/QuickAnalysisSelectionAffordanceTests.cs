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

using FluentAssertions;

using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class QuickAnalysisSelectionAffordanceTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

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
                button!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await DrainAsync();

                GetPrivateField<Flyout>(window, "_quickAnalysisFlyout")?.IsOpen.Should().BeTrue();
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

    private static void Layout(Window window)
    {
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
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
