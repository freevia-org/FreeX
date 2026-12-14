using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;

namespace FreeX.App.Avalonia;

/// <summary>
/// A leaf <see cref="MenuItem"/> that screen readers and UI automation can press. Avalonia's own
/// <see cref="MenuItemAutomationPeer"/> exposes no Invoke pattern, so on macOS an accessibility
/// press (VoiceOver's VO-Space, AXPress from an automation client) on a plain menu item does
/// nothing. This peer adds Invoke: it raises the item's Click, as a mouse click does, and then
/// closes the menu the item sits in. WPF menu items support Invoke out of the box.
/// </summary>
internal sealed class AccessibleMenuItem : MenuItem
{
    protected override Type StyleKeyOverride => typeof(MenuItem);

    protected override AutomationPeer OnCreateAutomationPeer() => new AccessibleMenuItemAutomationPeer(this);

    /// <summary>Runs the item as a click would; returns false when the item is disabled.</summary>
    internal bool InvokeFromAutomation()
    {
        if (!IsEffectivelyEnabled)
            return false;

        RaiseEvent(new RoutedEventArgs(ClickEvent, this));
        if (!StaysOpenOnClick)
            this.FindLogicalAncestorOfType<MenuBase>()?.Close();

        return true;
    }

    private sealed class AccessibleMenuItemAutomationPeer(AccessibleMenuItem owner)
        : MenuItemAutomationPeer(owner), IInvokeProvider
    {
        public void Invoke() => ((AccessibleMenuItem)Owner).InvokeFromAutomation();
    }
}
