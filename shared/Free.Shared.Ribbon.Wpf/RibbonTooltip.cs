using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Free.Shared.Ribbon;
using Free.Shared.Ribbon.KeyTips;

namespace Free.Shared.Ribbon.Wpf;

/// <summary>
/// Attached properties that build an Office-style two-line tooltip (bold title + grey description)
/// on any FrameworkElement, plus key-tip metadata and recursive submenu navigation shared by WPF hosts.
/// </summary>
public static class RibbonTooltip
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.RegisterAttached("Title", typeof(string), typeof(RibbonTooltip),
            new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.RegisterAttached("Description", typeof(string), typeof(RibbonTooltip),
            new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty KeyTipProperty =
        DependencyProperty.RegisterAttached("KeyTip", typeof(string), typeof(RibbonTooltip),
            new PropertyMetadata(null, OnKeyTipChanged));

    public static readonly DependencyProperty ScreenTipStyleProperty =
        DependencyProperty.RegisterAttached("ScreenTipStyle", typeof(RibbonScreenTipStyle), typeof(RibbonTooltip),
            new PropertyMetadata(RibbonScreenTipStyle.ShowFeatureDescriptions, OnChanged));

    public static void SetTitle(DependencyObject o, string v) => o.SetValue(TitleProperty, v);
    public static string? GetTitle(DependencyObject o) => (string?)o.GetValue(TitleProperty);

    public static void SetDescription(DependencyObject o, string v) => o.SetValue(DescriptionProperty, v);
    public static string? GetDescription(DependencyObject o) => (string?)o.GetValue(DescriptionProperty);

    public static void SetKeyTip(DependencyObject o, string v) => o.SetValue(KeyTipProperty, v);
    public static string? GetKeyTip(DependencyObject o) => (string?)o.GetValue(KeyTipProperty);

    public static void SetScreenTipStyle(DependencyObject o, RibbonScreenTipStyle v) => o.SetValue(ScreenTipStyleProperty, v);
    public static RibbonScreenTipStyle GetScreenTipStyle(DependencyObject o) =>
        (RibbonScreenTipStyle)o.GetValue(ScreenTipStyleProperty);

    /// <summary>Applies an updated application ScreenTip preference to an already-rendered ribbon subtree.</summary>
    public static void ApplyScreenTipStyle(DependencyObject root, RibbonScreenTipStyle style)
    {
        ArgumentNullException.ThrowIfNull(root);
        var pending = new Stack<DependencyObject>();
        var visited = new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance);
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!visited.Add(current))
                continue;

            if (current is FrameworkElement element &&
                (GetTitle(element) is not null || GetDescription(element) is not null))
            {
                SetScreenTipStyle(element, style);
            }

            foreach (var child in LogicalTreeHelper.GetChildren(current).OfType<DependencyObject>())
                pending.Push(child);
            if (current is Visual or System.Windows.Media.Media3D.Visual3D)
            {
                for (var index = 0; index < VisualTreeHelper.GetChildrenCount(current); index++)
                    pending.Push(VisualTreeHelper.GetChild(current, index));
            }
        }
    }

    public static bool TryOpenSubmenuForKeyTip(ItemsControl menu, string keyTip) =>
        TryOpenSubmenuForKeyTip(menu, keyTip, out _);

    public static bool TryOpenSubmenuForKeyTip(ItemsControl menu, string keyTip, out MenuItem? openedSubmenu) =>
        TryOpenSubmenuForKeyTip(menu, keyTip, scopePrefix: null, out openedSubmenu);

    public static bool TryOpenSubmenuForKeyTip(
        ItemsControl menu,
        string keyTip,
        string? scopePrefix,
        out MenuItem? openedSubmenu)
    {
        ArgumentNullException.ThrowIfNull(menu);

        var normalizedKeyTip = RibbonKeyTipText.Normalize(keyTip);
        if (normalizedKeyTip is null)
        {
            openedSubmenu = null;
            return false;
        }

        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (!item.IsEnabled)
                continue;

            var scopedKeyTip = RibbonKeyTipText.ApplyScopePrefix(GetKeyTip(item), scopePrefix);
            if (string.Equals(scopedKeyTip, normalizedKeyTip, StringComparison.OrdinalIgnoreCase) &&
                item.Items.Count > 0)
            {
                item.IsSubmenuOpen = true;
                openedSubmenu = item;
                return true;
            }

            var wasOpen = item.IsSubmenuOpen;
            if (item.Items.Count > 0)
                item.IsSubmenuOpen = true;

            if (TryOpenSubmenuForKeyTip(item, normalizedKeyTip, scopePrefix, out openedSubmenu))
            {
                item.IsSubmenuOpen = true;
                if (openedSubmenu is not null)
                    openedSubmenu.IsSubmenuOpen = true;
                return true;
            }

            item.IsSubmenuOpen = wasOpen;
        }

        openedSubmenu = null;
        return false;
    }

    private static void OnKeyTipChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MenuItem menuItem)
            menuItem.InputGestureText = RibbonKeyTipText.NormalizeOrEmpty(e.NewValue as string);
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;

        var title = GetTitle(fe);
        var desc  = GetDescription(fe);
        if (!string.IsNullOrWhiteSpace(title) &&
            string.IsNullOrWhiteSpace(AutomationProperties.GetName(fe)))
            AutomationProperties.SetName(fe, title);

        var style = GetScreenTipStyle(fe);
        if (style == RibbonScreenTipStyle.HideScreenTips ||
            (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(desc)))
        {
            fe.ClearValue(FrameworkElement.ToolTipProperty);
            return;
        }

        if (style == RibbonScreenTipStyle.ShowNamesOnly)
            desc = null;

        var panel = new StackPanel { MaxWidth = 270 };

        if (!string.IsNullOrEmpty(title))
            panel.Children.Add(new TextBlock
            {
                Text = title,
                FontWeight = FontWeights.Bold,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, string.IsNullOrEmpty(desc) ? 0 : 3)
            });

        if (!string.IsNullOrEmpty(desc))
            panel.Children.Add(new TextBlock
            {
                Text = desc,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Foreground = Brushes.DimGray
            });

        fe.ToolTip = new ToolTip { Content = panel };
    }
}
