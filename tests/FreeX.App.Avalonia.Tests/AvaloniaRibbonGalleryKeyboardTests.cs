using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.LogicalTree;
using Free.Shared.Ribbon;
using Free.Shared.Ribbon.Avalonia;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaRibbonGalleryKeyboardTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task GalleryArrowsHighlightWithoutApplyingAndEnterCommitsOnce() => Session.Dispatch(() =>
    {
        var executed = new List<string?>();
        var registry = new RibbonCommandRegistry();
        registry.Register("format", new RecordingCommand(executed));
        var definition = new RibbonDefinitionBuilder()
            .Tab("home", "Home", "H", tab => tab.Group("number", "Number", "N", 1, group =>
                group.ComboBox("format", "Number Format", combo => combo with
                {
                    PresentationKind = RibbonComboBoxPresentationKind.Gallery,
                    Choices =
                    [
                        new("general", "General", null, RibbonComboBoxGalleryPreviewKind.General),
                        new("number", "Number", null, RibbonComboBoxGalleryPreviewKind.Number),
                        new("currency", "Currency", null, RibbonComboBoxGalleryPreviewKind.Currency),
                    ],
                })))
            .Build();
        var content = AvaloniaRibbonRenderer.BuildTabContent(definition.FindTab("home")!, registry);
        var window = new Window { Width = 420, Height = 160, Content = content };
        window.Show();
        window.Measure(new Size(420, 160));
        window.Arrange(new Rect(0, 0, 420, 160));
        try
        {
            var combo = content.GetLogicalDescendants().OfType<ComboBox>().Single();
            combo.Focus();
            Assert.Empty(executed);
            Send(window, Key.Down, PhysicalKey.ArrowDown);
            Assert.True(combo.IsDropDownOpen);
            Assert.Empty(executed);
            Send(window, Key.Down, PhysicalKey.ArrowDown);
            Assert.Empty(executed);
            Send(window, Key.Down, PhysicalKey.ArrowDown);
            Assert.Empty(executed);
            Assert.Equal(0, combo.SelectedIndex);
            Send(window, Key.Enter, PhysicalKey.Enter);
            Assert.False(combo.IsDropDownOpen);
            Assert.Equal(new[] { "number" }, executed);
            combo.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal(new[] { "number" }, executed);

            combo.Focus();
            Send(window, Key.Down, PhysicalKey.ArrowDown);
            Send(window, Key.Down, PhysicalKey.ArrowDown);
            Send(window, Key.Escape, PhysicalKey.Escape);
            Assert.False(combo.IsDropDownOpen);
            Assert.Equal(1, combo.SelectedIndex);
            Assert.Equal(new[] { "number" }, executed);

            // Pointer selection uses the normal selection commit path.
            combo.SelectedIndex = 2;
            combo.RaiseEvent(new FocusChangedEventArgs(InputElement.LostFocusEvent));
            Assert.Equal(new[] { "number", "currency" }, executed);
        }
        finally
        {
            window.Close();
        }
    }, CancellationToken.None);

    private static void Send(Window window, Key key, PhysicalKey physicalKey)
    {
        window.KeyPress(key, RawInputModifiers.None, physicalKey, null);
        if (window.IsVisible)
            window.KeyRelease(key, RawInputModifiers.None, physicalKey, null);
    }

    private sealed class RecordingCommand(List<string?> executed) : IRibbonCommand
    {
        public void Execute(RibbonCommandContext context) => executed.Add(context.SelectedValue);
    }
}
