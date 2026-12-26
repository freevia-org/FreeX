using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls.Primitives;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

/// <summary>
/// Functional safety net for the persistent (double-click) Format Painter on the DECLARATIVE ribbon.
/// The single-click path routes through the command registry (FormatPainterBtn_Click), but the
/// double-click <c>PreviewMouseLeftButtonDown</c> handler — which arms persistent painter mode — is not
/// part of the command model. The XAML→declarative cutover dropped its wiring, silently breaking
/// double-click persistence; the host now re-attaches it to the rendered button by command name in
/// WireRenderedFormatPainterDoubleClick. This test asserts the rendered button actually carries the
/// handler at runtime, so a future re-drop fails here rather than going unnoticed.
/// </summary>
public sealed class MainWindowRenderedFormatPainterTests
{
    [Fact]
    public void RenderedFormatPainterButton_HasPersistentDoubleClickHandlerWired()
    {
        ReusableFreeXMainWindowSession.Run(window =>
        {
            var button = window.FindRenderedRibbonCommandControlForTest("Format Painter") as ButtonBase;
            button.Should().NotBeNull("the declarative ribbon should render a 'Format Painter' button");

            HasPreviewMouseLeftButtonDownHandler(button!, "FormatPainterBtn_PreviewMouseLeftButtonDown")
                .Should().BeTrue(
                    "double-click persistence relies on the PreviewMouseLeftButtonDown handler being " +
                    "attached to the rendered button (it is not wired through the command registry)");
        });
    }

    [Fact]
    public void DoubleClickArmsPersistentPainter_AndNextClickCancelsIt()
    {
        ReusableFreeXMainWindowSession.Run(window =>
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var preview = typeof(MainWindow).GetMethod("FormatPainterBtn_PreviewMouseLeftButtonDown", flags)!;
            var click = typeof(MainWindow).GetMethod("FormatPainterBtn_Click", flags)!;
            var active = typeof(MainWindow).GetField("_formatPainterActive", flags)!;
            var persistent = typeof(MainWindow).GetField("_formatPainterPersistent", flags)!;
            var args = new System.Windows.Input.MouseButtonEventArgs(
                System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left);
            args.RoutedEvent = System.Windows.UIElement.PreviewMouseLeftButtonDownEvent;
            typeof(System.Windows.Input.MouseButtonEventArgs).GetProperty("ClickCount")!.SetValue(args, 2);

            try
            {
                preview.Invoke(window, [window, args]);
                args.Handled.Should().BeTrue("the double-click preview consumes the button's mouse-down");
                ((bool)active.GetValue(window)!).Should().BeTrue();
                ((bool)persistent.GetValue(window)!).Should().BeTrue();

                // The handled preview prevents the native click for that mouse-down. The next
                // independent click must cancel immediately, with no pending suppression.
                click.Invoke(window, [window, new RoutedEventArgs()]);
                ((bool)active.GetValue(window)!).Should().BeFalse();
            }
            finally
            {
                typeof(MainWindow).GetMethod("CancelFormatPainter", flags)!.Invoke(window, null);
            }
        });
    }

    /// <summary>
    /// Returns true if <paramref name="element"/> has a <see cref="UIElement.PreviewMouseLeftButtonDownEvent"/>
    /// handler whose method name matches <paramref name="methodName"/>. Reads the internal
    /// <c>EventHandlersStore</c> by reflection because WPF exposes no public way to enumerate routed-event
    /// subscribers.
    /// </summary>
    private static bool HasPreviewMouseLeftButtonDownHandler(UIElement element, string methodName)
    {
        var storeProp = typeof(UIElement).GetProperty(
            "EventHandlersStore", BindingFlags.Instance | BindingFlags.NonPublic);
        var store = storeProp?.GetValue(element);
        if (store is null)
            return false;

        var getHandlers = store.GetType().GetMethod(
            "GetRoutedEventHandlers", BindingFlags.Instance | BindingFlags.Public);
        if (getHandlers?.Invoke(store, new object[] { UIElement.PreviewMouseLeftButtonDownEvent })
            is not Array handlers)
            return false;

        foreach (var info in handlers)
        {
            var handlerProp = info.GetType().GetProperty(
                "Handler", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (handlerProp?.GetValue(info) is Delegate handler &&
                string.Equals(handler.Method.Name, methodName, StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
