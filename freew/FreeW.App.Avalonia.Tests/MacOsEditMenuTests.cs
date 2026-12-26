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
                Assert.Equal(2, menu.Items.Count);
                var edit = Assert.IsType<NativeMenuItem>(menu.Items[1]);
                var commands = edit.Menu!.Items.OfType<NativeMenuItem>()
                    .Where(item => item is not NativeMenuItemSeparator).ToArray();
                Assert.Equal(new[] { Key.Z, Key.Z, Key.X, Key.C, Key.V, Key.A },
                    commands.Select(item => item.Gesture!.Key));
                Assert.Equal(KeyModifiers.Meta | KeyModifiers.Shift, commands[1].Gesture!.KeyModifiers);
                Assert.All(commands.Where((_, index) => index != 1),
                    item => Assert.Equal(KeyModifiers.Meta, item.Gesture!.KeyModifiers));
            }
            finally { window.Close(); }
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task Focused_text_input_owns_edit_commands_even_when_read_only()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var window = new MainWindow([]);
            var input = new TextBox { Text = "Search text", IsReadOnly = true };
            window.Content = input;
            window.Show();
            try
            {
                Assert.True(input.Focus());
                Assert.Same(input, window.FocusManager!.GetFocusedElement());
                window.ExecuteMacOsEditCommand(FreeWKeyboardCommand.SelectAll);
                Assert.Equal("Search text", input.SelectedText);
                window.ExecuteMacOsEditCommand(FreeWKeyboardCommand.Cut);
                Assert.Equal("Search text", input.Text);
                Assert.Equal("Search text", input.SelectedText);
            }
            finally { window.Close(); }
        });
        Assert.True(ran);
    }
}
