using Avalonia.Controls;
using Avalonia.Input;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsFileMenuTests
{
    [Fact]
    public async Task File_menu_exposes_document_commands_and_command_shortcuts()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var menu = window.CreateMacOsFileMenu();
                var file = Assert.IsType<NativeMenuItem>(menu.Items[0]);
                var commands = file.Menu!.Items.OfType<NativeMenuItem>().Where(item => item.Gesture is not null).ToArray();
                Assert.Equal(6, commands.Length);
                var recent = Assert.Single(file.Menu.Items.OfType<NativeMenuItem>(), item => item.Menu is not null);
                Assert.Null(recent.Gesture);
                Assert.Equal(new[] { Key.N, Key.O, Key.S, Key.S, Key.W, Key.P },
                    commands.Select(item => item.Gesture!.Key));
                Assert.Equal(KeyModifiers.Meta | KeyModifiers.Shift, commands[3].Gesture!.KeyModifiers);
                Assert.All(commands.Where((_, index) => index != 3),
                    item => Assert.Equal(KeyModifiers.Meta, item.Gesture!.KeyModifiers));
            }
            finally { window.Close(); }
        });
        Assert.True(ran);
    }
    [Fact]
    public async Task Export_pdf_menu_item_invokes_the_export_workflow_once()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var calls = 0;
            var item = MainWindow.CreateMacOsExportPdfItem(() => calls++);
            Assert.False(string.IsNullOrWhiteSpace(item.Header?.ToString()));
            Assert.True(item.Command!.CanExecute(null));
            item.Command.Execute(null);
            Assert.Equal(1, calls);

            var window = new MainWindow([]);
            try
            {
                var file = Assert.IsType<NativeMenuItem>(window.CreateMacOsFileMenu().Items[0]);
                Assert.Single(file.Menu!.Items.OfType<NativeMenuItem>(), entry =>
                    entry.Command is not null && Equals(entry.Header, item.Header));
            }
            finally { window.Close(); }
        });
        Assert.True(ran);
    }
}
