using System.Threading;
using Avalonia.Threading;

namespace FreeP.App.Avalonia.Tests;

public sealed class HeadlessWindowScopeTests
{
    [Fact]
    public async Task Dispatch_closes_owned_test_windows_on_the_ui_thread()
    {
        var closed = 0;
        await HeadlessUiThread.Dispatch(() =>
        {
            var shown = HeadlessMainWindow.Create();
            shown.Closed += (_, _) =>
            {
                Dispatcher.UIThread.VerifyAccess();
                closed++;
            };
            shown.Show();
            var unshown = HeadlessMainWindow.Create();
            unshown.Closed += (_, _) =>
            {
                Dispatcher.UIThread.VerifyAccess();
                closed++;
            };
        }, CancellationToken.None);

        closed.Should().Be(2);
    }

    [Fact]
    public async Task Dispatch_closes_windows_when_the_test_body_throws()
    {
        var closed = false;
        var act = async () => await HeadlessUiThread.Dispatch(() =>
        {
            var window = HeadlessMainWindow.Create();
            window.Closed += (_, _) => closed = true;
            throw new InvalidOperationException("test failure");
        }, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("test failure");
        closed.Should().BeTrue();
    }
}
