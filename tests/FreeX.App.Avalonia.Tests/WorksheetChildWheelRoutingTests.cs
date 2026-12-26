using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Threading;
using FreeX.App.Avalonia;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class WorksheetChildWheelRoutingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WheelOverNestedSlicerChild_RoutesToChildUnlessZooming(bool zoom)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var host = (ContentControl)typeof(MainWindow)
                .GetField("_sheetGridHost", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var previousContent = host.Content;
            try
            {
                var canvasType = typeof(MainWindow).GetNestedType(
                    "SlicerWheelCanvas", BindingFlags.NonPublic)!;
                var canvas = (Canvas)Activator.CreateInstance(canvasType, nonPublic: true)!;
                canvasType.GetProperty("OwnsWorksheetWheel")!.SetValue(canvas, true);
                var child = new Border { Child = new Border() };
                canvas.Children.Add(child);
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                host.Content = canvas;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                host.Focus().Should().BeTrue();
                var received = false;
                canvas.PointerWheelChanged += (_, e) =>
                {
                    received = true;
                    e.Handled = true;
                };
                var before = window.Session.ViewportOrigin;
                var originalZoom = window.Session.ZoomPercent;
                var source = (Control)child.Child!;
                var viewer = source.GetVisualAncestors().OfType<ScrollViewer>().Single(v => ReferenceEquals(v.Content, host));
                var tunnelReceived = false;
                viewer.AddHandler(InputElement.PointerWheelChangedEvent, (_, _) => tunnelReceived = true,
                    RoutingStrategies.Tunnel, handledEventsToo: true);
                var args = new PointerWheelEventArgs(
                    source, new global::Avalonia.Input.Pointer(1, PointerType.Mouse, isPrimary: true), source,
                    new Point(1, 1), 0, new PointerPointProperties(),
                    zoom ? KeyModifiers.Control : KeyModifiers.None, new Vector(0, 1))
                {
                    RoutedEvent = InputElement.PointerWheelChangedEvent,
                };
                source.RaiseEvent(args);

                tunnelReceived.Should().BeTrue("the event must traverse the worksheet ScrollViewer");
                args.Handled.Should().BeTrue();
                received.Should().Be(!zoom);
                window.Session.ViewportOrigin.Should().Be(before);
                if (zoom)
                    window.Session.ZoomPercent.Should().BeGreaterThan(originalZoom);
                else
                    window.Session.ZoomPercent.Should().Be(originalZoom);
            }
            finally
            {
                host.Content = previousContent;
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
