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
public sealed class RepeatDrawingTransformTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TransformAppliesToGroupedObjectsAndRepeatsOnTheCurrentObject(bool rotate) => Session.Dispatch(async () =>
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
                rotate ? "RotateSelectedDrawingObjectAsync" : "ResizeSelectedDrawingObjectAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var pending = (Task)method.Invoke(window, null)!;
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var dialog = window.OwnedWindows.Single();
            T Find<T>(string id) where T : Control => dialog.GetVisualDescendants().OfType<T>()
                .Single(control => AutomationProperties.GetAutomationId(control) == id);
            if (rotate)
                Find<TextBox>("PictureShapeInputBox").Text = "45";
            else
            {
                Find<CheckBox>("ObjectSizeLockAspectRatioCheckBox").IsChecked = false;
                Find<TextBox>("ObjectSizeWidthBox").Text = "180";
                Find<TextBox>("ObjectSizeHeightBox").Text = "90";
            }
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            Find<Button>(rotate ? "PictureShapeInputOkButton" : "ObjectSizeOkButton")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await pending.WaitAsync(TimeSpan.FromSeconds(10));

            void Check(Sheet sheet, uint row, uint col)
            {
                var shape = sheet.DrawingShapes.Single(item => item.Anchor.Row == row && item.Anchor.Col == col);
                if (rotate)
                    shape.RotationDegrees.Should().Be(45);
                else
                {
                    shape.Width.Should().Be(180);
                    shape.Height.Should().Be(90);
                }
            }
            Check(first, 5, 6);
            Check(second, 5, 6);
            window.Session.SelectCell(new CellAddress(first.Id, 2, 2));
            typeof(MainWindow).GetField("_selectedDrawingObjectId", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(window, firstShape.Id);
            window.Session.RepeatLastAction().Success.Should().BeTrue();
            Check(first, 2, 2);
            Check(second, 2, 2);
            window.Session.UndoLastEdit().Success.Should().BeTrue();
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
