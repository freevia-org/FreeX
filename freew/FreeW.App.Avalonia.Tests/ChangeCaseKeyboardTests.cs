using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using FreeW.App.Presentation.Dialogs;

namespace FreeW.App.Avalonia.Tests;

public sealed class ChangeCaseKeyboardTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Arrow_keys_move_focus_without_applying_a_choice()
    {
        await Session.Dispatch(() =>
        {
            // The dialog is created through its private constructor by ShowAsync in the
            // application. Construct it here without opening a second modal window.
            var dialog = (ChangeCaseDialog)Activator.CreateInstance(typeof(ChangeCaseDialog), nonPublic: true)!;
            try
            {
                dialog.Show();
                dialog.UpdateLayout();
                var buttons = dialog.GetLogicalDescendants().OfType<Button>().ToArray();
                Assert.Equal(ChangeCaseDialogPlanner.Choices.Count, buttons.Length);
                Assert.True(buttons[0].Focus());

                void Press(Key key, int expected)
                {
                    var current = Assert.Single(buttons, button => button.IsFocused);
                    current.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
                    Assert.True(buttons[expected].IsFocused);
                    Assert.True(dialog.IsVisible);
                }

                Press(Key.Down, 1);
                Press(Key.Down, 2);
                Press(Key.Up, 1);
                Press(Key.Home, 0);
                Press(Key.Up, 0);
                Press(Key.End, buttons.Length - 1);
                Press(Key.Down, buttons.Length - 1);
            }
            finally { dialog.Close(); }
        }, CancellationToken.None);
    }
}
