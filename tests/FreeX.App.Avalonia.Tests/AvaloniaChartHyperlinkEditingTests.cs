using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartHyperlinkEditingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task SelectedChartLinkDialogEditsChartAndSupportsUndoAndClear()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.ActiveSheet;
            var chart = new ChartModel
            {
                Title = "Sales",
                DataRange = GridRange.Parse("A1:B3", sheet.Id),
                Hyperlink = new("https://example.test/old", "External", "Old tip")
            };
            sheet.Charts.Add(chart);
            var cell = new CellAddress(sheet.Id, 1, 1);
            sheet.SetCell(cell, new TextValue("Unchanged"));
            window.Show();
            try
            {
                Invoke(window, "SelectChart", chart);
                var editing = (Task)Invoke(window, "ShowInsertHyperlinkDialogAsync")!;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var dialog = window.OwnedWindows.Single(w => AutomationProperties.GetAutomationId(w) == "HyperlinkCompactDialog");
                var target = Find<TextBox>(dialog, "HyperlinkTargetTextBox");
                Assert.Equal("https://example.test/old", target.Text);
                Assert.False(Find<TextBox>(dialog, "HyperlinkDisplayTextBox").IsEnabled);
                target.Text = "https://example.test/new";
                Find<Button>(dialog, "HyperlinkOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await editing;
                Assert.Equal(new DrawingObjectHyperlink("https://example.test/new", "External", "Old tip"), chart.Hyperlink);
                Assert.Equal(new TextValue("Unchanged"), sheet.GetValue(cell));
                Assert.True(window.Session.UndoLastEdit().Success);
                Assert.Equal("https://example.test/old", chart.Hyperlink?.Target);
                Assert.True(window.Session.RedoLastEdit().Success);
                Invoke(window, "SelectChart", chart);
                Invoke(window, "DispatchDrawingObjectContextMenuCommand",
                    new global::Free.Shared.Ribbon.RibbonCommandId("ClearChartHyperlink"));
                Assert.Null(chart.Hyperlink);
                Assert.True(window.Session.UndoLastEdit().Success);
                Assert.Equal("https://example.test/new", chart.Hyperlink?.Target);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
            return true;
        }, CancellationToken.None);
    }

    private static T Find<T>(Control parent, string id) where T : Control =>
        parent.GetVisualDescendants().OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == id);

    private static object? Invoke(MainWindow window, string name, params object?[] args) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);
}
