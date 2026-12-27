using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using FreeW.App.Presentation.Dialogs;

namespace FreeW.App.Avalonia.Tests;

public sealed class CellShadingKeyboardTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Arrow_keys_navigate_palette_without_leaving_its_grid()
    {
        await Session.Dispatch(() =>
        {
            var dialog = new CellShadingDialog();
            try
            {
                dialog.Show();
                dialog.UpdateLayout();
                var buttons = dialog.GetLogicalDescendants().OfType<Button>().ToArray();
                var swatches = buttons.Where(button =>
                    AutomationProperties.GetAutomationId(button)?.StartsWith("CellShadingSwatch", StringComparison.Ordinal) == true).ToArray();
                Assert.Equal(CellShadingDialogPlanner.Palette.Count, swatches.Length);
                Assert.True(swatches[0].Focus());

                void Press(Key key, int expected)
                {
                    var focused = Assert.Single(swatches, button => button.IsFocused);
                    focused.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
                    Assert.True(swatches[expected].IsFocused);
                }

                Press(Key.Right, 1);
                Press(Key.Down, 7);
                Press(Key.Left, 6);
                Press(Key.Left, 6);
                Press(Key.Up, 0);
                Press(Key.End, 11);
                Press(Key.Right, 11);
                Press(Key.Home, 0);
                Assert.Contains(buttons, button =>
                    AutomationProperties.GetAutomationId(button) == CellShadingDialogPlanner.NoColorAutomationId);
            }
            finally { dialog.Close(); }
        }, CancellationToken.None);
    }
}
