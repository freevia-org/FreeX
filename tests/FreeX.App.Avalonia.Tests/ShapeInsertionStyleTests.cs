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
public sealed class ShapeInsertionStyleTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NewShapesUseTheLastChosenFillAndOutline(bool noFill) => Session.Dispatch(async () =>
    {
        var window = new MainWindow([]);
        window.Show();
        try
        {
            window.InsertShapeAtActiveCell(DrawingShapeKind.Rectangle);
            var sheet = window.Session.ActiveSheet;
            var original = sheet.DrawingShapes.Single();

            Task OpenPicker(string method) => (Task)typeof(MainWindow)
                .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
            T Find<T>(Window dialog, string id) where T : Control => dialog.GetVisualDescendants()
                .OfType<T>().Single(control => AutomationProperties.GetAutomationId(control) == id);
            async Task Choose(string method, string color, bool clear = false)
            {
                var pending = OpenPicker(method);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var dialog = window.OwnedWindows.Single();
                if (!clear)
                {
                    Find<TabControl>(dialog, "MoreColorsTabs").SelectedIndex = 1;
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    Find<TextBox>(dialog, "MoreColorsHexBox").Text = color;
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                }
                Find<Button>(dialog, clear ? "NoColorButton" : "MoreColorsOkButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await pending.WaitAsync(TimeSpan.FromSeconds(10));
            }

            await Choose("SetSelectedShapeFillColorAsync", "#123456", noFill);
            await Choose("SetSelectedShapeOutlineColorAsync", "#654321");
            original.HasFill.Should().Be(!noFill);
            original.OutlineColor.Should().Be(new CellColor(0x65, 0x43, 0x21));

            window.InsertShapeAtActiveCell(DrawingShapeKind.Ellipse);
            var inserted = sheet.DrawingShapes.Single(shape => shape.Id != original.Id);
            inserted.HasFill.Should().Be(!noFill);
            inserted.FillColor.Should().Be(noFill ? null : new CellColor(0x12, 0x34, 0x56));
            inserted.OutlineColor.Should().Be(new CellColor(0x65, 0x43, 0x21));
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);
}
