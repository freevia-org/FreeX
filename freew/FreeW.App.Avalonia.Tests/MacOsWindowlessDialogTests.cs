using Avalonia.Controls;
using FreeW.App.Avalonia;
using FreeW.App.Presentation.Options;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsWindowlessDialogTests
{
    [Fact]
    public async Task Dialogs_are_reused_until_closed_and_kinds_are_independent()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var host = new MacOsWindowlessDialogHost();
            var created = new List<Window>();
            Window Create()
            {
                var window = new Window();
                created.Add(window);
                return window;
            }

            Assert.False(host.TryActivate(MacOsApplicationDialogKind.Settings));
            host.Show(MacOsApplicationDialogKind.Settings, Create);
            host.Show(MacOsApplicationDialogKind.Settings, Create);
            host.Show(MacOsApplicationDialogKind.About, Create);
            Assert.Equal(2, created.Count);
            created[0].Close();
            Assert.False(host.TryActivate(MacOsApplicationDialogKind.Settings));
            Assert.True(host.TryActivate(MacOsApplicationDialogKind.About));
            host.Show(MacOsApplicationDialogKind.Settings, Create);
            Assert.Equal(3, created.Count);
            created[1].Close();
            created[2].Close();
            Assert.False(host.TryActivate(MacOsApplicationDialogKind.About));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Failed_windowless_settings_commit_keeps_dialog_open_and_cancel_does_not_commit()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var attempts = 0;
            var dialog = new OptionsDialog(new FreeWOptions(), _ => { attempts++; return "Save failed"; });
            dialog.Show();
            dialog.Accept();
            Assert.Equal(1, attempts);
            Assert.Null(dialog.Result);
            Assert.True(dialog.IsVisible);
            dialog.Close();
            Assert.Equal(1, attempts);
        });
        Assert.True(ran);
    }
}
