using System;
using System.Threading.Tasks;
using Free.Shared.Shell.Avalonia;
using FreeP.Core.Model;

namespace FreeP.App.Avalonia.Tests;

public sealed class HeadlessWindowLifetimeTests
{
    [Fact]
    public async Task Window_scope_releases_autosave_registration_even_when_action_fails()
    {
        var baseline = AvaloniaAutosaveHost<Presentation>.ActiveCount;
        var available = await HeadlessUiThread.Run(() => { });
        if (!available) return;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await HeadlessUiThread.RunWithWindow(_ =>
            {
                AvaloniaAutosaveHost<Presentation>.ActiveCount.Should().Be(baseline + 1);
                throw new InvalidOperationException("test failure");
            });
        });

        error.Message.Should().Be("test failure");
        AvaloniaAutosaveHost<Presentation>.ActiveCount.Should().Be(baseline);
    }
}
