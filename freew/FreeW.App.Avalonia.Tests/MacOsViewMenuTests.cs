using Avalonia.Controls;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsViewMenuTests
{
    [Fact]
    public async Task View_menu_tracks_navigation_and_routes_zoom()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var visible = false;
            var zoomCalls = 0;
            var menu = MainWindow.CreateMacOsViewMenu(() => visible, () => visible = !visible, () => zoomCalls++);
            var items = menu.Items.OfType<NativeMenuItem>().ToArray();
            Assert.Equal(2, items.Length);
            Assert.Equal(MenuItemToggleType.CheckBox, items[0].ToggleType);
            Assert.False(items[0].IsChecked);
            items[0].Command!.Execute(null);
            Assert.True(visible);
            Assert.True(items[0].IsChecked);
            items[0].Command!.Execute(null);
            Assert.False(visible);
            Assert.False(items[0].IsChecked);
            items[1].Command!.Execute(null);
            Assert.Equal(1, zoomCalls);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Native_document_menu_includes_view_between_edit_and_window()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var menu = window.CreateMacOsFileMenu();
                Assert.Equal(4, menu.Items.Count);
                var view = Assert.IsType<NativeMenuItem>(menu.Items[2]);
                Assert.False(string.IsNullOrWhiteSpace(view.Header?.ToString()));
                Assert.Equal(2, view.Menu!.Items.OfType<NativeMenuItem>().Count());
            }
            finally { window.Close(); }
        });
        Assert.True(ran);
    }
}
