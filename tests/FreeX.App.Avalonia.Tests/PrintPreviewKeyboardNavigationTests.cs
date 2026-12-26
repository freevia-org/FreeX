using System.Reflection;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FluentAssertions;

using FreeX.App.Presentation.PageLayout;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class PrintPreviewKeyboardNavigationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task DocumentEndShortcuts_NavigateWithoutTakingTextBoxNavigation() =>
        Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var show = typeof(MainWindow).GetMethod("ShowPrintPreviewDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                _ = (Task)show.Invoke(window, [null, 3, (Func<int, Control>)(_ => new TextBlock { Text = "Page" })])!;
                await DrainAsync();
                var preview = window.OwnedWindows.Should().ContainSingle().Which;
                var overflow = preview.GetVisualDescendants().OfType<ToggleButton>()
                    .Single(button => AutomationProperties.GetAutomationId(button) == "PrintPreviewToolbarOverflowButton");
                overflow.IsChecked = true;
                await DrainAsync();
                var status = preview.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => AutomationProperties.GetAutomationId(text) == PrintPreviewDialogPlanner.PageStatusTextAutomationId);
                void Send(Control target, Key key, KeyModifiers modifiers) =>
                    target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });

                Send(preview, Key.End, KeyModifiers.Control);
                await DrainAsync();
                status.Text.Should().Contain("3");
                Send(preview, Key.Home, KeyModifiers.Meta);
                await DrainAsync();
                status.Text.Should().Contain("1");

                var pageNumber = preview.GetVisualDescendants().OfType<TextBox>()
                    .Single(box => AutomationProperties.GetAutomationId(box) == PrintPreviewDialogPlanner.PageNumberBoxAutomationId);
                Send(pageNumber, Key.End, KeyModifiers.Control);
                await DrainAsync();
                status.Text.Should().Contain("1");
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToArray())
                    owned.Close();
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);

    private static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
