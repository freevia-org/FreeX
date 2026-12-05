using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Free.Shared.Ribbon.Avalonia;

namespace Free.Shared.Ribbon.Tests;

public sealed class AvaloniaRibbonComboBlurIntentTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task UnchangedFocusExitDoesNotExecuteOrStealTheNewTargetsFocus() => WithCombo(context =>
    {
        context.Input.Focus().Should().BeTrue();
        context.Input.Text.Should().Be("11");
        context.Other.Focus().Should().BeTrue();
        context.Command.Values.Should().BeEmpty();
        context.Other.IsFocused.Should().BeTrue();
        context.Document.Text.Should().BeNullOrEmpty();
    });

    [Fact]
    public Task EditingThenRestoringTheFocusEntryValueDoesNotCommitOnBlur() => WithCombo(context =>
    {
        context.Input.Focus().Should().BeTrue();
        Type(context, "24");
        Type(context, "11");
        context.Combo.Text.Should().Be("11");
        context.Command.Values.Should().BeEmpty();
        context.Other.Focus().Should().BeTrue();
        context.Command.Values.Should().BeEmpty();
        context.Other.IsFocused.Should().BeTrue();
    });

    [Fact]
    public Task DeactivationAndReactivationDoNotCommitAnUneditedValue() => WithCombo(context =>
    {
        context.Input.Focus().Should().BeTrue();
        var otherWindow = new Window { Width = 200, Height = 100 };
        try
        {
            otherWindow.Show(); otherWindow.Activate(); Dispatcher.UIThread.RunJobs();
            context.Window.Activate(); Dispatcher.UIThread.RunJobs();
            context.Command.Values.Should().BeEmpty();
            context.Window.FocusManager!.GetFocusedElement().Should().BeSameAs(context.Input);
        }
        finally { otherWindow.Close(); }
    });

    [Fact]
    public Task ExplicitEnterStillAuthorsTheUnchangedDisplayedValue() => WithCombo(context =>
    {
        context.Input.Focus().Should().BeTrue();
        context.Combo.Text.Should().Be("11");
        context.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        context.Command.Values.Should().Equal("11");
        context.Document.IsFocused.Should().BeTrue();
    });

    [Fact]
    public Task ExplicitCatalogConfirmationStillAuthorsTheCurrentItem() => WithCombo(context =>
    {
        context.Input.Focus().Should().BeTrue();
        context.Combo.SelectedIndex.Should().Be(1);
        context.Combo.IsDropDownOpen = true;
        context.Window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        context.Command.Values.Should().BeEmpty();
        var item = context.Combo.ContainerFromIndex(1).Should().BeAssignableTo<Control>().Subject;
        var popup = TopLevel.GetTopLevel(item)!;
        var point = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), popup)!.Value;
        popup.MouseDown(point, MouseButton.Left); popup.MouseUp(point, MouseButton.Left);
        context.Command.Values.Should().Equal("11");
        context.Document.IsFocused.Should().BeTrue();
    });

    [Fact]
    public Task SilentStateRefreshIsNotTreatedAsAnEditOnFocusExit() => WithCombo(context =>
    {
        context.Input.Focus().Should().BeTrue();
        context.Command.Value = "12";
        AvaloniaRibbonRenderer.SyncToggleStates(context.Content, context.Registry);
        context.Combo.Text.Should().Be("12");
        context.Command.Values.Should().BeEmpty();
        context.Other.Focus().Should().BeTrue();
        context.Command.Values.Should().BeEmpty();
        context.Other.IsFocused.Should().BeTrue();
    });

    [Fact]
    public Task ANewFocusSessionStillCommitsTheEntireChangedTypedValueOnce() => WithCombo(context =>
    {
        context.Input.Focus().Should().BeTrue();
        context.Other.Focus().Should().BeTrue();
        context.Command.Values.Should().BeEmpty();
        context.Input.Focus().Should().BeTrue();
        Type(context, "24");
        context.Command.Values.Should().BeEmpty();
        context.Other.Focus();
        context.Command.Values.Should().Equal("24");
        context.Document.IsFocused.Should().BeTrue();
    });

    private static void Type(Context context, string value)
    {
        context.Input.SelectAll();
        context.Window.KeyTextInput(value);
    }

    private static Task WithCombo(Action<Context> action) => Session.Dispatch(() =>
    {
        var command = new RecordingCommand(); var registry = new RibbonCommandRegistry(); registry.Register("size", command);
        var document = new TextBox(); var other = new TextBox();
        var tab = new RibbonDefinitionBuilder().Tab("home", "Home", "H", tab => tab.Group("font", "Font", "F", 1,
            group => group.ComboBox("size", "Size", combo => combo with { Items = ["8", "11", "12", "24"] })))
            .Build().FindTab("home")!;
        var content = AvaloniaRibbonRenderer.BuildTabContent(tab, registry, afterExecute: () => document.Focus());
        var window = new Window { Width = 420, Height = 240,
            Content = new StackPanel { Children = { content, document, other } } };
        window.Show(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        try
        {
            var combo = content.GetLogicalDescendants().OfType<ComboBox>().Single();
            var input = combo.GetVisualDescendants().OfType<TextBox>().Single();
            action(new(window, content, combo, input, document, other, registry, command));
        }
        finally { window.Close(); }
    }, CancellationToken.None);

    private sealed record Context(Window Window, Control Content, ComboBox Combo, TextBox Input,
        TextBox Document, TextBox Other, RibbonCommandRegistry Registry, RecordingCommand Command);

    private sealed class RecordingCommand : IRibbonStatefulCommand
    {
        public string Value { get; set; } = "11";
        public List<string?> Values { get; } = [];
        public void Execute(RibbonCommandContext context) => Values.Add(context.SelectedValue);
        public RibbonCommandState GetState() => new(Value: Value);
    }
}
