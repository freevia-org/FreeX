using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace FreeW.App.Avalonia.Tests;

public sealed class WindowFocusCycleTests
{
    [Fact]
    public async Task F6_cycles_to_ribbon_and_back_without_editing_document()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
        await session.Dispatch(() =>
        {
            var window = new MainWindow(Array.Empty<string>());
            try
            {
                window.Show();
                window.UpdateLayout();
                var editor = window.ActiveDocumentEditorForTests;
                Assert.True(editor.Focus());
                var before = editor.PlainText;
                editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F6 });
                var focused = Assert.IsAssignableFrom<Control>(window.FocusManager?.GetFocusedElement());
                Assert.NotSame(editor, focused);
                Assert.True(focused.IsEffectivelyVisible);
                focused.RaiseEvent(new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent, Key = Key.F6, KeyModifiers = KeyModifiers.Shift
                });
                Assert.True(editor.IsFocused);
                Assert.Equal(before, editor.PlainText);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task Other_F6_modifiers_are_left_unhandled()
    {
        var session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(FreeWHeadlessApp).Assembly);
        await session.Dispatch(() =>
        {
            var window = new MainWindow(Array.Empty<string>());
            try
            {
                window.Show();
                window.UpdateLayout();
                var editor = window.ActiveDocumentEditorForTests;
                Assert.True(editor.Focus());
                var key = new KeyEventArgs
                {
                    RoutedEvent = InputElement.KeyDownEvent, Key = Key.F6, KeyModifiers = KeyModifiers.Control
                };
                editor.RaiseEvent(key);
                Assert.False(key.Handled);
                Assert.True(editor.IsFocused);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }
}
