using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Free.Shared.Ribbon;

namespace Free.Shared.Ribbon.Wpf;

/// <summary>
/// Hosts one ribbon group and can swap through the shared adaptive presentations before reaching a
/// collapsed single-button form (icon + group label + chevron) that opens the full group in a popup.
/// State selection is driven by <see cref="RibbonAdaptivePanel"/> based on available width.
/// </summary>
public sealed class RibbonGroupHost : ContentControl
{
    /// <summary>Approximate width of the collapsed single-button form (button + spacing).</summary>
    public const double CollapsedWidth = 64;

    public int Priority { get; }
    public double FullWidth { get; set; }
    internal double LayoutWidth { get; set; }

    /// <summary>The group's display name (header). Exposed so group-discovery queries and test harnesses
    /// can identify the host without reaching into its private group model.</summary>
    public string GroupName => _group.Header;

    /// <summary>The group's stable definition id (matched by a tab's scaling policy).</summary>
    public string GroupId => _group.Id;

    /// <summary>
    /// Raised after the host swaps between its full, compact, or collapsed presentation.
    /// App-specific gallery surfaces use this to populate each newly materialized compact tree.
    /// </summary>
    public event EventHandler? PresentationChanged;

    /// <summary>The full (expanded) group grid this host renders. Always the same instance regardless
    /// of whether the host is currently showing a compact or collapsed presentation, so discovery can
    /// find the group's authored full surface even while responsive layout is active.</summary>
    public FrameworkElement GroupContent => _full;

    public double MeasureWidth(
        RibbonAdaptiveGroupState state,
        Size availableSize,
        double adaptiveAvailableWidth)
    {
        if (!Supports(state, adaptiveAvailableWidth))
            state = RibbonAdaptiveGroupState.Full;

        if (state == RibbonAdaptiveGroupState.Collapsed)
            return CollapsedWidth;

        var presentation = GetPresentation(state);
        presentation.Measure(availableSize);
        return Math.Max(presentation.DesiredSize.Width, WidthHintFor(state));
    }

    private readonly RibbonGroup _group;
    private readonly FrameworkElement _full;
    private readonly System.Func<RibbonAdaptiveGroupState, FrameworkElement> _presentationFactory;
    private readonly Dictionary<RibbonAdaptiveGroupState, FrameworkElement> _presentations = new();
    private readonly System.Func<FrameworkElement> _popupContentFactory;
    private readonly FrameworkElement _resourceHost;
    private readonly string? _collapsedKeyTip;
    private readonly System.Func<ContextMenu>? _collapsedMenuFactory;
    private FrameworkElement? _collapsedButton;
    private RibbonAdaptiveGroupState _layoutState;

    public RibbonGroupHost(
        RibbonGroup group,
        FrameworkElement full,
        System.Func<RibbonAdaptiveGroupState, FrameworkElement> presentationFactory,
        System.Func<FrameworkElement> popupContentFactory,
        FrameworkElement resourceHost,
        string? collapsedKeyTip = null,
        System.Func<ContextMenu>? collapsedMenuFactory = null)
    {
        _group = group;
        _full = full;
        _presentationFactory = presentationFactory;
        _presentations[RibbonAdaptiveGroupState.Full] = full;
        _popupContentFactory = popupContentFactory;
        _resourceHost = resourceHost;
        _collapsedKeyTip = collapsedKeyTip;
        _collapsedMenuFactory = collapsedMenuFactory;
        Priority = group.Priority;
        VerticalAlignment = VerticalAlignment.Stretch;
        Content = full;
    }

