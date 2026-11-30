using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.Ribbon;
using Free.Shared.Ribbon.Avalonia;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class RibbonPopupCommandFocusTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EnterCommand_PreservesExplicitEditorOrDialogFocusAndImmediateTyping(bool dialog) =>
        Session.Dispatch(() =>
        {
            using var host = new PopupHost(moveFocus: true, dialog);
            host.Open();
            host.Press(Key.Enter);

            Assert.Equal(1, host.Executed);
            Assert.False(host.Flyout.IsOpen);
            Assert.True(host.Input.IsFocused);
            (dialog ? host.Dialog! : host.Window).KeyTextInput("typed immediately");
            Pump();
            Assert.Equal("typed immediately", host.Input.Text);
        }, CancellationToken.None);

    [Fact]
    public Task Escape_AfterKeyboardNavigationRestoresAnchorWithoutExecuting() =>
        Session.Dispatch(() =>
        {
            using var host = new PopupHost(moveFocus: true);
            host.Open();
            host.Press(Key.Down);
            Assert.True(host.Items[1].IsFocused);
            host.Press(Key.Up);
            Assert.True(host.Items[0].IsFocused);
            host.Press(Key.Escape);

            Assert.False(host.Flyout.IsOpen);
            Assert.Equal(0, host.Executed);
            Assert.True(host.Anchor.IsFocused);
        }, CancellationToken.None);

    [Fact]
    public Task EnterCommand_WithoutExplicitFocusMoveRestoresAnchor() =>
        Session.Dispatch(() =>
        {
            using var host = new PopupHost(moveFocus: false);
            host.Open();
            host.Press(Key.Enter);

            Assert.Equal(1, host.Executed);
            Assert.False(host.Flyout.IsOpen);
            Assert.True(host.Anchor.IsFocused);
        }, CancellationToken.None);

    [Fact]
    public Task Dismissal_WithoutCommandRestoresAnchor() =>
        Session.Dispatch(() =>
        {
            using var host = new PopupHost(moveFocus: true);
            host.Open();
            host.Flyout.Hide();
            Pump();

            Assert.False(host.Flyout.IsOpen);
            Assert.Equal(0, host.Executed);
            Assert.True(host.Anchor.IsFocused);
        }, CancellationToken.None);

    private sealed class PopupHost : IDisposable
    {
        public Window Window { get; }
        public Window? Dialog { get; }
        public TextBox Input { get; } = new();
        public Button Anchor { get; }
        public MenuFlyout Flyout { get; }
        public MenuItem[] Items { get; }
        public int Executed { get; private set; }

        public PopupHost(bool moveFocus, bool dialog = false)
        {
            Window = new Window { Width = 800, Height = 320 };
            if (dialog)
                Dialog = new Window { Width = 300, Height = 160, Content = Input };
            var definition = new RibbonDefinitionBuilder()
                .Tab("insert", "Insert", "N", tab => tab.Group("tables", "Tables", "T", 1,
                    group => group.Dropdown("table", "Table", new RibbonMenu(new[]
                    {
                        new RibbonMenuItem("2 × 2", "table2"),
                        new RibbonMenuItem("3 × 3", "table3"),
                    }))))
                .Build();
            var registry = new RibbonCommandRegistry();
            registry.Register("table", new Command(() => { }));
            registry.Register("table2", new Command(() => Executed++));
            registry.Register("table3", new Command(() => Executed++));
            var ribbon = AvaloniaRibbonRenderer.BuildRibbon(definition, registry,
                afterExecute: () =>
                {
                    if (moveFocus)
                    {
                        Dialog?.Show(Window);
                        Input.Focus();
                    }
                });
            var panel = new StackPanel { Orientation = Orientation.Vertical };
            panel.Children.Add(ribbon);
            if (!dialog)
                panel.Children.Add(Input);
            Window.Content = panel;
            Window.Show();
            Pump();
            Anchor = ribbon.GetVisualDescendants().OfType<Button>()
                .Single(button => Equals(button.Tag, "table"));
            Flyout = Assert.IsType<MenuFlyout>(Anchor.Flyout);
            Items = Flyout.Items.OfType<MenuItem>().ToArray();
        }

        public void Open()
        {
            Assert.True(Anchor.IsEffectivelyVisible);
            Assert.True(Anchor.Focus());
            Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Pump();
            Assert.True(Flyout.IsOpen);
            Assert.True(Items[0].IsFocused);
        }

        public void Press(Key key)
        {
            var focused = Items.Single(item => item.IsFocused);
            var root = TopLevel.GetTopLevel(focused);
            Assert.NotNull(root);
            root.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            root.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
            Pump();
        }

        public void Dispose()
        {
            Dialog?.Close();
            Window.Close();
            Pump();
        }
    }

    private sealed class Command(Action execute) : IRibbonCommand
    {
        public void Execute(RibbonCommandContext context) => execute();
    }

    private static void Pump()
    {
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();
    }
}
