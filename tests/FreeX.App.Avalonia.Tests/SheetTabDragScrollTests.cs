using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class SheetTabDragScrollTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task DragAtViewportEdgeScrollsUntilCaptureIsLost()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            window.Width = 650;
            window.Height = 500;
            window.Show();
            try
            {
                for (var i = 0; i < 24; i++)
                    window.Session.AddSheet();
                var ids = window.Session.SheetTabs.Select(tab => tab.Id).ToArray();
                window.Session.SelectSheet(ids[0]);
                window.Session.SelectSheetFromTab(ids[1], selectRange: false, toggle: true);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var scroller = GetField<ScrollViewer>(window, "_sheetTabsScroller");
                scroller.Viewport.Width.Should().BeGreaterThan(0, $"scroller bounds {scroller.Bounds}, extent {scroller.Extent}");
                scroller.Offset = new Vector(0, 0);
                window.UpdateLayout();
                var tab = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Tag is SheetId id && id == ids[0]);
                var start = tab.TranslatePoint(new Point(tab.Bounds.Width / 2, tab.Bounds.Height / 2), window)!.Value;
                var edge = scroller.TranslatePoint(new Point(scroller.Viewport.Width - 5, scroller.Bounds.Height / 2), window)!.Value;
                window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                edge = scroller.TranslatePoint(new Point(scroller.Viewport.Width - 5, scroller.Bounds.Height / 2), window)!.Value;
                window.MouseMove(edge, RawInputModifiers.LeftMouseButton);
                var timer = GetField<DispatcherTimer>(window, "_sheetTabDragScrollTimer");
                timer.IsEnabled.Should().BeTrue();
                Invoke(window, "ScrollSheetTabsDuringDrag");
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                scroller.Offset.X.Should().BeGreaterThan(0);
                timer.IsEnabled.Should().BeTrue($"drag={GetField<SheetId?>(window, "_sheetTabDragId")}, point={GetField<Point?>(window, "_sheetTabDragViewportPoint")}, extent={scroller.Extent}, viewport={scroller.Viewport}");
                for (var i = 0; i < 12; i++)
                {
                    Invoke(window, "ScrollSheetTabsDuringDrag");
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                }
                scroller.Offset.X.Should().BeGreaterThan(200, $"extent={scroller.Extent}, viewport={scroller.Viewport}, timer={timer.IsEnabled}, point={GetField<Point?>(window, "_sheetTabDragViewportPoint")}");
                GetField<int?>(window, "_sheetTabDragPendingToIndex").Should().BeGreaterThan(2);
                var middle = scroller.TranslatePoint(new Point(scroller.Viewport.Width / 2, scroller.Bounds.Height / 2), window)!.Value;
                window.MouseMove(middle, RawInputModifiers.LeftMouseButton);
                timer.IsEnabled.Should().BeFalse();
                var left = scroller.TranslatePoint(new Point(5, scroller.Bounds.Height / 2), window)!.Value;
                window.MouseMove(left, RawInputModifiers.LeftMouseButton);
                timer.IsEnabled.Should().BeTrue();
                var beforeLeft = scroller.Offset.X;
                Invoke(window, "ScrollSheetTabsDuringDrag");
                scroller.Offset.X.Should().BeLessThan(beforeLeft);
                typeof(MainWindow).GetMethod("SheetTabDragPointerCaptureLost", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [null, null]);
                timer.IsEnabled.Should().BeFalse();
                window.Session.SheetTabs.Select(tab => tab.Id).Should().Equal(ids);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static T GetField<T>(MainWindow window, string name) =>
        (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static void Invoke(MainWindow window, string name) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, []);
}
