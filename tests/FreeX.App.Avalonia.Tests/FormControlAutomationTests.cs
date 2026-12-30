using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using FreeX.App.Avalonia;
using FreeX.App.Presentation.Drawing;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormControlAutomationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public Task CheckBoxAndOptionButtonExposeWorkingActions() => Session.Dispatch(() =>
    {
        var check = new FormControlModel { Kind = FormControlKind.CheckBox, Caption = "Include" };
        var option = new FormControlModel { Kind = FormControlKind.OptionButton, Caption = "First" };
        var checkbox = new FormControlVisual(check, 1, (model, _) => model.IsChecked = !model.IsChecked);
        var radio = new FormControlVisual(option, 1, (model, _) => model.IsChecked = true);
        var panel = new StackPanel();
        panel.Children.Add(checkbox);
        panel.Children.Add(radio);
        var window = new Window { Content = panel };
        window.Show();
        try
        {
            var checkPeer = ControlAutomationPeer.CreatePeerForElement(checkbox);
            Assert.Equal(AutomationControlType.CheckBox, checkPeer.GetAutomationControlType());
            Assert.Equal("Include", checkPeer.GetName());
            var toggle = checkPeer.GetProvider<IToggleProvider>()!;
            Assert.Equal(ToggleState.Off, toggle.ToggleState);
            toggle.Toggle();
            Assert.True(check.IsChecked);
            Assert.Equal(ToggleState.On, toggle.ToggleState);
            var radioPeer = ControlAutomationPeer.CreatePeerForElement(radio);
            Assert.Equal(AutomationControlType.RadioButton, radioPeer.GetAutomationControlType());
            var selection = radioPeer.GetProvider<ISelectionItemProvider>()!;
            Assert.False(selection.IsSelected);
            selection.Select();
            Assert.True(option.IsChecked);
            Assert.True(selection.IsSelected);
            checkbox.IsEnabled = false;
            toggle.Toggle();
            Assert.True(check.IsChecked);
        }
        finally { window.Close(); }
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(0.5)]
    public Task ListItemsExposeSelectionAndKeepTheSelectedRowVisible(double zoom) => Session.Dispatch(() =>
    {
        var model = new FormControlModel { Kind = FormControlKind.ListBox, SelectedIndex = 2 };
        var visual = new FormControlVisual(model, zoom, (control, plan) => control.SelectedIndex = plan.ListItemIndex,
            new FormControlListItems(20, index => $"Item {index}")) { Width = 120, Height = 50 };
        var window = new Window { Width = 200, Height = 100, Content = visual };
        window.Show();
        try
        {
            var peer = ControlAutomationPeer.CreatePeerForElement(visual);
            var selection = peer.GetProvider<ISelectionProvider>()!;
            var children = peer.GetChildren()!;
            Assert.NotEmpty(children);
            Assert.Equal("Item 1", children[0].GetName());
            Assert.True(selection.GetSelection().Single().GetProvider<ISelectionItemProvider>()!.IsSelected);
            var first = children[0].GetProvider<ISelectionItemProvider>()!;
            first.Select();
            Assert.Equal(1, model.SelectedIndex);
            Assert.True(first.IsSelected);
            Assert.Same(selection, first.SelectionContainer);
            visual.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.End });
            Assert.Equal(20, model.SelectedIndex);
            Assert.Equal("Item 20", selection.GetSelection().Single().GetName());
            Assert.Contains(peer.GetChildren()!, item => item.GetName() == "Item 20");
        }
        finally { window.Close(); }
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(FormControlKind.DropDown)]
    public Task DropDownExposesSelectionAndExpansion(FormControlKind kind) => Session.Dispatch(() =>
    {
        var model = new FormControlModel { Kind = kind, SelectedIndex = 1, SelectedText = "First" };
        var visual = new FormControlVisual(model, 1, (_, _) => { },
            new FormControlListItems(2, index => index == 1 ? "First" : "Second"))
        { Width = 120, Height = 25 };
        var window = new Window { Width = 250, Height = 150, Content = visual };
        window.Show();
        try
        {
            var peer = ControlAutomationPeer.CreatePeerForElement(visual);
            Assert.Equal(AutomationControlType.ComboBox, peer.GetAutomationControlType());
            Assert.Equal("First", peer.GetProvider<IValueProvider>()!.Value);
            var expansion = peer.GetProvider<IExpandCollapseProvider>()!;
            Assert.Equal(ExpandCollapseState.Collapsed, expansion.ExpandCollapseState);
            expansion.Expand();
            Assert.Equal(ExpandCollapseState.Expanded, expansion.ExpandCollapseState);
            expansion.Collapse();
            Assert.Equal(ExpandCollapseState.Collapsed, expansion.ExpandCollapseState);
        }
        finally { window.Close(); }
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(FormControlKind.Spinner)]
    [InlineData(FormControlKind.ScrollBar)]
    public Task RangeControlsExposeBoundsAndRouteValueChanges(FormControlKind kind) => Session.Dispatch(() =>
    {
        var model = new FormControlModel { Kind = kind, Min = 2, Max = 20, Value = 5, Increment = 2 };
        FormControlInteractionPlan? received = null;
        var visual = new FormControlVisual(model, 1, (_, plan) => received = plan);
        var peer = ControlAutomationPeer.CreatePeerForElement(visual);
        var range = peer.GetProvider<IRangeValueProvider>()!;
        Assert.Equal(2, range.Minimum);
        Assert.Equal(20, range.Maximum);
        Assert.Equal(5, range.Value);
        Assert.Equal(2, range.SmallChange);
        range.SetValue(12);
        Assert.Equal(12, received?.TargetValue);
        Assert.Throws<ArgumentOutOfRangeException>(() => range.SetValue(21));
        return true;
    }, CancellationToken.None);
}
