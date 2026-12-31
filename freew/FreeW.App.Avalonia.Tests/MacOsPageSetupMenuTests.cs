using Avalonia.Controls;
using FreeW.App.Localization;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsPageSetupMenuTests
{
    [Fact]
    public async Task File_menu_exposes_page_setup_without_a_conflicting_shortcut()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var menu = window.CreateMacOsFileMenu();
                var file = Assert.IsType<NativeMenuItem>(menu.Items[0]);
                var item = Assert.Single(file.Menu!.Items.OfType<NativeMenuItem>(),
                    item => Equals(item.Header, UiText.Get("MacMenu_PageSetup")));
                Assert.Null(item.Gesture);
                Assert.NotNull(item.Command);
                Assert.True(item.Command.CanExecute(null));
            }
            finally { window.Close(); }
        });
        Assert.True(ran);
    }

    [Fact]
    public void Page_setup_command_dispatches_to_the_supplied_workflow()
    {
        var calls = 0;
        var item = MainWindow.CreateMacOsPageSetupItem(() => calls++);
        Assert.True(item.Command!.CanExecute(null));
        item.Command.Execute(null);
        Assert.Equal(1, calls);
    }
}
