using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class RepeatDrawingColorTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ColorAppliesToGroupedObjectsAndRepeatsOnTheCurrentObject(bool fill) => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        window.Show();
        try
        {
            var first = window.Session.ActiveSheet;
            var second = window.Session.Workbook.AddSheet("Second");
            window.Session.SelectAllVisibleSheets();
            window.Session.SelectCell(new CellAddress(first.Id, 2, 2));
            window.InsertShapeAtActiveCell(DrawingShapeKind.Rectangle);
            var firstShape = first.DrawingShapes.Single();
            window.Session.SelectCell(new CellAddress(first.Id, 5, 6));
            window.InsertShapeAtActiveCell(DrawingShapeKind.Ellipse);

            var method = typeof(MainWindow).GetMethod(
                fill ? "SetSelectedShapeFillColorAsync" : "SetSelectedShapeOutlineColorAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var pending = (Task)method.Invoke(window, null)!;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var dialog = window.OwnedWindows.Single();
            T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                .Single(control => AutomationProperties.GetAutomationId(control) == id);
            if (fill)
                Find<Button>("NoColorButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else
            {
                Find<TabControl>("MoreColorsTabs").SelectedIndex = 1;
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                Find<TextBox>("MoreColorsHexBox").Text = "#123456";
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                Find<Button>("MoreColorsOkButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            await pending.WaitAsync(TimeSpan.FromSeconds(10));

            void Check(Sheet sheet, uint row, uint col)
            {
                var shape = sheet.DrawingShapes.Single(item => item.Anchor.Row == row && item.Anchor.Col == col);
                if (fill)
                    shape.HasFill.Should().BeFalse();
                else
                    shape.OutlineColor.Should().Be(new CellColor(0x12, 0x34, 0x56));
            }
            Check(first, 5, 6);
            Check(second, 5, 6);
            window.Session.SelectCell(new CellAddress(first.Id, 2, 2));
            typeof(MainWindow).GetField("_selectedDrawingObjectId", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(window, firstShape.Id);
            window.Session.CanRepeatLastAction.Should().BeTrue();
            window.Session.RepeatLastAction().Success.Should().BeTrue();
            Check(first, 2, 2);
            Check(second, 2, 2);
            window.Session.UndoLastEdit().Success.Should().BeTrue();
            Check(first, 5, 6);
            Check(second, 5, 6);
            window.Session.RedoLastEdit().Success.Should().BeTrue();
            Check(first, 2, 2);
            Check(second, 2, 2);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);
}
