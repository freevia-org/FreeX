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
public sealed class AvaloniaDrawingHyperlinkEditingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task SelectedShapeLinkDialogEditsObjectAndSupportsUndoAndClear()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.ActiveSheet;
            var cell = new CellAddress(sheet.Id, 1, 1);
            sheet.SetCell(cell, new TextValue("Unchanged"));
            var shape = new DrawingShapeModel { Anchor = cell, Hyperlink = new("https://example.test/old", "External", "Tip") };
            sheet.DrawingShapes.Add(shape);
            window.Show();
            try
            {
                var flags = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(MainWindow).GetField("_selectedDrawingObjectKind", flags)!.SetValue(window, SelectionPaneObjectKind.Shape);
                typeof(MainWindow).GetField("_selectedDrawingObjectId", flags)!.SetValue(window, shape.Id);
                var editing = (Task)typeof(MainWindow).GetMethod("ShowInsertHyperlinkDialogAsync", flags)!.Invoke(window, null)!;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var dialog = window.OwnedWindows.Single(w => AutomationProperties.GetAutomationId(w) == "HyperlinkCompactDialog");
                T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == id);
                Assert.Equal("https://example.test/old", Find<TextBox>("HyperlinkTargetTextBox").Text);
                Find<TextBox>("HyperlinkTargetTextBox").Text = "https://example.test/new";
                Find<Button>("HyperlinkOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await editing;
                Assert.Equal(new DrawingObjectHyperlink("https://example.test/new", "External", "Tip"), shape.Hyperlink);
                Assert.Equal(new TextValue("Unchanged"), sheet.GetValue(cell));
                Assert.True(window.Session.UndoLastEdit().Success);
                Assert.Equal("https://example.test/old", shape.Hyperlink?.Target);
                Assert.True(window.Session.RedoLastEdit().Success);
                typeof(MainWindow).GetMethod("DispatchDrawingObjectContextMenuCommand", flags)!.Invoke(window,
                    [new global::Free.Shared.Ribbon.RibbonCommandId("ClearDrawingHyperlink")]);
                Assert.Null(shape.Hyperlink);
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
}
