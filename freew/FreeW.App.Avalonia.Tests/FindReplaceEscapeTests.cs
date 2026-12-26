using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia.Tests;

public sealed class FindReplaceEscapeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);

    [Fact]
    public async Task Escape_closes_from_an_option_after_dropdown_gets_first_escape()
    {
        await Session.Dispatch(() =>
        {
            var dialog = new FindReplaceDialog(new DocumentView());
            var closed = false;
            dialog.Closed += (_, _) => closed = true;
            try
            {
                dialog.Show();
                dialog.UpdateLayout();
                var dropdown = Assert.Single(dialog.GetLogicalDescendants().OfType<ComboBox>());
                dropdown.IsDropDownOpen = true;
                dropdown.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                Assert.False(closed);
                dropdown.IsDropDownOpen = false;

                var option = dialog.GetLogicalDescendants().OfType<CheckBox>().First();
                Assert.True(option.Focus());
                option.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                Assert.True(closed);
            }
            finally { if (!closed) dialog.Close(); }
        }, CancellationToken.None);
    }
}