    public RibbonAdaptiveGroupState LayoutState
    {
        get => _layoutState;
        set
        {
            if (_layoutState == value)
                return;
            _layoutState = value;
            if (value == RibbonAdaptiveGroupState.Collapsed)
            {
                Width = CollapsedWidth;
                MinWidth = CollapsedWidth;
            }
            else
            {
                ClearValue(WidthProperty);
                ClearValue(MinWidthProperty);
            }
            Content = value == RibbonAdaptiveGroupState.Collapsed
                ? (_collapsedButton ??= BuildCollapsedButton())
                : GetPresentation(value);
            PresentationChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool Collapsed
    {
        get => LayoutState == RibbonAdaptiveGroupState.Collapsed;
        set => LayoutState = value ? RibbonAdaptiveGroupState.Collapsed : RibbonAdaptiveGroupState.Full;
    }

    private FrameworkElement GetPresentation(RibbonAdaptiveGroupState state)
    {
        if (state == RibbonAdaptiveGroupState.Full)
            return _full;

        if (_presentations.TryGetValue(state, out var presentation))
            return presentation;

        presentation = _presentationFactory(state);
        _presentations.Add(state, presentation);
        return presentation;
    }

    internal RibbonAdaptiveGroupState NextFallbackState(double adaptiveAvailableWidth)
    {
        foreach (var state in new[]
                 {
                     RibbonAdaptiveGroupState.SmallWithLabels,
                     RibbonAdaptiveGroupState.IconOnly,
                     RibbonAdaptiveGroupState.Collapsed
                 })
        {
            if ((int)state > (int)LayoutState && Supports(state, adaptiveAvailableWidth))
                return state;
        }

        return LayoutState;
    }

    internal bool TryGetNextExpandedState(
        double adaptiveAvailableWidth,
        out RibbonAdaptiveGroupState expandedState)
    {
        for (var stateValue = (int)LayoutState - 1;
             stateValue >= (int)RibbonAdaptiveGroupState.Full;
             stateValue--)
        {
            var candidate = (RibbonAdaptiveGroupState)stateValue;
            if (Supports(candidate, adaptiveAvailableWidth))
            {
                expandedState = candidate;
                return true;
            }
        }

        expandedState = LayoutState;
        return false;
    }

    private bool Supports(RibbonAdaptiveGroupState state, double adaptiveAvailableWidth) =>
        state is RibbonAdaptiveGroupState.Full or RibbonAdaptiveGroupState.Collapsed ||
        _group.Sizing.EnableCompactPresentation &&
        (_group.Sizing.CompactPresentationMinimumWidth is not { } minimumWidth ||
         adaptiveAvailableWidth >= minimumWidth) &&
        (_group.Sizing.CompactPresentationMaximumWidth is not { } maximumWidth ||
         adaptiveAvailableWidth <= maximumWidth) &&
        _group.Sizing.SupportedVariants.Contains(state);

    private double WidthHintFor(RibbonAdaptiveGroupState state) =>
        _group.Sizing.Hints is { } hints
            ? state switch
            {
                RibbonAdaptiveGroupState.Full => hints.FullWidth,
                RibbonAdaptiveGroupState.SmallWithLabels => hints.SmallWithLabelsWidth,
                RibbonAdaptiveGroupState.IconOnly => hints.IconOnlyWidth,
                _ => 0
            }
            : 0;

    private FrameworkElement BuildCollapsedButton()
    {
        // Use the shared representative icon choice so collapsed groups tell the same story across renderers.
        var representativeIcon = RibbonCollapsedGroupPresentationPlanner.GetRepresentativeIcon(_group);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(new RibbonIcon
        {
            Kind = representativeIcon.Icon.Kind,
            CommandName = representativeIcon.CommandName ?? string.Empty,
            IconSize = 36,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        var caption = new TextBlock
        {
            Text = _group.Header,
            FontSize = 11,
            TextAlignment = TextAlignment.Center,
            // Collapsed groups have a fixed 58-DIP caption lane. Keep the group button one line tall
            // and trim longer names rather than letting a second line squeeze the representative icon.
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center,
            Width = 58,
            Margin = new Thickness(0, 2, 0, 0)
        };
        stack.Children.Add(caption);
        stack.Children.Add(new TextBlock
        {
            Text = "\u25BE",
            FontSize = 9,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Opacity = 0.85
        });

        // Keep the rendered width just under RibbonGroupHost.CollapsedWidth (the value the fit decision
        // budgets per collapsed group) so the strip never edges over the viewport.
        // RibbonBtn's default 4-DIP horizontal padding leaves only 50 DIPs for this fixed 58-DIP
        // caption. Give collapsed groups the complete lane so centered text is never clipped at its
        // leading edge.
        var button = new Button { Width = 58, Padding = new Thickness(0), Content = stack };
        if (_resourceHost.TryFindResource("RibbonBtn") is Style style)
            button.Style = style;

        // Mark the collapsed button so keytip systems can treat it as a group overflow: it carries the
        // group's derived keytip + title and a menu of the group's commands.
        RibbonMetadata.SetRole(button, RibbonMetadataRole.CollapsedGroupButton);
        if (!string.IsNullOrEmpty(_collapsedKeyTip))
            RibbonTooltip.SetKeyTip(button, _collapsedKeyTip);
        if (!string.IsNullOrEmpty(_group.Header))
            RibbonTooltip.SetTitle(button, _group.Header);
        if (_collapsedMenuFactory is not null)
        {
            var contextMenu = _collapsedMenuFactory();
            RibbonWpfPopupAdapter.Configure(contextMenu, button, _resourceHost);
            button.ContextMenu = contextMenu;
            button.Click += (_, _) => contextMenu.IsOpen = true;
            return Wrap(button);
        }

        var popup = new Popup { Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true, PlacementTarget = button };
        button.Click += (_, _) =>
        {
            popup.Child = new Border
            {
                Background = RibbonThemeBrushes.Resolve(_resourceHost, "RibbonSurface", Brushes.White),
                BorderBrush = RibbonThemeBrushes.Resolve(_resourceHost, "Border", Brushes.Gray),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                Child = _popupContentFactory()
            };
            popup.IsOpen = true;
        };

        var container = new Grid { Width = CollapsedWidth, MinWidth = CollapsedWidth };
        container.Children.Add(button);
        container.Children.Add(popup);
        return container;
    }

    private static FrameworkElement Wrap(FrameworkElement element)
    {
        var grid = new Grid { Width = CollapsedWidth, MinWidth = CollapsedWidth };
        grid.Children.Add(element);
        return grid;
    }
}

/// <summary>
/// Lays ribbon group hosts left-to-right and, when the available width is insufficient, steps their
/// command presentations down before collapsing the lowest-priority groups to popup buttons. Realtime:
/// WPF re-measures on resize.
/// </summary>
public sealed class RibbonAdaptivePanel : Panel
{
    private const double GroupSpacing = 6;
    private const double MinimumUnusedWidthForReclaim = 320;
    private const double MinimumUnusedWidthRatioForReclaim = 0.35;

    // Contextual tabs are shown after the initial ribbon warm-up; refresh their full-width budget from
    // the preserved expanded group so a previously collapsed surface cannot under-plan and clip.
    public bool RefreshFullWidthsFromFullContent { get; set; }

    /// <summary>The tab's authored Office reduction sequence, if any (see <see cref="RibbonTab.ScalingPolicy"/>).</summary>
    public IReadOnlyList<RibbonScalingStep>? ScalingPolicy { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = Children.Cast<UIElement>().ToList();
        var hosts = children.OfType<RibbonGroupHost>().ToList();
        var infinite = new Size(double.PositiveInfinity, availableSize.Height);
        var spacing = GroupSpacing * Math.Max(0, children.Count - 1);

        // Measure every child in its current state first so non-host chrome is current, then measure each
        // group's adaptive presentations directly. The budget must not depend on which state a previous
        // pass selected; otherwise the same tab/width can produce different results after resizing.
        foreach (var child in children)
            child.Measure(infinite);
        var available = ResolveMeasuredAvailableWidth(this, availableSize.Width);
        var fitAvailable = double.IsInfinity(available) ? available : Math.Max(0, available - 4);

        foreach (var host in hosts)
        {
            host.FullWidth = host.MeasureWidth(RibbonAdaptiveGroupState.Full, infinite, fitAvailable);
            host.LayoutWidth = host.MeasureWidth(host.LayoutState, infinite, fitAvailable);
        }

        var nonHostWidth = children
            .Where(c => c is not RibbonGroupHost)
            .Sum(c => c.DesiredSize.Width);

        // Decide the complete adaptive state set from measured presentation widths through the shared,
        // renderer-neutral planner, then apply only the groups whose state flips.
        if (!double.IsInfinity(fitAvailable))
        {
            var orderedHosts = hosts
                .Select((host, index) => new { Host = host, Index = index })
                .OrderByDescending(entry => entry.Host.Priority)
                .ThenBy(entry => entry.Index)
                .ToList();
            var orderedStates = RibbonAdaptiveLayoutPlanner.Plan(
                fitAvailable,
                orderedHosts
                    .Select(entry => new RibbonAdaptiveGroup(
                        entry.Host.GroupName,
                        entry.Host.FullWidth,
                        entry.Host.MeasureWidth(RibbonAdaptiveGroupState.SmallWithLabels, infinite, fitAvailable),
                        entry.Host.MeasureWidth(RibbonAdaptiveGroupState.IconOnly, infinite, fitAvailable),
                        RibbonGroupHost.CollapsedWidth,
                        entry.Host.GroupId))
                    .ToList(),
                fixedChromeWidth: nonHostWidth + spacing,
                scalingPolicy: ScalingPolicy);

            for (var index = 0; index < orderedHosts.Count; index++)
                orderedHosts[index].Host.LayoutState = orderedStates[index];
        }

        // Re-measure the groups whose state just flipped (unchanged ones short-circuit).
        foreach (var child in children)
        {
            if (child is RibbonGroupHost { Collapsed: true } collapsedHost)
            {
                collapsedHost.Measure(new Size(RibbonGroupHost.CollapsedWidth, availableSize.Height));
                collapsedHost.LayoutWidth = RibbonGroupHost.CollapsedWidth;
            }
            else
            {
                child.Measure(infinite);
                if (child is RibbonGroupHost expandedHost)
                {
                    expandedHost.LayoutWidth = expandedHost.MeasureWidth(expandedHost.LayoutState, infinite, fitAvailable);
                    // Measuring the presentation directly can leave the host's own DesiredSize at the
                    // width of the presentation it showed before; WPF then arranges the host at that
                    // stale, wider size (and overlaps its neighbours). Measure the host at its layout
                    // width so its DesiredSize matches the slot ArrangeOverride gives it.
                    expandedHost.Measure(new Size(expandedHost.LayoutWidth, availableSize.Height));
                }
            }
        }

        var width = children.Sum(GetChildLayoutWidth) + spacing;
        if (!double.IsInfinity(fitAvailable))
        {
            foreach (var host in EnumerateCollapseCandidates(hosts).Where(h => !h.Collapsed))
            {
                if (width <= fitAvailable)
                    break;

                var previousWidth = GetChildLayoutWidth(host);
                host.LayoutState = host.NextFallbackState(fitAvailable);
                host.Measure(new Size(host.LayoutState == RibbonAdaptiveGroupState.Collapsed
                    ? RibbonGroupHost.CollapsedWidth
                    : double.PositiveInfinity, availableSize.Height));
                host.LayoutWidth = host.MeasureWidth(host.LayoutState, infinite, fitAvailable);
                width += host.LayoutWidth - previousWidth;
            }

            // A fallback plan can leave enough room to restore a useful higher-priority presentation.
            // Always recover from the pathological all-collapsed state; otherwise preserve the existing
            // conservative threshold so ordinary mixed layouts do not churn during resize.
            var recoverFromAllCollapsed = hosts.Count > 0 && hosts.All(host => host.Collapsed);
            foreach (var host in hosts.OrderByDescending(h => h.Priority))
            {
                if ((!recoverFromAllCollapsed && !HasSevereUnusedWidth(width, fitAvailable)) ||
                    !host.TryGetNextExpandedState(fitAvailable, out var expandedState))
                {
                    continue;
                }

                var previousWidth = GetChildLayoutWidth(host);
                // Probe the detached presentation before changing Content/Width on the live host.
                // Temporarily assigning LayoutState here used to replace the visual tree twice on
                // every narrow-width measure pass when the candidate did not fit. Those mutations
                // invalidate layout from inside MeasureOverride and can make WPF's render queue spin
                // until it throws "cross-dependent views". Commit the state only after the measured
                // candidate is known to fit.
                var expandedWidth = host.MeasureWidth(expandedState, infinite, fitAvailable);
                if (width + expandedWidth - previousWidth <= fitAvailable)
                {
                    host.LayoutState = expandedState;
                    host.LayoutWidth = expandedWidth;
                    host.Measure(new Size(expandedWidth, availableSize.Height));
                    width += expandedWidth - previousWidth;
                    continue;
                }

                break;
            }
        }

        var height = children.Count > 0 ? children.Max(c => c.DesiredSize.Height) : 0;
        return new Size(double.IsInfinity(available) ? width : Math.Min(width, available), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        foreach (var child in Children.Cast<UIElement>())
        {
            var w = GetChildLayoutWidth(child);
            child.Arrange(new Rect(x, 0, w, finalSize.Height));
            x += w + GroupSpacing;
        }

        return finalSize;
    }

    private static IEnumerable<RibbonGroupHost> EnumerateCollapseCandidates(IReadOnlyList<RibbonGroupHost> hosts) =>
        hosts
            .Select((Host, Index) => new { Host, Index })
            .OrderBy(entry => entry.Host.Priority)
            .ThenBy(entry => entry.Index)
            .Select(entry => entry.Host);

    private static double GetChildLayoutWidth(UIElement child)
    {
        if (child is RibbonGroupHost host)
        {
            if (host.Collapsed)
                return RibbonGroupHost.CollapsedWidth;

            if (host.LayoutWidth > 0)
                return host.LayoutWidth;

            if (host.FullWidth > 0)
                return host.FullWidth;
        }

        if (child is System.Windows.Shapes.Rectangle { Width: var width and > 0 } &&
            !double.IsNaN(width) &&
            !double.IsInfinity(width))
        {
            return width;
        }

        return child.DesiredSize.Width;
    }

    private static bool HasSevereUnusedWidth(double currentWidth, double fitAvailable)
    {
        var unusedWidth = fitAvailable - currentWidth;
        var threshold = Math.Max(MinimumUnusedWidthForReclaim, fitAvailable * MinimumUnusedWidthRatioForReclaim);
        return unusedWidth >= threshold;
    }

    private static double ResolveMeasuredAvailableWidth(FrameworkElement element, double measuredWidth)
    {
        if (!double.IsInfinity(measuredWidth))
            return measuredWidth;

        if (element.ActualWidth > 0)
            return element.ActualWidth;

        for (var current = VisualTreeHelper.GetParent(element);
             current is not null;
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is ScrollViewer { ViewportWidth: > 0 } scrollViewer)
                return scrollViewer.ViewportWidth;
        }

        return double.PositiveInfinity;
    }
}
