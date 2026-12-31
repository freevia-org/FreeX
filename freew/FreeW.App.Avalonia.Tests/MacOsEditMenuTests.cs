using Avalonia.Controls;
using Avalonia.Input;
using FreeW.App.Presentation.Shell;

namespace FreeW.App.Avalonia.Tests;

public sealed class MacOsEditMenuTests
{
    [Fact]
    public async Task Edit_menu_exposes_standard_mac_shortcuts()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var menu = window.CreateMacOsFileMenu();
                // File, Edit, View and Window.
                Assert.Equal(4, menu.Items.Count);
                var edit = Assert.IsType<NativeMenuItem>(menu.Items[1]);
                var commands = edit.Menu!.Items.OfType<NativeMenuItem>()
                    .Where(item => item.Gesture is not null).ToArray();
                var findMenu = Assert.Single(edit.Menu.Items.OfType<NativeMenuItem>(), item => item.Menu is not null);
                var findItems = findMenu.Menu!.Items.OfType<NativeMenuItem>().ToArray();
                Assert.Equal(2, findItems.Length);
                Assert.Equal(Key.F, findItems[0].Gesture!.Key);
                Assert.Equal(KeyModifiers.Meta, findItems[0].Gesture!.KeyModifiers);
                Assert.Null(findItems[1].Gesture);
                Assert.Equal(new[] { Key.Z, Key.Z, Key.X, Key.C, Key.V, Key.V, Key.A },
                    commands.Select(item => item.Gesture!.Key));
                Assert.Equal(KeyModifiers.Meta | KeyModifiers.Shift, commands[1].Gesture!.KeyModifiers);
                Assert.Equal(KeyModifiers.Meta | KeyModifiers.Shift, commands[5].Gesture!.KeyModifiers);
                Assert.All(commands.Where((_, index) => index != 1 && index != 5),
                    item => Assert.Equal(KeyModifiers.Meta, item.Gesture!.KeyModifiers));
                Assert.False(string.IsNullOrWhiteSpace(commands[5].Header?.ToString()));
            }
            finally { window.Close(); }
        });
        Assert.True(ran);
    }

    [Theory]
    [InlineData(Key.Z, FreeWKeyboardCommand.Redo)]
    [InlineData(Key.V, FreeWKeyboardCommand.PasteTextOnly)]
    public void Mac_edit_shortcuts_dispatch_only_on_mac(Key key, FreeWKeyboardCommand expected)
    {
        var commands = new List<FreeWKeyboardCommand>();
        var modifiers = KeyModifiers.Meta | KeyModifiers.Shift;
        Assert.True(MainWindow.TryDispatchMacOsEditShortcut(true, key, modifiers, commands.Add));
        Assert.Equal(expected, Assert.Single(commands));
        Assert.False(MainWindow.TryDispatchMacOsEditShortcut(false, key, modifiers, commands.Add));
        Assert.False(MainWindow.TryDispatchMacOsEditShortcut(true, key, KeyModifiers.Meta, commands.Add));
        Assert.False(MainWindow.TryDispatchMacOsEditShortcut(true, key, modifiers | KeyModifiers.Alt, commands.Add));
        Assert.Single(commands);
    }

    [Fact]
    public async Task Find_menu_routes_each_item_to_the_matching_dialog_command()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var commands = new List<FreeWKeyboardCommand>();
            var menu = MainWindow.CreateMacOsFindMenu(commands.Add);
            var items = menu.Menu!.Items.OfType<NativeMenuItem>().ToArray();
            Assert.Equal(2, items.Length);
            Assert.All(items, item => Assert.True(item.Command!.CanExecute(null)));
            items[0].Command!.Execute(null);
            items[1].Command!.Execute(null);
            Assert.Equal(new[] { FreeWKeyboardCommand.Find, FreeWKeyboardCommand.Replace }, commands);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Focused_text_input_owns_edit_commands_even_when_read_only()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var input = new TextBox { Text = "Search text", IsReadOnly = true };
            Assert.True(MainWindow.TryExecuteMacOsTextInputCommand(input, FreeWKeyboardCommand.SelectAll));
            Assert.Equal("Search text", input.SelectedText);
            Assert.True(MainWindow.TryExecuteMacOsTextInputCommand(input, FreeWKeyboardCommand.Cut));
            Assert.Equal("Search text", input.Text);
            Assert.Equal("Search text", input.SelectedText);
            Assert.True(MainWindow.TryExecuteMacOsTextInputCommand(input, FreeWKeyboardCommand.Paste));
            Assert.True(MainWindow.TryExecuteMacOsTextInputCommand(input, FreeWKeyboardCommand.PasteTextOnly));
            Assert.True(MainWindow.TryExecuteMacOsTextInputCommand(input, FreeWKeyboardCommand.Redo));
            Assert.Equal("Search text", input.Text);
            Assert.False(MainWindow.TryExecuteMacOsTextInputCommand(null, FreeWKeyboardCommand.SelectAll));
        });
        Assert.True(ran);
    }
}
