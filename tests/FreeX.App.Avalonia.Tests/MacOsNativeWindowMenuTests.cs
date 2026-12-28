using Avalonia.Controls;
using Avalonia.Headless;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class MacOsNativeWindowMenuTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task WindowListTracksVisibleWorkbooksAndRefreshesWithoutDuplicates() => Session.Dispatch(() =>
    {
        var first = new MainWindow([]);
        var second = first.CreateSharedViewForTest();
        first.Show();
        second.Show();
        try
        {
            var menu = new NativeMenu();
            menu.Items.Add(new NativeMenuItem { Header = "Window commands" });
            first.RefreshNativeWorkbookWindowList(menu, 1);
            var windows = menu.Items.OfType<NativeMenuItem>().Where(item => item is not NativeMenuItemSeparator).Skip(1).ToArray();
            Assert.Contains(windows, item => Equals(item.Header, first.Title) && item.IsChecked);
            Assert.Contains(windows, item => Equals(item.Header, second.Title) && !item.IsChecked);
            Assert.Single(menu.Items.OfType<NativeMenuItemSeparator>());

            second.WindowState = WindowState.Minimized;
            var secondItem = windows.Single(item => Equals(item.Header, second.Title));
            ((INativeMenuItemExporterEventsImplBridge)secondItem).RaiseClicked();
            Assert.Equal(WindowState.Normal, second.WindowState);

            first.RefreshNativeWorkbookWindowList(menu, 1);
            Assert.Equal(windows.Length + 2, menu.Items.Count);
            second.AllowCloseWithoutDirtyPromptForParityCapture();
            second.Close();
            first.RefreshNativeWorkbookWindowList(menu, 1);
            Assert.DoesNotContain(menu.Items.OfType<NativeMenuItem>(), item => Equals(item.Header, second.Title));
        }
        finally
        {
            second.AllowCloseWithoutDirtyPromptForParityCapture();
            second.Close();
            first.AllowCloseWithoutDirtyPromptForParityCapture();
            first.Close();
        }
    }, CancellationToken.None);

    [Fact]
    public Task BringVisibleWindowsForwardKeepsInvokingWindowLastAndHiddenWindowsExcluded() => Session.Dispatch(() =>
    {
        var first = new MainWindow([]);
        var second = first.CreateSharedViewForTest();
        var hidden = first.CreateSharedViewForTest();
        var registry = new AvaloniaWorkbookWindowRegistry();
        registry.Register(first);
        registry.Register(second);
        registry.Register(hidden);
        first.Show();
        second.Show();
        hidden.Show();
        try
        {
            Assert.True(registry.Hide(hidden));
            var activated = new List<MainWindow>();
            registry.BringVisibleToFront(first, activated.Add);
            Assert.Equal(new[] { second, first }, activated);
        }
        finally
        {
            foreach (var window in new[] { hidden, second, first })
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }
    }, CancellationToken.None);
}
