using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Free.Shared.Ribbon.Avalonia;

namespace Free.Shared.Ribbon.Tests;

public sealed class SisterQuickAccessToolbarAccessibilityTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task PlatformNamesReachTheActualButtonPeersWithoutChangingIdsOrClickDispatch()
    {
        await Session.Dispatch(() =>
        {
            var host = new StackPanel();
            var executed = new List<string>();
            var buttons = SisterQuickAccessToolbarBuilder.Render(host, new(
                () => executed.Add("save"), () => executed.Add("undo"), () => executed.Add("redo")));
            var window = new Window { Content = host };
            try
            {
                window.Show();
                var expected = OperatingSystem.IsMacOS()
                    ? new[] { "Save (Cmd+S)", "Undo (Cmd+Z)", "Redo (Shift+Cmd+Z)" }
                    : new[] { "Save (Ctrl+S)", "Undo (Ctrl+Z)", "Redo (Ctrl+Y)" };
                buttons.Select(AutomationProperties.GetAutomationId).Should().Equal("Save", "Undo", "Redo");
                buttons.Select(button => ControlAutomationPeer.CreatePeerForElement(button).GetName()).Should().Equal(expected);
                buttons.Select(ToolTip.GetTip).Should().Equal(expected.Cast<object?>());
                foreach (var button in buttons) button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                executed.Should().Equal("save", "undo", "redo");
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
