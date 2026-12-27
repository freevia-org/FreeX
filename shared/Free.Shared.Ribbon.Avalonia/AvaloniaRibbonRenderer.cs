using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Threading;
using Free.Shared.Ribbon;
using Free.Shared.Ribbon.KeyTips;
using Free.Shared.Theme;
using Free.Shared.Theme.Avalonia;
using System.Runtime.CompilerServices;

namespace Free.Shared.Ribbon.Avalonia;

/// <summary>
/// Renderer-specific opt-ins that let a host adopt richer responsive ribbon presentations without
/// changing the established full-or-collapsed behavior of other Avalonia products.
/// </summary>
public sealed record AvaloniaRibbonRendererOptions(
    bool EnableIntermediateGroupPresentations = false);

/// <summary>
/// Avalonia (cross-platform) realization of a declarative <see cref="RibbonTab"/>.
/// Visually replicates the WPF ribbon (RibbonWpfRenderer + the WPF style resources): a flat white
/// surface with a horizontal strip of groups, each a content row over a header label, controls laid out
/// by <see cref="RibbonControl.PreferredLayout"/> exactly as WPF does — Large = hero (big icon above
/// label), Medium = small icon + label in a row, Small = icon-only — groups that declare a
/// <see cref="RibbonRowBreak"/> stacking into explicit horizontal rows. Buttons are flat (transparent
/// idle, a light hover tint, a subtle checked fill for toggles), tabs use WPF's flat header with an
/// accent underline on the selected tab, and <see cref="RibbonCheckBox"/> renders as a real check box.
/// Behavior is resolved through an <see cref="IRibbonCommandRegistry"/> keyed by command id.
/// </summary>
/// <summary>Raised (bubbling) when a ribbon group swaps in a freshly built compact presentation.</summary>
public sealed class RibbonGroupPresentationShownEventArgs(RoutedEvent routedEvent, Control presentation)
    : RoutedEventArgs(routedEvent)
{
    /// <summary>The newly shown compact presentation; host wiring done on the full controls must be repeated on it.</summary>
    public Control Presentation { get; } = presentation;
}

public static partial class AvaloniaRibbonRenderer
{
    /// <summary>
    /// Bubbles from a group when it shows a compact presentation. The renderer builds each compact
    /// presentation fresh, so hosts that attach behaviour to rendered controls after
    /// <see cref="BuildRibbon"/> (flyouts, focus handlers) handle this to wire the new controls too.
    /// </summary>
    public static readonly RoutedEvent<RibbonGroupPresentationShownEventArgs> GroupPresentationShownEvent =
        RoutedEvent.Register<RibbonGroupPresentationShownEventArgs>(
            "GroupPresentationShown",
            RoutingStrategies.Bubble,
            typeof(AvaloniaRibbonRenderer));

    private const string FileRibbonTabId = "FileTab";
    private const string KeyTipBadgeTag = "RibbonKeyTipBadge";
    private const string SelectedTabUnderlineTag = "Free.Ribbon.SelectedTabUnderline";
    private const string PopupChromeClass = "free-ribbon-popup-chrome";
    private const string SubmenuPlacementClass = "free-ribbon-submenu-placement";
    private const double RibbonCheckBoxHeight = 16;
    private const double WpfRibbonTabControlMinHeight = 132;
    private const double RibbonCheckGlyphSize = 11;
    private const int MaxRowsPerColumn = 3;
    private static readonly AttachedProperty<string?> KeyTipProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("KeyTip", typeof(AvaloniaRibbonRenderer));
    private static readonly ConditionalWeakTable<CheckBox, CheckBoxExecutionState> CheckBoxExecutionStates = new();
    private static readonly ConditionalWeakTable<Control, KeyTipFlyoutState> KeyTipFlyoutStates = new();
    private static readonly ConditionalWeakTable<MenuItem, MenuKeyTipState> MenuKeyTipStates = new();
    private static readonly ConditionalWeakTable<MenuItem, MenuCommandStateBinding> MenuCommandStateBindings = new();
    private static readonly ConditionalWeakTable<Application, object> PopupChromeStyleApplications = new();

    private sealed class KeyTipFlyoutState
    {
        public List<FlyoutBase> OpenFlyouts { get; } = new();
        public HashSet<MenuFlyout> RegisteredMenuFlyouts { get; } = new();
        public bool IsVisible { get; set; }
    }

    private sealed class MenuKeyTipState
    {
        public required Border Badge { get; init; }
        public object? OriginalIcon { get; set; }
    }

    private sealed class MenuCommandStateBinding
    {
        internal required RibbonCommandId CommandId { get; init; }
        internal RibbonMenuItem? Definition { get; init; }
        internal RibbonControl? CollapsedControl { get; init; }
        internal IRibbonStateStore? StateStore { get; init; }
    }

    private sealed class CheckBoxExecutionState
    {
        internal bool IsSynchronizing;
        internal IRibbonStateStore? StateStore;
    }

    private sealed class ComboExecutionState
    {
        internal bool IsSynchronizing;
        internal bool HasPendingSelectionCommit;
        internal string? PendingSelectionValue;
        internal bool HasFocusSession;
        internal string? InitialText;
    }

    private sealed class StateStoreBinding
    {
        private readonly Control _root;
        private readonly IRibbonStateStore _stateStore;
        private readonly IRibbonCommandRegistry _registry;
        private readonly AvaloniaRibbonPalette _palette;

        internal StateStoreBinding(
            Control root,
            IRibbonStateStore stateStore,
            IRibbonCommandRegistry registry,
            AvaloniaRibbonPalette palette)
        {
            _root = root;
            _stateStore = stateStore;
            _registry = registry;
            _palette = palette;
            _root.AttachedToLogicalTree += (_, _) => Attach();
            _root.DetachedFromLogicalTree += (_, _) => Detach();
        }

        private bool _attached;
        private readonly List<(ToggleButton Toggle, EventHandler<AvaloniaPropertyChangedEventArgs> Handler)> _toggleHandlers = new();

        internal void Attach()
        {
            if (_attached)
                return;

            _attached = true;
            _stateStore.StateChanged += OnStateChanged;
            ForEachRibbonDescendant(_root, control =>
            {
                if (control is CheckBox checkBox)
                    CheckBoxExecutionStates.GetOrCreateValue(checkBox).StateStore = _stateStore;

                if (control is ToggleButton toggle && TryGetRenderedCommandId(toggle, out var commandId))
                {
                    EventHandler<AvaloniaPropertyChangedEventArgs> handler = (_, args) =>
                    {
                        if (args.Property == ToggleButton.IsCheckedProperty &&
                            _registry.TryGet(commandId, out IRibbonCommand? _))
                        {
                            // Avalonia changes IsChecked before raising Click. Keep the shared store
                            // current before the command handler observes the toggle.
                            _stateStore.SetChecked(commandId, toggle.IsChecked == true);
                        }
                    };
                    toggle.PropertyChanged += handler;
                    _toggleHandlers.Add((toggle, handler));
                }
            });
            ApplyExplicitStates();
        }

        private void Detach()
        {
            if (!_attached)
                return;

            _attached = false;
            _stateStore.StateChanged -= OnStateChanged;
            foreach (var (toggle, handler) in _toggleHandlers)
                toggle.PropertyChanged -= handler;
            _toggleHandlers.Clear();

            ForEachRibbonDescendant(_root, control =>
            {
                if (control is CheckBox checkBox)
                    CheckBoxExecutionStates.GetOrCreateValue(checkBox).StateStore = null;
            });
        }

        private void OnStateChanged(object? sender, RibbonStateChangedEventArgs args) =>
            Apply(args.Id, args.State);

        private void ApplyExplicitStates()
        {
            ForEachRibbonDescendant(_root, control =>
            {
                if (TryGetRenderedCommandId(control, out var commandId) &&
                    _stateStore.TryGetState(commandId, out var state))
                {
                    ApplyControl(control, commandId, state);
                }
            });
        }

        private void Apply(RibbonCommandId commandId, RibbonCommandState state)
        {
            ForEachRibbonDescendant(_root, control =>
            {
                if (TryGetRenderedCommandId(control, out var renderedId) && renderedId == commandId)
                    ApplyControl(control, renderedId, state);
            });
        }

        private void ApplyControl(Control control, RibbonCommandId commandId, RibbonCommandState state)
        {
            var commandIsLive = control is ComboBox ||
                control is Button { Flyout: not null } ||
                _registry.TryGet(commandId, out _);
            if (commandIsLive)
                ApplyRibbonCommandState(control, state, _palette);
        }
    }

    private static readonly ConditionalWeakTable<ComboBox, ComboExecutionState> ComboExecutionStates = new();
    private static readonly ConditionalWeakTable<Control, StateStoreBinding> StateStoreBindings = new();

    internal static AvaloniaRibbonPalette ResolvePalette(RibbonVisualPalette? palette = null) =>
        new(palette ?? RibbonVisualPalette.DefaultNeutral);

    internal sealed class AvaloniaRibbonPalette
    {
        public AvaloniaRibbonPalette(RibbonVisualPalette palette)
        {
            SurfaceColor = AvaloniaThemeApplier.ToColor(palette.Surface);
            AccentColor = AvaloniaThemeApplier.ToColor(palette.Accent);
            DividerColor = AvaloniaThemeApplier.ToColor(palette.Divider);
            InlineDividerColor = AvaloniaThemeApplier.ToColor(palette.InlineDivider);
            GroupLabelColor = AvaloniaThemeApplier.ToColor(palette.GroupLabel);
            HoverColor = AvaloniaThemeApplier.ToColor(palette.Hover);
            HoverBorderColor = AvaloniaThemeApplier.ToColor(palette.HoverBorder);
            CheckedColor = AvaloniaThemeApplier.ToColor(palette.Checked);
            TabHoverColor = AvaloniaThemeApplier.ToColor(palette.TabHover);
            TabStripColor = AvaloniaThemeApplier.ToColor(palette.TabStrip);
            TabTextColor = AvaloniaThemeApplier.ToColor(palette.TabText);

            SurfaceBrush = new ImmutableSolidColorBrush(SurfaceColor);
            AccentBrush = new ImmutableSolidColorBrush(AccentColor);
            DividerBrush = new ImmutableSolidColorBrush(DividerColor);
            InlineDividerBrush = new ImmutableSolidColorBrush(InlineDividerColor);
            GroupLabelBrush = new ImmutableSolidColorBrush(GroupLabelColor);
            HoverBrush = new ImmutableSolidColorBrush(HoverColor);
            HoverBorderBrush = new ImmutableSolidColorBrush(HoverBorderColor);
            CheckedBrush = new ImmutableSolidColorBrush(CheckedColor);
            TabHoverBrush = new ImmutableSolidColorBrush(TabHoverColor);
            TabStripBrush = new ImmutableSolidColorBrush(TabStripColor);
            TabTextBrush = new ImmutableSolidColorBrush(TabTextColor);
            CheckBoxTemplate = CreateRibbonCheckBoxTemplate(this);
        }

        internal Color SurfaceColor { get; }
        internal Color AccentColor { get; }
        internal Color DividerColor { get; }
        internal Color InlineDividerColor { get; }
        internal Color GroupLabelColor { get; }
        internal Color HoverColor { get; }
        internal Color HoverBorderColor { get; }
        internal Color CheckedColor { get; }
        internal Color TabHoverColor { get; }
        internal Color TabStripColor { get; }
        internal Color TabTextColor { get; }
        internal IBrush SurfaceBrush { get; }
        internal IBrush AccentBrush { get; }
        internal IBrush DividerBrush { get; }
        internal IBrush InlineDividerBrush { get; }
        internal IBrush GroupLabelBrush { get; }
        internal IBrush HoverBrush { get; }
        internal IBrush HoverBorderBrush { get; }
        internal IBrush CheckedBrush { get; }
        internal IBrush TabHoverBrush { get; }
        internal IBrush TabStripBrush { get; }
        internal IBrush TabTextBrush { get; }
        internal FuncControlTemplate<CheckBox> CheckBoxTemplate { get; }
    }
    // macOS visual-parity switch. Every adjustment gated on this flag corrects a divergence between
    // the Avalonia ribbon on macOS and the Windows reference chrome (clamped tab headers, the tab
    // strip band stopping after the last tab, the editable combo clipping its text, row pitch).
    // Windows and Linux rendering are intentionally left untouched.
    private static readonly bool MacOsChromeParity = OperatingSystem.IsMacOS();
    private static readonly FontFamily RibbonFontFamily =
        new("Segoe UI, Arial, Liberation Sans, Noto Sans, DejaVu Sans, Helvetica, sans-serif");
    private static readonly FuncControlTemplate<Button> RibbonButtonTemplate = new((button, _) =>
    {
        var presenter = new ContentPresenter();
        presenter.Bind(ContentPresenter.ContentProperty, new Binding(nameof(ContentControl.Content)) { Source = button });
        presenter.Bind(ContentPresenter.ContentTemplateProperty, new Binding(nameof(ContentControl.ContentTemplate)) { Source = button });
        presenter.Bind(Layoutable.HorizontalAlignmentProperty, new Binding(nameof(ContentControl.HorizontalContentAlignment)) { Source = button });
        presenter.Bind(Layoutable.VerticalAlignmentProperty, new Binding(nameof(ContentControl.VerticalContentAlignment)) { Source = button });

        var border = new Border
        {
            CornerRadius = new CornerRadius(1),
            Child = presenter,
        };
        border.Bind(Border.BackgroundProperty, new Binding(nameof(TemplatedControl.Background)) { Source = button });
        border.Bind(Border.BorderBrushProperty, new Binding(nameof(TemplatedControl.BorderBrush)) { Source = button });
        border.Bind(Border.BorderThicknessProperty, new Binding(nameof(TemplatedControl.BorderThickness)) { Source = button });
        border.Bind(Border.PaddingProperty, new Binding(nameof(TemplatedControl.Padding)) { Source = button });
        return border;
    });
    private static readonly FuncControlTemplate<ToggleButton> RibbonToggleButtonTemplate = new((button, _) =>
    {
        var presenter = new ContentPresenter();
        presenter.Bind(ContentPresenter.ContentProperty, new Binding(nameof(ContentControl.Content)) { Source = button });
        presenter.Bind(ContentPresenter.ContentTemplateProperty, new Binding(nameof(ContentControl.ContentTemplate)) { Source = button });
        presenter.Bind(Layoutable.HorizontalAlignmentProperty, new Binding(nameof(ContentControl.HorizontalContentAlignment)) { Source = button });
        presenter.Bind(Layoutable.VerticalAlignmentProperty, new Binding(nameof(ContentControl.VerticalContentAlignment)) { Source = button });

        var border = new Border
        {
            CornerRadius = new CornerRadius(1),
            Child = presenter,
        };
        border.Bind(Border.BackgroundProperty, new Binding(nameof(TemplatedControl.Background)) { Source = button });
        border.Bind(Border.BorderBrushProperty, new Binding(nameof(TemplatedControl.BorderBrush)) { Source = button });
        border.Bind(Border.BorderThicknessProperty, new Binding(nameof(TemplatedControl.BorderThickness)) { Source = button });
        border.Bind(Border.PaddingProperty, new Binding(nameof(TemplatedControl.Padding)) { Source = button });
        return border;
    });
    private static FuncControlTemplate<CheckBox> CreateRibbonCheckBoxTemplate(AvaloniaRibbonPalette palette) => new((checkBox, _) =>
    {
        var checkMark = new global::Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M2,5.5 L4.4,8 L9,2.7"),
            Stroke = palette.AccentBrush,
            StrokeThickness = 1.5,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Fill = Brushes.Transparent,
            IsVisible = checkBox.IsChecked == true,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        checkBox.PropertyChanged += (_, args) =>
        {
            if (args.Property == ToggleButton.IsCheckedProperty)
                checkMark.IsVisible = checkBox.IsChecked == true;
        };

        var indicator = new Border
        {
            Width = RibbonCheckGlyphSize,
            Height = RibbonCheckGlyphSize,
            Background = palette.SurfaceBrush,
            BorderBrush = palette.HoverBorderBrush,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 4, 0),
            Child = checkMark,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var presenter = new ContentPresenter
        {
            VerticalAlignment = VerticalAlignment.Center,
        };
        presenter.Bind(ContentPresenter.ContentProperty, new Binding(nameof(ContentControl.Content)) { Source = checkBox });
        presenter.Bind(ContentPresenter.ContentTemplateProperty, new Binding(nameof(ContentControl.ContentTemplate)) { Source = checkBox });

        return new Border
        {
            Padding = new Thickness(0),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    indicator,
                    presenter,
                },
            },
        };
    });
    private static readonly FuncControlTemplate<TabItem> RibbonTabItemTemplate = new((tabItem, _) =>
    {
        var presenter = new ContentPresenter
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        presenter.Bind(ContentPresenter.ContentProperty, new Binding(nameof(HeaderedContentControl.Header)) { Source = tabItem });

        var border = new Border
        {
            Child = presenter,
        };
        border.Bind(Border.BackgroundProperty, new Binding(nameof(TemplatedControl.Background)) { Source = tabItem });
        border.Bind(Border.BorderBrushProperty, new Binding(nameof(TemplatedControl.BorderBrush)) { Source = tabItem });
        border.Bind(Border.BorderThicknessProperty, new Binding(nameof(TemplatedControl.BorderThickness)) { Source = tabItem });
        border.Bind(Border.PaddingProperty, new Binding(nameof(TemplatedControl.Padding)) { Source = tabItem });
        return border;
    });

    /// <summary>
    /// Syncs every <see cref="ToggleButton"/> in the ribbon's live visual tree with its command's
    /// current <see cref="IRibbonStatefulCommand.GetState"/>. Call from the host's RefreshShell so
    /// Bold/Italic/Underline and other format-state buttons reflect the active-cell state.
    /// </summary>
    public static void SyncToggleStates(
        Control ribbon,
        IRibbonCommandRegistry? registry,
        RibbonVisualPalette? palette = null,
        IRibbonStateStore? stateStore = null)
    {
        if (registry is null)
            return;
        var resolvedPalette = ResolvePalette(palette);
        ForEachRibbonDescendant(ribbon, control =>
        {
            if (TryGetRenderedCommandId(control, out var commandId)
                && registry.TryGet(commandId, out var cmd)
                && cmd is IRibbonStatefulCommand stateful)
            {
                var state = stateful.GetState();
                if (stateStore is not null)
                    stateStore.SetState(commandId, state);
                else
                    ApplyRibbonCommandState(control, state, resolvedPalette);
            }
        });
    }

    /// <summary>
    /// Replaces a generated group's visible content lane with host-native content. The factory is invoked
    /// once for every full or compact presentation because Avalonia controls cannot belong to two group
    /// trees at the same time. Collapsed groups deliberately retain the renderer's standard overflow menu.
    /// </summary>
    public static bool TryInjectGroupContent(
        Control ribbon,
        string groupId,
        Func<Control> createContent)
    {
        ArgumentNullException.ThrowIfNull(createContent);
        return TryInjectGroupContent(ribbon, groupId, (_, _) => createContent());
    }

    /// <summary>
    /// Replaces a generated group's visible content lane with host-native content that can adapt to
    /// the current group presentation. Collapsed groups deliberately retain the renderer's standard
    /// overflow menu, so the factory receives only full or compact presentations.
    /// </summary>
    public static bool TryInjectGroupContent(
        Control ribbon,
        string groupId,
        Func<RibbonAdaptiveGroupState, Control> createContent)
    {
        ArgumentNullException.ThrowIfNull(createContent);
        return TryInjectGroupContent(ribbon, groupId, (state, _) => createContent(state));
    }

    /// <summary>
    /// Replaces a generated group's visible content lane with host-native content that can adapt to
    /// the current group presentation and ribbon width. The factory is reinvoked only when that width
    /// changes, allowing a dense gallery to use native reference breakpoints without altering the
    /// shared group's command or overflow behavior.
    /// </summary>
    public static bool TryInjectGroupContent(
        Control ribbon,
        string groupId,
        Func<RibbonAdaptiveGroupState, double, Control> createContent)
    {
        ArgumentNullException.ThrowIfNull(ribbon);
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        ArgumentNullException.ThrowIfNull(createContent);

        var injectedLanes = new Dictionary<Panel, double>();
        var attachedHosts = new HashSet<AvaloniaRibbonGroupHost>();
        void InjectInto(Control presentation, RibbonAdaptiveGroupState state)
        {
            if (presentation is not Grid grid)
                return;

            var lane = grid.Children.OfType<Control>()
                .FirstOrDefault(child => Grid.GetRow(child) == 0) as Panel;
            var availableWidth = ribbon.Bounds.Width;
            if (lane is null ||
                (injectedLanes.TryGetValue(lane, out var previousWidth) &&
                 Math.Abs(previousWidth - availableWidth) < 0.5))
                return;

            lane.Children.Clear();
            lane.Children.Add(createContent(state, availableWidth));
            injectedLanes[lane] = availableWidth;
        }

        void Attach(AvaloniaRibbonGroupHost groupHost)
        {
            if (!attachedHosts.Add(groupHost))
                return;

            InjectInto(groupHost.GroupContent, groupHost.LayoutState);
            groupHost.PropertyChanged += (_, change) =>
            {
                if (change.Property == ContentControl.ContentProperty
                    && groupHost.Content is Control presentation)
                {
                    InjectInto(presentation, groupHost.LayoutState);
                }
            };
        }

        void DiscoverAndAttach()
        {
            ForEachRibbonDescendant(ribbon, control =>
            {
                if (control is AvaloniaRibbonGroupHost candidate
                    && string.Equals(candidate.GroupId, groupId, StringComparison.Ordinal))
                {
                    Attach(candidate);
                }
            });
        }

        // Contextual tabs are added after the initial ribbon tree is built. Re-check during layout
        // so a host can register a visual gallery before its contextual group is first shown, and
        // refresh an already injected gallery after a responsive ribbon-width change.
        DiscoverAndAttach();
        ribbon.LayoutUpdated += (_, _) =>
        {
            DiscoverAndAttach();
            foreach (var groupHost in attachedHosts)
            {
                if (groupHost.Content is Control presentation)
                    InjectInto(presentation, groupHost.LayoutState);
            }
        };
        return true;
    }

    /// <summary>Builds the content panel for one tab (the body shown under the tab header).</summary>
    public static Control BuildTabContent(
        RibbonTab tab,
        IRibbonCommandRegistry? registry = null,
        Action? afterExecute = null,
        RibbonVisualPalette? palette = null,
        IRibbonStateStore? stateStore = null,
        AvaloniaRibbonRendererOptions? options = null)
        => BuildTabContent(
            tab,
            registry,
            afterExecute,
            ResolvePalette(palette),
            stateStore,
            options ?? new AvaloniaRibbonRendererOptions());

    private static Control BuildTabContent(
        RibbonTab tab,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette resolvedPalette,
        IRibbonStateStore? stateStore,
        AvaloniaRibbonRendererOptions options)
    {
        ArgumentNullException.ThrowIfNull(tab);

        var panel = new AvaloniaRibbonAdaptivePanel
        {
            MinHeight = RibbonVisualMetrics.TabContentMinHeight,
            EnableIntermediateGroupPresentations = options.EnableIntermediateGroupPresentations,
            ScalingPolicy = tab.ScalingPolicy,
        };

        var first = true;
        var usedGroupKeyTips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in tab.Groups)
        {
            if (!first)
                panel.Children.Add(BuildGroupDivider(resolvedPalette));
            var collapsedKeyTip = RibbonCollapsedGroupPresentationPlanner.ResolveGroupKeyTip(
                group,
                usedGroupKeyTips);
            panel.Children.Add(new AvaloniaRibbonGroupHost(
                group,
                BuildGroup(group, registry, afterExecute, resolvedPalette, stateStore: stateStore),
                state => BuildGroup(group, registry, afterExecute, resolvedPalette, state, stateStore),
                registry,
                stateStore,
                afterExecute,
                resolvedPalette,
                collapsedKeyTip,
                options.EnableIntermediateGroupPresentations));
            first = false;
        }

        // WPF: Border { Background=FreeXRibbonSurfaceBrush (white); Padding 0,4,0,0 } — no accent rule.
        var result = new Border
        {
            Background = resolvedPalette.SurfaceBrush,
            Padding = new Thickness(0, RibbonVisualMetrics.TabContentTopPadding, 0, 0),
            Child = panel,
        };
        BindStateStore(result, stateStore, registry, resolvedPalette);
        return result;
    }

    private static void BindStateStore(
        Control root,
        IRibbonStateStore? stateStore,
        IRibbonCommandRegistry? registry,
        AvaloniaRibbonPalette palette)
    {
        if (stateStore is null || registry is null || StateStoreBindings.TryGetValue(root, out _))
            return;

        var binding = new StateStoreBinding(root, stateStore, registry, palette);
        StateStoreBindings.Add(root, binding);
        binding.Attach();
    }

    private static void ForEachRibbonDescendant(Control control, Action<Control> visit)
    {
        visit(control);
        switch (control)
        {
            case TabControl tabControl:
                foreach (var item in tabControl.Items.OfType<TabItem>())
                {
                    if (item.Header is Control header)
                        ForEachRibbonDescendant(header, visit);
                    ForEachRibbonDescendant(item, visit);
                }
                break;
            case Panel panel:
                foreach (var child in panel.Children.OfType<Control>())
                    ForEachRibbonDescendant(child, visit);
                break;
            case ContentControl { Content: Control content }:
                ForEachRibbonDescendant(content, visit);
                break;
            case Decorator { Child: { } child }:
                ForEachRibbonDescendant(child, visit);
                break;
        }
    }

    private static Control BuildTabHeader(string header, string? keyTip, AvaloniaRibbonPalette palette)
    {
        var grid = new Grid
        {
            ClipToBounds = false,
            RowDefinitions =
            {
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
                // Reserve exactly the underline thickness as an Auto row pinned to the bottom so the
                // accent bar always gets its full height instead of being squeezed to a hairline.
                new RowDefinition { Height = GridLength.Auto },
            },
            Height = RibbonTabChromeMetrics.HeaderHeight,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            // Windows sizes each tab to its label plus the shared horizontal padding; the 42px floor
            // makes short tabs (File, Data, View, Help) wider than the Windows strip.
            MinWidth = MacOsChromeParity ? 0 : 42,
            Margin = new Thickness(0, 0, RibbonTabChromeMetrics.InterTabGap, 0),
        };
        AddHeaderChild(grid, new TextBlock
        {
            Text = header,
            FontSize = RibbonTabChromeMetrics.FontSize,
            FontFamily = RibbonFontFamily,
            Foreground = palette.TabTextBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(
                RibbonTabChromeMetrics.HeaderHorizontalPadding,
                RibbonTabChromeMetrics.HeaderVerticalPadding,
                RibbonTabChromeMetrics.HeaderHorizontalPadding,
                RibbonTabChromeMetrics.HeaderVerticalPadding),
        }, 0);
        if (!string.IsNullOrWhiteSpace(keyTip))
        {
            var badge = new Border
            {
                Tag = KeyTipBadgeTag,
                Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xCE)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x76, 0x70, 0x5C)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(3, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                IsVisible = false,
                Child = new TextBlock
                {
                    Text = RibbonKeyTipText.NormalizeOrEmpty(keyTip),
                    FontFamily = RibbonFontFamily,
                    FontSize = 10,
                    Foreground = Brushes.Black,
                },
            };
            Grid.SetRow(badge, 0);
            badge.ZIndex = 10;
            grid.Children.Add(badge);
        }
        AddHeaderChild(grid, new Border
        {
            Tag = SelectedTabUnderlineTag,
            Height = RibbonTabChromeMetrics.SelectedUnderlineThickness,
            MinHeight = RibbonTabChromeMetrics.SelectedUnderlineThickness,
            Background = palette.AccentBrush,
            IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Bottom,
        }, 1);
        return grid;
    }

    private static void AddHeaderChild(Grid grid, Control child, int row)
    {
        Grid.SetRow(child, row);
        grid.Children.Add(child);
    }

    /// <summary>Builds a single <see cref="TabItem"/> for a tab (header + content), tagged with the tab id.</summary>
    private static TabItem BuildTabItem(
        RibbonTab tab,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        IRibbonStateStore? stateStore,
        AvaloniaRibbonRendererOptions options)
    {
        var item = new TabItem
        {
            Header = BuildTabHeader(tab.Header, tab.KeyTip, palette),
            Content = BuildTabContent(tab, registry, afterExecute, palette, stateStore, options),
            Tag = tab.Id,
        };
        ApplyRibbonAutomationMetadata(item, tab.Header);
        return item;
    }

    private static TabItem BuildFileTabItem(AvaloniaRibbonPalette palette)
    {
        var item = new TabItem
        {
            Header = BuildTabHeader("File", "F", palette),
            Content = new Border
            {
                Background = palette.SurfaceBrush,
                MinHeight = RibbonVisualMetrics.TabContentMinHeight,
            },
            Tag = FileRibbonTabId,
        };
        ApplyRibbonAutomationMetadata(item, "File");
        return item;
    }

    /// <summary>
    /// Builds a <see cref="TabControl"/> over a whole definition's tabs. When a
    /// <paramref name="contextSource"/> is supplied, the visible tab set is resolved from its current
    /// context (normal tabs plus any contextual tab whose activation key is active) and the strip is
    /// re-synced whenever the source raises <see cref="IRibbonContextSource.ContextChanged"/>:
    /// newly-active contextual tabs are inserted in declaration order, deactivated ones removed, and the
    /// previously-selected tab preserved if it is still visible (otherwise the first tab is selected).
    /// With no source, the strip is the definition's non-contextual tabs (back-compat).
    /// </summary>
    public static Control BuildRibbon(
        RibbonDefinition definition,
        IRibbonCommandRegistry? registry = null,
        IRibbonContextSource? contextSource = null,
        Action? afterExecute = null,
        RibbonVisualPalette? palette = null,
        Action? onFileTabSelected = null,
        IRibbonStateStore? stateStore = null,
        AvaloniaRibbonRendererOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var resolvedPalette = ResolvePalette(palette);
        var resolvedOptions = options ?? new AvaloniaRibbonRendererOptions();

        // WPF: white ribbon surface; no extra TabControl bottom border — the selected tab's 3px accent
        // underline is the only visual divider between the tab strip and the content area below.
        // Avalonia Fluent stacks the 1px control border and the 3px tab accent as two separate visible
        // lines; removing the TabControl border leaves just the single accent underline, matching WPF.
        var tabControl = new TabControl
        {
            Background = resolvedPalette.SurfaceBrush,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0),
        };
        if (MacOsChromeParity)
        {
            // Windows paints the tab strip as a full-width band; Fluent's TabControl only shows the
            // strip colour behind the tab items themselves, so the band stopped after the last tab.
            // Paint the items panel (it stretches across the whole strip row) with the strip brush.
            var tabStripBrush = resolvedPalette.TabStripBrush;
            tabControl.ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { Background = tabStripBrush });
            // Windows closes the ribbon with a 1px rule above the formula bar.
            tabControl.BorderBrush = resolvedPalette.DividerBrush;
            tabControl.BorderThickness = new Thickness(0, 0, 0, 1);
            // WPF MainWindow.xaml pins the RibbonTabs TabControl to MinHeight 132 so the ribbon block
            // (and the grid below it) never changes height between tabs whose groups are all 22px rows.
            tabControl.MinHeight = WpfRibbonTabControlMinHeight;
        }
        ApplyRibbonTheme(tabControl, resolvedPalette);
        tabControl.Items.Add(BuildFileTabItem(resolvedPalette));

        var initialTabs = contextSource is null
            ? (IReadOnlyList<RibbonTab>)WithoutDefinitionFileTab(definition.VisibleTabs).ToArray()
            : ResolveTabStripTabs(definition, contextSource.Current);

        foreach (var tab in initialTabs)
            tabControl.Items.Add(BuildTabItem(tab, registry, afterExecute, resolvedPalette, stateStore, resolvedOptions));

        if (tabControl.Items.Count > 0)
            tabControl.SelectedIndex = tabControl.Items.Count > 1 ? 1 : 0;
        AttachDisplayState(tabControl);
        var lastContentTabIndex = tabControl.SelectedIndex;
        var restoringContentTab = false;
        UpdateTabHeaderSelectionStates(tabControl);
        tabControl.SelectionChanged += (_, _) =>
        {
            if (restoringContentTab)
                return;

            if ((tabControl.SelectedItem as TabItem)?.Tag is string selectedId &&
                string.Equals(selectedId, FileRibbonTabId, StringComparison.Ordinal))
            {
                if (lastContentTabIndex >= 0 && lastContentTabIndex < tabControl.Items.Count)
                {
                    restoringContentTab = true;
                    try
                    {
                        tabControl.SelectedIndex = lastContentTabIndex;
                    }
                    finally
                    {
                        restoringContentTab = false;
                    }
                }

                try
                {
                    onFileTabSelected?.Invoke();
                }
                catch (Exception ex)
                {
                    // Avalonia has no dispatcher-level unhandled-exception hook. A backstage
                    // construction/open failure escaping SelectionChanged terminates the process,
                    // so contain and report it like every other ribbon command boundary.
                    RibbonCommandFaultReporter.Report(ex, FileRibbonTabId);
                }
            }
            else
            {
                lastContentTabIndex = tabControl.SelectedIndex;
            }

            UpdateTabHeaderSelectionStates(tabControl);
        };
        if (contextSource is not null)
        {
            contextSource.ContextChanged += (_, _) =>
            {
                // Adding/removing contextual tabs makes TabControl re-resolve its selection, which can
                // land on index 0 -- the File tab -- and fire the SelectionChanged handler above. That
                // would invoke onFileTabSelected and pop the backstage open purely because the user
                // selected a picture/shape/table. Suppress the handler for the duration of this
                // PROGRAMMATIC sync (the same guard the content-tab restore already uses), then put the
                // selection back on a content tab ourselves.
                var previousContentTabIndex = lastContentTabIndex;
                restoringContentTab = true;
                try
                {
                    SyncContextualTabs(
                        tabControl, definition, registry, contextSource, afterExecute, resolvedPalette, stateStore, resolvedOptions);
                    ApplyDisplayState(tabControl);

                    if ((tabControl.SelectedItem as TabItem)?.Tag is string syncedId &&
                        string.Equals(syncedId, FileRibbonTabId, StringComparison.Ordinal))
                    {
                        tabControl.SelectedIndex =
                            previousContentTabIndex > 0 && previousContentTabIndex < tabControl.Items.Count
                                ? previousContentTabIndex
                                : Math.Min(1, tabControl.Items.Count - 1);
                    }
                }
                finally
                {
                    restoringContentTab = false;
                }

                lastContentTabIndex = tabControl.SelectedIndex;
                UpdateTabHeaderSelectionStates(tabControl);
            };
        }

        return tabControl;
    }

    public static void SetTopLevelKeyTipsVisible(Control ribbon, bool visible)
    {
        ArgumentNullException.ThrowIfNull(ribbon);
        var state = KeyTipFlyoutStates.GetOrCreateValue(ribbon);
        if (!visible)
            CloseKeyTipFlyouts(ribbon);

        state.IsVisible = visible;
        if (visible)
            RegisterRibbonFlyouts(ribbon, state);

        ForEachRibbonDescendant(ribbon, control =>
        {
            if (control is Border { Tag: string tag } badge &&
                string.Equals(tag, KeyTipBadgeTag, StringComparison.Ordinal))
            {
                badge.IsVisible = visible;
            }
        });
    }

    /// <summary>Shows badges for the active keyboard scope without closing an open menu.</summary>
    public static void SetKeyTipScope(Control ribbon, bool showTabs, bool showCommands)
    {
        SetTopLevelKeyTipsVisible(ribbon, true);
        if (FindTabControl(ribbon) is not { } tabs)
            return;

        foreach (var item in tabs.Items.OfType<TabItem>())
        {
            if (item.Header is Control header)
                ForEachRibbonDescendant(header, control => SetBadgeVisible(control, showTabs));
            if (item.Content is Control content)
                ForEachRibbonDescendant(content, control => SetBadgeVisible(control, showCommands && item == tabs.SelectedItem));
        }

        static void SetBadgeVisible(Control control, bool visible)
        {
            if (control is Border { Tag: string tag } badge && tag == KeyTipBadgeTag)
                badge.IsVisible = visible;
        }
    }

    /// <summary>
    /// Shows or hides key-tip badges for the currently visible root scope of a menu flyout.
    /// Nested submenu badges are revealed when their parent scope opens; hiding always clears the
    /// complete menu tree so Escape, completion, and failed routes cannot leave stale badges behind.
    /// </summary>
    public static void SetMenuKeyTipsVisible(FlyoutBase flyout, bool visible)
    {
        if (flyout is MenuFlyout menuFlyout)
            SetMenuKeyTipsVisible(menuFlyout, visible);
    }

    public static void SetMenuKeyTipsVisible(MenuFlyout flyout, bool visible)
    {
        ArgumentNullException.ThrowIfNull(flyout);
        foreach (var item in flyout.Items.OfType<MenuItem>())
            SetMenuItemKeyTipsVisible(item, visible, recurse: !visible);
    }

    /// <summary>Reveals or clears the immediate child scope of a rendered submenu item.</summary>
    public static void SetMenuKeyTipsVisible(MenuItem parent, bool visible)
    {
        ArgumentNullException.ThrowIfNull(parent);
        foreach (var item in parent.Items.OfType<MenuItem>())
            SetMenuItemKeyTipsVisible(item, visible, recurse: !visible);
    }

    private static void RegisterRibbonFlyouts(Control ribbon, KeyTipFlyoutState state)
    {
        var controls = new List<Control>();
        ForEachRibbonDescendant(ribbon, controls.Add);
        foreach (var menuFlyout in controls
                     .OfType<Button>()
                     .Select(button => button.Flyout)
                     .OfType<MenuFlyout>()
                     .Distinct())
        {
            if (!state.RegisteredMenuFlyouts.Add(menuFlyout))
                continue;

            menuFlyout.Opened += (_, _) =>
            {
                if (!state.IsVisible)
                    return;

                SetMenuKeyTipsVisible(menuFlyout, true);
                if (!state.OpenFlyouts.Contains(menuFlyout))
                    state.OpenFlyouts.Add(menuFlyout);
            };
        }
    }

    private static void SetMenuItemKeyTipsVisible(MenuItem item, bool visible, bool recurse)
    {
        if (MenuKeyTipStates.TryGetValue(item, out var state))
        {
            // Avalonia exposes no stable trailing-content slot on MenuItem for arbitrary multi-character
            // key tips. The Icon presenter is the only public slot that accepts a live Control without
            // replacing Header; capture a pre-existing icon before the first hidden pass so cleanup
            // restores the menu's original geometry/content exactly.
            if (!visible && !ReferenceEquals(item.Icon, state.Badge))
                state.OriginalIcon = item.Icon;
            state.Badge.IsVisible = visible;
            item.Icon = visible ? state.Badge : state.OriginalIcon;
        }

        if (!recurse)
            return;

        foreach (var child in item.Items.OfType<MenuItem>())
            SetMenuItemKeyTipsVisible(child, visible, recurse: true);
    }

    private static void RegisterMenuKeyTip(MenuItem item, string? keyTip)
    {
        SetKeyTip(item, keyTip);
        if (string.IsNullOrWhiteSpace(keyTip))
            return;

        MenuKeyTipStates.Add(item, new MenuKeyTipState
        {
            Badge = CreateKeyTipBadge(keyTip),
            OriginalIcon = item.Icon,
        });
    }

    private static Border CreateKeyTipBadge(string keyTip) => new()
    {
        Tag = KeyTipBadgeTag,
        Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xCE)),
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x76, 0x70, 0x5C)),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(2),
        Padding = new Thickness(3, 0),
        MinWidth = 18,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        IsVisible = false,
        Child = new TextBlock
        {
            Text = RibbonKeyTipText.NormalizeOrEmpty(keyTip),
            FontFamily = RibbonFontFamily,
            FontSize = 10,
            Foreground = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Center,
        },
    };

    public static bool TryActivateTopLevelKeyTip(Control ribbon, string keyTip)
    {
        ArgumentNullException.ThrowIfNull(ribbon);
        if (string.IsNullOrWhiteSpace(keyTip))
            return false;

        var tabControl = FindTabControl(ribbon);
        if (tabControl is null)
            return false;

        var normalized = RibbonKeyTipText.NormalizeOrEmpty(keyTip);
        foreach (var item in tabControl.Items.OfType<TabItem>())
        {
            var badge = FindKeyTipBadge(item.Header as Control);
            if (badge?.Child is not TextBlock label ||
                !string.Equals(label.Text, normalized, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            tabControl.SelectedItem = item;
            ShowCollapsedRibbonForKeyTip(tabControl);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Activates a catalogued ribbon key-tip path against the rendered controls. Menu paths open the
    /// live flyout and submenu before a terminal menu item is invoked, matching the WPF access-key scope.
    /// </summary>
    public static bool TryActivateKeyTip(Control ribbon, string keyTip)
    {
        ArgumentNullException.ThrowIfNull(ribbon);
        if (string.IsNullOrWhiteSpace(keyTip))
            return false;

        var tabControl = FindTabControl(ribbon);
        if (tabControl is null)
            return false;

        var normalized = RibbonKeyTipText.NormalizeOrEmpty(keyTip);
        var tab = tabControl.Items.OfType<TabItem>()
            .Select(item => (Item: item, KeyTip: GetTabKeyTip(item)))
            .Where(candidate => candidate.KeyTip is not null &&
                                normalized.StartsWith(candidate.KeyTip, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(candidate => candidate.KeyTip!.Length)
            .FirstOrDefault();
        if (tab.Item is null || tab.KeyTip is null)
            return false;

        tabControl.SelectedItem = tab.Item;
        var remainder = normalized[tab.KeyTip.Length..];
        if (remainder.Length == 0)
            return true;

        var controls = new List<Control>();
        if (tab.Item.Content is Control content)
            ForEachRibbonDescendant(content, controls.Add);

        // A collapsed group replaces its full content with a flyout button. Its dialog
        // launcher still has an authored key tip and can be invoked directly.
        var collapsedLauncher = controls.OfType<AvaloniaRibbonGroupHost>()
            .FirstOrDefault(host => host.MatchesCollapsedLauncher(remainder));
        if (collapsedLauncher is not null)
            return collapsedLauncher.ActivateCollapsedLauncher();

        var candidateControl = controls
            .Select(control => (Control: control, KeyTip: GetKeyTip(control)))
            .Where(candidate => candidate.KeyTip is not null &&
                                remainder.StartsWith(candidate.KeyTip, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(candidate => candidate.KeyTip!.Length)
            .Select(candidate => (candidate.Control, KeyTip: candidate.KeyTip!))
            .FirstOrDefault();
        if (candidateControl.Control is null || !candidateControl.Control.IsEnabled)
            return false;

        var controlRemainder = remainder[candidateControl.KeyTip.Length..];
        if (candidateControl.Control is ComboBox combo)
        {
            if (controlRemainder.Length != 0)
                return false;

            combo.Focus();
            combo.IsDropDownOpen = true;
            return true;
        }

        if (candidateControl.Control is not Button button)
            return false;

        if (button.Flyout is not { } flyout)
        {
            if (controlRemainder.Length != 0)
                return false;

            // ToggleButton changes IsChecked before Click for pointer/keyboard input. Mirror both
            // parts of that sequence so the state store and host command handler observe the same
            // transition (notably View > Split).
            if (button is ToggleButton toggle)
                toggle.IsChecked = toggle.IsChecked != true;
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            return true;
        }

        if (flyout is not MenuFlyout menuFlyout)
        {
            if (controlRemainder.Length != 0)
                return false;

            OpenKeyTipFlyout(ribbon, flyout, button);
            return true;
        }

        OpenKeyTipFlyout(ribbon, menuFlyout, button);
        if (controlRemainder.Length == 0)
            return true;

        var activated = TryActivateMenuKeyTip(menuFlyout, controlRemainder);
        if (!activated)
            CloseKeyTipFlyouts(ribbon);
        return activated;
    }

    /// <summary>Closes flyouts opened by keyboard key-tip navigation without disturbing pointer flyouts.</summary>
    public static void CloseKeyTipFlyouts(Control ribbon)
    {
        ArgumentNullException.ThrowIfNull(ribbon);
        if (!KeyTipFlyoutStates.TryGetValue(ribbon, out var state))
            return;

        foreach (var flyout in state.OpenFlyouts)
        {
            SetMenuKeyTipsVisible(flyout, false);
            flyout.Hide();
        }
        state.OpenFlyouts.Clear();
    }

    private static void OpenKeyTipFlyout(Control ribbon, FlyoutBase flyout, Control anchor)
    {
        CloseKeyTipFlyouts(ribbon);
        flyout.ShowAt(anchor);
        SetMenuKeyTipsVisible(flyout, true);
        var state = KeyTipFlyoutStates.GetOrCreateValue(ribbon);
        if (!state.OpenFlyouts.Contains(flyout))
            state.OpenFlyouts.Add(flyout);
    }

    private static bool TryActivateMenuKeyTip(MenuFlyout flyout, string input)
    {
        IReadOnlyList<MenuItem> items = flyout.Items.OfType<MenuItem>().ToArray();
        var offset = 0;
        while (offset < input.Length)
        {
            var match = items
                .Select(item => (Item: item, KeyTip: GetKeyTip(item)))
                .Where(candidate => candidate.KeyTip is not null &&
                                    input[offset..].StartsWith(candidate.KeyTip, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(candidate => candidate.KeyTip!.Length)
                .FirstOrDefault();
            if (match.Item is null || match.KeyTip is null || !match.Item.IsEnabled)
                return false;

            offset += match.KeyTip.Length;
            if (match.Item.Items.Count > 0)
            {
                match.Item.IsSubMenuOpen = true;
                SetMenuKeyTipsVisible(match.Item, true);
                items = match.Item.Items.OfType<MenuItem>().ToArray();
                continue;
            }

            if (offset != input.Length)
                return false;

            match.Item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, match.Item));
            return true;
        }

        return true;
    }

    private static string? GetTabKeyTip(TabItem item) =>
        FindKeyTipBadge(item.Header as Control)?.Child is TextBlock label ? label.Text : null;

    private static string? GetKeyTip(Control control) => control.GetValue(KeyTipProperty);

    private static void SetKeyTip(Control control, string? keyTip)
    {
        if (!string.IsNullOrWhiteSpace(keyTip))
            control.SetValue(KeyTipProperty, RibbonKeyTipText.NormalizeOrEmpty(keyTip));
    }

    private static TabControl? FindTabControl(Control control)
    {
        if (control is TabControl tabControl)
            return tabControl;

        switch (control)
        {
            case Panel panel:
                foreach (var child in panel.Children.OfType<Control>())
                    if (FindTabControl(child) is { } match)
                        return match;
                break;
            case ContentControl { Content: Control content }:
                return FindTabControl(content);
            case Decorator { Child: { } child }:
                return FindTabControl(child);
        }

        return null;
    }

    private static Border? FindKeyTipBadge(Control? control)
    {
        if (control is null)
            return null;
        if (control is Border { Tag: string tag } border &&
            string.Equals(tag, KeyTipBadgeTag, StringComparison.Ordinal))
        {
            return border;
        }

        if (control is Panel panel)
        {
            foreach (var child in panel.Children.OfType<Control>())
                if (FindKeyTipBadge(child) is { } match)
                    return match;
        }
        else if (control is ContentControl { Content: Control content })
        {
            return FindKeyTipBadge(content);
        }
        else if (control is Decorator { Child: { } child })
        {
            return FindKeyTipBadge(child);
        }

        return null;
    }

    /// <summary>
    /// Reconciles the tab strip with the source's current context: the resolver yields the exact ordered
    /// set of tabs that should be visible; we diff by tab id (the <see cref="TabItem.Tag"/>), inserting
    /// missing tabs at their resolved position and removing stale ones, preserving the user's selection.
    /// </summary>
    private static void SyncContextualTabs(
        TabControl tabControl,
        RibbonDefinition definition,
        IRibbonCommandRegistry? registry,
        IRibbonContextSource contextSource,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        IRibbonStateStore? stateStore,
        AvaloniaRibbonRendererOptions options)
    {
        var desired = ResolveTabStripTabs(definition, contextSource.Current);
        var selectedId = (tabControl.SelectedItem as TabItem)?.Tag as string;

        // Remove tabs no longer desired.
        var desiredIds = new HashSet<string>(desired.Select(t => t.Id), StringComparer.Ordinal);
        for (var i = tabControl.Items.Count - 1; i >= 0; i--)
        {
            if (tabControl.Items[i] is TabItem item &&
                item.Tag is string id &&
                !string.Equals(id, FileRibbonTabId, StringComparison.Ordinal) &&
                !desiredIds.Contains(id))
                tabControl.Items.RemoveAt(i);
        }

        // Insert missing tabs at their resolved (declaration-order) position.
        // We compute each insertion index against the LIVE TabControl by finding the desired
        // tab's closest predecessor (in the desired list) that is already present, then inserting
        // immediately after it.  This avoids the off-by-N shift that results from using the
        // desired-list ordinal (i+1) after earlier insertions have already moved indices forward.
        for (var i = 0; i < desired.Count; i++)
        {
            var tab = desired[i];
            var existingIndex = IndexOfTab(tabControl, tab.Id);
            if (existingIndex >= 0)
            {
                // Context sources also raise when the selected object changes inside an already-active
                // context. Rebuild contextual content so every control and flyout item re-queries its
                // stateful command while preserving the visible tab set and selected tab id.
                if (tab.Context is not null)
                {
                    tabControl.Items.RemoveAt(existingIndex);
                    tabControl.Items.Insert(
                        existingIndex,
                        BuildTabItem(tab, registry, afterExecute, palette, stateStore, options));
                }
                continue;
            }

            // Find the closest predecessor in the desired list that already lives in the control.
            var insertAfter = 0; // default: insert after the File tab (index 0)
            for (var p = i - 1; p >= 0; p--)
            {
                var predecessorIndex = IndexOfTab(tabControl, desired[p].Id);
                if (predecessorIndex >= 0)
                {
                    insertAfter = predecessorIndex;
                    break;
                }
            }

            tabControl.Items.Insert(
                Math.Min(insertAfter + 1, tabControl.Items.Count),
                BuildTabItem(tab, registry, afterExecute, palette, stateStore, options));
        }

        // Preserve selection if still visible; otherwise select the first tab.
        var restoreIndex = selectedId is null ? -1 : IndexOfTab(tabControl, selectedId);
        if (restoreIndex >= 0)
            tabControl.SelectedIndex = restoreIndex;
        else if (tabControl.Items.Count > 0)
            tabControl.SelectedIndex = tabControl.Items.Count > 1 ? 1 : 0;

        UpdateTabHeaderSelectionStates(tabControl);
    }

    private static void UpdateTabHeaderSelectionStates(TabControl tabControl)
    {
        foreach (var item in tabControl.Items.OfType<TabItem>())
            SetTabHeaderSelected(item.Header as Control, ReferenceEquals(item, tabControl.SelectedItem));
    }

    private static void SetTabHeaderSelected(Control? header, bool isSelected)
    {
        if (header is null)
            return;

        foreach (var border in EnumerateHeaderBorders(header))
        {
            if (border.Tag is string tag && string.Equals(tag, SelectedTabUnderlineTag, StringComparison.Ordinal))
                border.IsVisible = isSelected;
        }
    }

    private static IEnumerable<Border> EnumerateHeaderBorders(Control control)
    {
        if (control is Border border)
            yield return border;
        if (control is Panel panel)
        {
            foreach (var child in panel.Children.OfType<Control>())
            foreach (var match in EnumerateHeaderBorders(child))
                yield return match;
        }
    }

    private static int IndexOfTab(TabControl tabControl, string tabId)
    {
        for (var i = 0; i < tabControl.Items.Count; i++)
            if (tabControl.Items[i] is TabItem item && item.Tag is string id && string.Equals(id, tabId, StringComparison.Ordinal))
                return i;
        return -1;
    }

    /// <summary>
    /// Drops the definition's own File tab from the strip.
    /// </summary>
    /// <remarks>
    /// The renderer always prepends its own File tab (<see cref="BuildFileTabItem"/>), which is the
    /// one wired to open the backstage. Definitions also declare a File tab -- the WPF host renders
    /// that one -- so leaving it in produced two tabs tagged "FileTab": a working File tab followed
    /// by an empty duplicate, and the initial selection landed on the duplicate rather than Home.
    /// </remarks>
    private static IEnumerable<RibbonTab> WithoutDefinitionFileTab(IEnumerable<RibbonTab> tabs) =>
        tabs.Where(tab => !string.Equals(tab.Id, FileRibbonTabId, StringComparison.Ordinal));

    private static IReadOnlyList<RibbonTab> ResolveTabStripTabs(RibbonDefinition definition, RibbonContextState state)
    {
        var resolved = WithoutDefinitionFileTab(RibbonContextResolver.Resolve(definition, state)).ToArray();
        if (!resolved.Any(tab => tab.IsContextual))
            return resolved;

        var ordered = new List<RibbonTab>(resolved.Length);
        var contextual = resolved.Where(tab => tab.IsContextual)
            .OrderBy(tab => tab.Context?.DisplayOrder ?? int.MaxValue)
            .ToArray();

        foreach (var tab in resolved)
        {
            if (tab.IsContextual)
                continue;

            if (string.Equals(tab.Id, "HelpTab", StringComparison.Ordinal))
                ordered.AddRange(contextual);

            ordered.Add(tab);
        }

        if (!ordered.Any(tab => tab.IsContextual))
            ordered.AddRange(contextual);

        return ordered;
    }

    /// <summary>
    /// Applies the ribbon theme styles to the tab control, replicating the WPF look:
    /// <list type="bullet">
    /// <item>Tabs are flat (transparent, neutral foreground); the selected tab gets a white body and an
    /// accent underline — NOT green text/semibold (matches the WPF TabItem template).</item>
    /// <item>Ribbon buttons/toggles are flat: transparent idle, a light hover tint + subtle border on
    /// pointer-over, and a subtle accent-tinted fill when a toggle is checked (matches RibbonBtn /
    /// RibbonIconButton / RibbonToggleBtn).</item>
    /// </list>
    /// </summary>
    internal static void ApplyRibbonTheme(TabControl tabControl, AvaloniaRibbonPalette? palette = null)
    {
        ArgumentNullException.ThrowIfNull(tabControl);
        palette ??= ResolvePalette();

        // ── Tab headers (gray strip, near-black labels; selected = white body + accent underline;
        // hover = soft accent tint). Matches the WPF TabItem ControlTemplate (MainWindowResources.xaml:
        // transparent template Border with BorderThickness 0,0,0,3; IsSelected -> accent border + white
        // body; IsMouseOver -> FreeXAccentSoftBrush). Foreground is the near-black FreeXTextBrush. ──
        var tabBase = new Style(x => x.OfType<TabItem>())
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, palette.TabStripBrush),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.FontSizeProperty, RibbonTabChromeMetrics.FontSize),
                new Setter(TemplatedControl.FontFamilyProperty, RibbonFontFamily),
                new Setter(TemplatedControl.TemplateProperty, RibbonTabItemTemplate),
                new Setter(TemplatedControl.ForegroundProperty, palette.TabTextBrush),
                // Avalonia Fluent default tab height is ~48px vs WPF's compact header row; constrain it.
                new Setter(Layoutable.MinHeightProperty, 0d),
                new Setter(Layoutable.HeightProperty, RibbonTabChromeMetrics.HeaderHeight),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(0)),
                new Setter(Layoutable.MarginProperty, new Thickness(0)),
                new Setter(InputElement.CursorProperty, new Cursor(StandardCursorType.Hand)),
            },
        };

        if (MacOsChromeParity)
        {
            // The application-level compact dialog styles cap every TabItem at the 24px dialog tab
            // height (MaxHeight). Without a nearer MaxHeight the ribbon tab is clamped to 24px while
            // its header is 28px, which clips the accent underline to a hairline and pushes the
            // labels off-centre. Pin the ribbon's own maximum to the shared header height.
            tabBase.Setters.Add(new Setter(Layoutable.MaxHeightProperty, RibbonTabChromeMetrics.HeaderHeight));
        }

        var tabHover = new Style(x => x.OfType<TabItem>().Class(":pointerover"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, palette.TabHoverBrush),
                new Setter(TemplatedControl.ForegroundProperty, palette.TabTextBrush),
            },
        };

        var tabSelected = new Style(x => x.OfType<TabItem>().Class(":selected"))
        {
            Setters =
            {
                // WPF selected tab: white body + near-black label. The underline is drawn inside
                // BuildTabHeader so Avalonia Fluent cannot stack a second selected line under it.
                new Setter(TemplatedControl.BackgroundProperty, palette.SurfaceBrush),
                new Setter(TemplatedControl.ForegroundProperty, palette.TabTextBrush),
                new Setter(TemplatedControl.BorderBrushProperty, palette.AccentBrush),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
            },
        };

        var tabTemplateBorder = new Style(x => x.OfType<TabItem>().Class(":selected").Template().OfType<Border>())
        {
            Setters =
            {
                new Setter(Border.BorderBrushProperty, Brushes.Transparent),
                new Setter(Border.BorderThicknessProperty, new Thickness(0)),
            },
        };

        // Selected + hovered keeps the white body (don't let the hover tint repaint a selected tab).
        var tabSelectedHover = new Style(x => x.OfType<TabItem>().Class(":selected").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, palette.SurfaceBrush),
                new Setter(TemplatedControl.ForegroundProperty, palette.TabTextBrush),
            },
        };

        // Avalonia Fluent theme may override the TabItem Foreground via internal pseudo-class triggers;
        // targeting the rendered TextBlock directly wins over any theme-level override.
        var tabTextForeground = new Style(x => x.OfType<TabItem>().Descendant().OfType<TextBlock>())
        {
            Setters =
            {
                new Setter(TextBlock.ForegroundProperty, palette.TabTextBrush),
                new Setter(TextBlock.FontFamilyProperty, RibbonFontFamily),
            },
        };

        // ── Buttons: flat, transparent idle; light hover tint + subtle border on pointer-over. ──
        var buttonBase = new Style(x => x.OfType<Button>())
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.FontFamilyProperty, RibbonFontFamily),
                new Setter(TemplatedControl.TemplateProperty, RibbonButtonTemplate),
            },
        };
        var buttonHover = new Style(x => x.OfType<Button>().Class(":pointerover"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, palette.HoverBrush),
                new Setter(TemplatedControl.BorderBrushProperty, palette.HoverBorderBrush),
            },
        };

        // ── Toggle buttons: flat idle; hover tint; subtle accent fill when checked. ──
        var toggleBase = new Style(x => x.OfType<ToggleButton>())
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.FontFamilyProperty, RibbonFontFamily),
            },
        };
        var toggleHover = new Style(x => x.OfType<ToggleButton>().Class(":pointerover"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, palette.HoverBrush),
                new Setter(TemplatedControl.BorderBrushProperty, palette.HoverBorderBrush),
            },
        };
        var toggleChecked = new Style(x => x.OfType<ToggleButton>().Class(":checked"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, palette.CheckedBrush),
                new Setter(TemplatedControl.BorderBrushProperty, palette.AccentBrush),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
            },
        };
        var toggleCheckedHover = new Style(x => x.OfType<ToggleButton>().Class(":checked").Class(":pointerover"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, palette.CheckedBrush),
                new Setter(TemplatedControl.BorderBrushProperty, palette.AccentBrush),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
            },
        };
        var toggleCheckedTemplateBorder = new Style(x => x.OfType<ToggleButton>().Class(":checked").Template().OfType<Border>())
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, palette.CheckedBrush),
                new Setter(Border.BorderBrushProperty, palette.AccentBrush),
                new Setter(Border.BorderThicknessProperty, new Thickness(1)),
            },
        };

        // ComboBox: Avalonia Fluent default height ~34px vs WPF ~26px — constrain to match.
        var comboBase = new Style(x => x.OfType<ComboBox>())
        {
            Setters =
            {
                new Setter(Layoutable.MinHeightProperty, RibbonVisualMetrics.SmallRowHeight),
                new Setter(Layoutable.HeightProperty, RibbonVisualMetrics.SmallRowHeight),
                new Setter(Layoutable.MaxHeightProperty, RibbonVisualMetrics.SmallRowHeight),
                new Setter(TemplatedControl.BorderBrushProperty, palette.DividerBrush),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.FontSizeProperty, 12d),
                new Setter(TemplatedControl.FontFamilyProperty, RibbonFontFamily),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(6, 0, 18, 0)),
            },
        };

        var checkBase = new Style(x => x.OfType<CheckBox>())
        {
            Setters =
            {
                new Setter(Layoutable.MinHeightProperty, RibbonCheckBoxHeight),
                new Setter(Layoutable.HeightProperty, RibbonCheckBoxHeight),
                new Setter(Layoutable.MaxHeightProperty, RibbonCheckBoxHeight),
                new Setter(TemplatedControl.FontSizeProperty, 12d),
                new Setter(TemplatedControl.FontFamilyProperty, RibbonFontFamily),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(0)),
                new Setter(TemplatedControl.TemplateProperty, palette.CheckBoxTemplate),
            },
        };

        var disabledButtons = new Style(x => x.OfType<Button>().Class(":disabled"))
        {
            Setters =
            {
                new Setter(Visual.OpacityProperty, 0.45d),
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
            },
        };
        var disabledToggles = new Style(x => x.OfType<ToggleButton>().Class(":disabled"))
        {
            Setters =
            {
                new Setter(Visual.OpacityProperty, 0.45d),
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
            },
        };
        var disabledButtonTemplateBorder = new Style(x => x.OfType<Button>().Class(":disabled").Template().OfType<Border>())
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, Brushes.Transparent),
                new Setter(Border.BorderBrushProperty, Brushes.Transparent),
            },
        };
        var disabledToggleTemplateBorder = new Style(x => x.OfType<ToggleButton>().Class(":disabled").Template().OfType<Border>())
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, Brushes.Transparent),
                new Setter(Border.BorderBrushProperty, Brushes.Transparent),
            },
        };
        var disabledChecks = new Style(x => x.OfType<CheckBox>().Class(":disabled"))
        {
            Setters = { new Setter(Visual.OpacityProperty, 0.45d) },
        };
        var disabledCombos = new Style(x => x.OfType<ComboBox>().Class(":disabled"))
        {
            Setters = { new Setter(Visual.OpacityProperty, 0.55d) },
        };

        tabControl.Styles.Add(tabBase);
        tabControl.Styles.Add(tabHover);
        tabControl.Styles.Add(tabSelected);
        tabControl.Styles.Add(tabSelectedHover);
        tabControl.Styles.Add(tabTemplateBorder);
        tabControl.Styles.Add(tabTextForeground);
        tabControl.Styles.Add(buttonBase);
        tabControl.Styles.Add(buttonHover);
        tabControl.Styles.Add(toggleBase);
        tabControl.Styles.Add(toggleHover);
        tabControl.Styles.Add(toggleChecked);
        tabControl.Styles.Add(toggleCheckedHover);
        tabControl.Styles.Add(toggleCheckedTemplateBorder);
        tabControl.Styles.Add(comboBase);
        tabControl.Styles.Add(checkBase);
        tabControl.Styles.Add(disabledButtons);
        tabControl.Styles.Add(disabledToggles);
        tabControl.Styles.Add(disabledButtonTemplateBorder);
        tabControl.Styles.Add(disabledToggleTemplateBorder);
        tabControl.Styles.Add(disabledChecks);
        tabControl.Styles.Add(disabledCombos);

        var popupBorder = new Style(x => x.OfType<MenuFlyoutPresenter>().Class(PopupChromeClass).Template().OfType<Border>())
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, palette.SurfaceBrush),
                new Setter(Border.BorderBrushProperty, palette.DividerBrush),
                new Setter(Border.BorderThicknessProperty, new Thickness(RibbonVisualMetrics.PopupChrome.BorderThickness)),
                new Setter(Border.CornerRadiusProperty, new CornerRadius(RibbonVisualMetrics.PopupChrome.CornerRadius)),
                new Setter(Border.BoxShadowProperty, new BoxShadows(new BoxShadow
                {
                    OffsetX = 0,
                    OffsetY = RibbonVisualMetrics.PopupChrome.ShadowDepth,
                    Blur = RibbonVisualMetrics.PopupChrome.ShadowBlurRadius,
                    Color = Color.FromArgb((byte)(RibbonVisualMetrics.PopupChrome.ShadowOpacity * 255), 0, 0, 0),
                })),
            },
        };
        tabControl.Styles.Add(popupBorder);
    }

    private static Control BuildGroup(
        RibbonGroup group,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        RibbonAdaptiveGroupState state = RibbonAdaptiveGroupState.Full,
        IRibbonStateStore? stateStore = null)
    {
        var grid = new Grid
        {
            Tag = group.Id,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Star),
                new RowDefinition(new GridLength(RibbonVisualMetrics.GroupLabelHeight)),
            },
        };

        var content = BuildGroupContent(group, registry, afterExecute, palette, state, stateStore);
        Grid.SetRow(content, 0);
        grid.Children.Add(content);

        // WPF RibbonGroupLabelBorder: a 1px top rule in FreeXBorderBrush over the centered muted label.
        var labelBorder = new Border
        {
            BorderBrush = palette.DividerBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            MinHeight = RibbonVisualMetrics.GroupLabelHeight,
        };
        var labelPanel = new Grid();
        labelPanel.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        if (group.Launcher is not null)
            labelPanel.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

        labelPanel.Children.Add(new TextBlock
        {
            Text = group.Header,
            FontSize = 12,
            FontFamily = RibbonFontFamily,
            Foreground = palette.GroupLabelBrush,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        });

        if (group.Launcher is { } launcher)
        {
            var launcherControl = new RibbonButton(launcher.CommandId, launcher.TooltipTitle)
            {
                KeyTip = launcher.KeyTip,
                TooltipTitle = launcher.TooltipTitle,
                TooltipDescription = launcher.TooltipDescription,
            };
            var launcherButton = new Button
            {
                Tag = launcher.CommandId.Value,
                Content = new TextBlock
                {
                    Text = "↗",
                    FontSize = 11,
                    Foreground = palette.GroupLabelBrush,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(2, 0),
                MinWidth = 18,
                Height = RibbonVisualMetrics.GroupLabelHeight,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(launcherButton, BuildRibbonTooltipContent(launcher.TooltipTitle, launcher.TooltipDescription, RibbonKeyTipText.NormalizeOrEmpty(launcher.KeyTip)));
            ToolTip.SetShowDelay(launcherButton, 500);
            ApplyRibbonAutomationMetadata(launcherButton, launcher.TooltipTitle, launcher.TooltipDescription);
            SetKeyTip(launcherButton, launcher.KeyTip);
            WireControl(launcherButton, launcherControl, registry, afterExecute, palette, attachMenu: false);
            Grid.SetColumn(launcherButton, 1);
            labelPanel.Children.Add(launcherButton);
        }

        labelBorder.Child = labelPanel;
        Grid.SetRow(labelBorder, 1);
        grid.Children.Add(labelBorder);

        return grid;
    }

    private static Control BuildGroupContent(
        RibbonGroup group,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        RibbonAdaptiveGroupState state,
        IRibbonStateStore? stateStore)
    {
        var lane = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(2, 2, 2, 0),
        };

        var controls = RibbonGroupArrangementPlanner.ControlsFor(group, state)
            .Select(control => AdaptControlForGroupState(group, control, state))
            .ToList();
        var index = 0;

        // Leading large "hero" buttons each occupy their own full-height column (mirrors WPF).
        while (index < controls.Count && controls[index].PreferredLayout == RibbonCommandLayoutKind.Large)
        {
            var large = BuildLargeControl(controls[index], registry, afterExecute, palette, stateStore);
            if (controls[index] is not RibbonSplitButton)
                SetKeyTip(large, controls[index].KeyTip);
            lane.Children.Add(large);
            index++;
        }

        var rest = controls.Skip(index).ToList();
        if (rest.Count == 0)
            return lane;

        if (rest.Any(c => c is RibbonRowBreak))
            lane.Children.Add(BuildExplicitRows(rest, registry, afterExecute, palette, stateStore));
        else
            BuildAutoColumns(rest, lane, registry, afterExecute, palette,
                group.Sizing.MaximumRowsPerColumn ?? MaxRowsPerColumn, stateStore);

        return lane;
    }

    // Preserve the command model/keytips while applying the same compact command forms as the WPF
    // renderer. Hosts opt in to these presentations at the renderer boundary.
    private static RibbonControl AdaptControlForGroupState(
        RibbonGroup group,
        RibbonControl control,
        RibbonAdaptiveGroupState state)
    {
        if (control is RibbonSeparator or RibbonRowBreak or RibbonComboBox or RibbonCheckBox)
            return control;

        if (group.Sizing.KeepLargeControlsWhenCompact &&
            control.PreferredLayout == RibbonCommandLayoutKind.Large &&
            (state == RibbonAdaptiveGroupState.IconOnly ||
             state == RibbonAdaptiveGroupState.SmallWithLabels && group.Sizing.CompactControlsAsIcons))
        {
            return control;
        }

        return state switch
        {
            RibbonAdaptiveGroupState.SmallWithLabels when group.Sizing.CompactControlsAsIcons => control with
            {
                PreferredLayout = RibbonCommandLayoutKind.Small,
            },
            RibbonAdaptiveGroupState.SmallWithLabels => control with
            {
                PreferredLayout = control.PreferredLayout switch
                {
                    RibbonCommandLayoutKind.Large => RibbonCommandLayoutKind.Medium,
                    _ => control.PreferredLayout,
                },
            },
            RibbonAdaptiveGroupState.IconOnly => control with
            {
                PreferredLayout = RibbonCommandLayoutKind.Small,
            },
            _ => control,
        };
    }

    // Groups that declare RowBreaks lay out as stacked horizontal rows (e.g. Font: combos row, then B/I/U row).
    private static Control BuildExplicitRows(
        IReadOnlyList<RibbonControl> controls,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        IRibbonStateStore? stateStore)
    {
        var rows = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Top };
        var rowCount = controls.Count(c => c is RibbonRowBreak) + 1;
        var current = NewRow(isFirst: true, rowCount);

        foreach (var control in controls)
        {
            if (control is RibbonRowBreak)
            {
                rows.Children.Add(current);
                current = NewRow(isFirst: false, rowCount);
                continue;
            }

            current.Children.Add(BuildInlineControl(control, registry, afterExecute, palette, stateStore));
        }

        rows.Children.Add(current);
        return rows;
    }

    private static StackPanel NewRow(bool isFirst) => new()
    {
        Orientation = Orientation.Horizontal,
        Margin = new Thickness(0, isFirst ? 0 : 2, 0, 0),
    };

    // Windows distributes a group's rows over the full content height (28px pitch for two rows, 25px
    // for three) instead of packing them against the top at a 24px pitch. Both forms stay inside the
    // 76px hero-button height, so the ribbon height does not change.
    private static StackPanel NewRow(bool isFirst, int rowCount)
    {
        var row = NewRow(isFirst);
        if (!MacOsChromeParity)
            return row;

        var (firstTop, gap) = rowCount switch
        {
            2 => (3d, 6d),
            3 => (1d, 3d),
            _ => (0d, 2d),
        };
        row.Margin = new Thickness(0, isFirst ? firstTop : gap, 0, 0);
        return row;
    }

    // Groups without explicit rows pack medium/small/combo controls into columns. Individual groups
    // may opt into a denser two-row Office layout without changing the default ribbon vocabulary.
    private static void BuildAutoColumns(
        IReadOnlyList<RibbonControl> controls,
        StackPanel lane,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        int maximumRowsPerColumn,
        IRibbonStateStore? stateStore)
    {
        maximumRowsPerColumn = Math.Max(1, maximumRowsPerColumn);
        StackPanel? column = null;
        var columnIsCombo = false;

        void Flush()
        {
            if (column is not null)
            {
                lane.Children.Add(column);
                column = null;
            }
        }

        foreach (var control in controls)
        {
            switch (control)
            {
                case RibbonSeparator:
                    Flush();
                    lane.Children.Add(BuildInlineDivider(palette));
                    break;
                case { PreferredLayout: RibbonCommandLayoutKind.Large }:
                    Flush();
                    var large = BuildLargeControl(control, registry, afterExecute, palette, stateStore);
                    if (control is not RibbonSplitButton)
                        SetKeyTip(large, control.KeyTip);
                    lane.Children.Add(large);
                    break;
                default:
                    // Keep comboboxes and buttons in separate columns so a group reads like WPF's.
                    var isCombo = control is RibbonComboBox;
                    if (column is not null && columnIsCombo != isCombo)
                        Flush();
                    column ??= NewColumn(maximumRowsPerColumn);
                    columnIsCombo = isCombo;
                    column.Children.Add(BuildInlineControl(control, registry, afterExecute, palette, stateStore));
                    if (column.Children.Count >= maximumRowsPerColumn)
                        Flush();
                    break;
            }
        }

        Flush();
    }

    private static StackPanel NewColumn() => new()
    {
        Orientation = Orientation.Vertical,
        VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(1, 1, 1, 0),
    };

    // Same Windows row pitch as NewRow(isFirst, rowCount) for auto-packed columns.
    private static StackPanel NewColumn(int maximumRowsPerColumn)
    {
        var column = NewColumn();
        if (!MacOsChromeParity)
            return column;

        switch (maximumRowsPerColumn)
        {
            case 2:
                column.Margin = new Thickness(1, 3, 1, 0);
                column.Spacing = 6;
                break;
            case 3:
                column.Spacing = 3;
                break;
        }

        return column;
    }

    // Dispatches a single non-large control to its WPF-matching form: combo, checkbox, icon-only (Small),
    // or icon+label (Medium / default).
    private static Control BuildInlineControl(
        RibbonControl control,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        IRibbonStateStore? stateStore)
    {
        var element = BuildInlineControlCore(control, registry, afterExecute, palette, stateStore);
        ApplyRibbonTooltip(element, control);
        return element;
    }

    private static Control BuildInlineControlCore(
        RibbonControl control,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        IRibbonStateStore? stateStore)
    {
        var element = control switch
        {
            RibbonSeparator => BuildInlineDivider(palette),
            RibbonComboBox combo => BuildComboControl(combo, registry, afterExecute, palette),
            RibbonCheckBox check => BuildCheckControl(check, registry, afterExecute, palette),
            { PreferredLayout: RibbonCommandLayoutKind.Large } => BuildLargeControl(control, registry, afterExecute, palette, stateStore),
            { PreferredLayout: RibbonCommandLayoutKind.Small } => BuildIconControl(control, registry, afterExecute, palette, stateStore),
            _ => BuildMediumControl(control, registry, afterExecute, palette, stateStore),
        };
        if (control is not RibbonSplitButton)
            SetKeyTip(element, control.KeyTip);
        return element;
    }

    // WPF BuildCheckControl: a real CheckBox carrying the label.
    private static Control BuildCheckControl(RibbonCheckBox check, IRibbonCommandRegistry? registry, Action? afterExecute, AvaloniaRibbonPalette palette)
    {
        var box = new CheckBox
        {
            Content = check.Label,
            FontSize = 12,
            FontFamily = RibbonFontFamily,
            Height = RibbonCheckBoxHeight,
            MinHeight = RibbonCheckBoxHeight,
            MaxHeight = RibbonCheckBoxHeight,
            Template = palette.CheckBoxTemplate,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 1, 2, 1),
            Tag = check.CommandId.Value,
        };
        ApplyStateAndEnablement(box, check.CommandId, registry, palette);
        var executionState = CheckBoxExecutionStates.GetOrCreateValue(box);
        box.IsCheckedChanged += (_, _) =>
        {
            if (!executionState.IsSynchronizing)
            {
                executionState.StateStore?.SetChecked(check.CommandId, box.IsChecked == true);
                Execute(check.CommandId, registry, afterExecute);
            }
        };
        return box;
    }

    // WPF BuildLargeControl: a hero button — big icon (~32px) above a centered (wrapping) caption. For a
    // split/dropdown control, WPF folds a centered chevron into a band BELOW the label (a distinct dropdown
    // affordance) rather than running "▾" into the caption text.
    private static Control BuildLargeControl(RibbonControl control, IRibbonCommandRegistry? registry, Action? afterExecute, AvaloniaRibbonPalette palette, IRibbonStateStore? stateStore = null)
    {
        var element = BuildLargeControlCore(control, registry, afterExecute, palette, stateStore);
        ApplyRibbonTooltip(element, control);
        return element;
    }

    // WPF RibbonTooltip: every ribbon control carries an Office-style tooltip (bold title, grey
    // description, key tip). The title defaults to the label like RibbonWpfRenderer.WireMetadata.
    // A split control is a Grid of buttons, so each interactive part receives the tip.
    private static void ApplyRibbonTooltip(Control element, RibbonControl control)
    {
        var title = !string.IsNullOrEmpty(control.TooltipTitle) ? control.TooltipTitle : control.Label;
        var description = control.TooltipDescription;
        var keyTip = RibbonKeyTipText.NormalizeOrEmpty(control.KeyTip);
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(description))
            return;

        void Walk(Control target)
        {
            if (target is Button or ToggleButton or ComboBox)
            {
                ApplyRibbonAutomationMetadata(target, title, description);
                if (ToolTip.GetTip(target) is null)
                {
                    ToolTip.SetTip(target, BuildRibbonTooltipContent(title, description, keyTip));
                    ToolTip.SetShowDelay(target, 500);
                }

                return;
            }

            foreach (var child in target.GetLogicalChildren())
            {
                if (child is Control childControl)
                    Walk(childControl);
            }
        }

        Walk(element);
    }

    // Complex icon/caption visuals do not give Avalonia's content peers a usable name: their
    // fallback is Content.ToString(), such as "Avalonia.Controls.StackPanel". Match the WPF
    // tooltip seam by assigning the command's localized title without replacing authored metadata.
    private static void ApplyRibbonAutomationMetadata(Control target, string? title, string? description = null)
    {
        if (!string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(AutomationProperties.GetName(target)))
            AutomationProperties.SetName(target, title);
        if (!string.IsNullOrWhiteSpace(description) && string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(target)))
            AutomationProperties.SetHelpText(target, description);
    }

    /// <summary>
    /// Builds the Office-style tooltip (bold title with the key tip, grey description) the ribbon uses, so host
    /// chrome such as a quick access toolbar can show identical content. Shortcut hints are shown as Cmd on macOS.
    /// </summary>
    public static Control CreateRibbonTooltipContent(string? title, string? description, string? keyTip) =>
        BuildRibbonTooltipContent(title, description, RibbonKeyTipText.NormalizeOrEmpty(keyTip));

    internal static Control BuildRibbonTooltipContent(string? title, string? description, string? keyTip)
    {
        var panel = new StackPanel { MaxWidth = 270 };
        // Authored text carries Windows shortcut hints ("Ctrl+X"); show Cmd on macOS only.
        title = RibbonShortcutText.ForPlatform(title, MacOsChromeParity);
        description = RibbonShortcutText.ForPlatform(description, MacOsChromeParity);
        if (!string.IsNullOrEmpty(title))
        {
            panel.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(keyTip) ? title : $"{title} ({keyTip})",
                FontWeight = FontWeight.Bold,
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, string.IsNullOrEmpty(description) ? 0 : 3),
            });
        }

        if (!string.IsNullOrEmpty(description))
        {
            panel.Children.Add(new TextBlock
            {
                Text = description,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Foreground = Brushes.DimGray,
            });
        }

        return panel;
    }

    private static Control BuildLargeControlCore(RibbonControl control, IRibbonCommandRegistry? registry, Action? afterExecute, AvaloniaRibbonPalette palette, IRibbonStateStore? stateStore = null)
    {
        if (control is RibbonSplitButton splitButton)
            return BuildLargeSplitControl(splitButton, registry, afterExecute, palette, stateStore);

        // Center the icon+label cluster vertically in the hero button so large icons sit in the middle
        // of the row like Windows, instead of pinned to the top (StackPanel defaults to top alignment).
        var stack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        stack.Children.Add(NewIcon(control, RibbonVisualMetrics.LargeIconSize, HorizontalAlignment.Center));

        // The hero button is Width 70 / Padding 3 (≈64 content). WPF's caption wraps on WORD boundaries
        // (so "Conditional Formatting" lays out as "Conditional" / "Formatting"); Avalonia's plain Wrap
        // would break the long word mid-character ("Conditiona\nl"). WrapWithOverflow wraps at word
        // boundaries and never splits a word, and a MaxWidth matching the button content keeps the two
        // words on their own lines exactly like WPF.
        var caption = NewLargeCaption(control.Label);
        stack.Children.Add(caption);

        // Large dropdown affordance: a centered chevron on its own line under the label. True split
        // buttons are handled by BuildLargeSplitControl so their primary and menu actions remain distinct.
        if (HasMenu(control))
        {
            stack.Children.Add(Chevron(new Thickness(0, 1, 0, 0), palette));
        }

        // WPF RibbonLargeButton: compact hero column, Padding 3,2.
        var button = NewButtonLike(control, palette);
        button.Width = LargeButtonWidth(caption);
        button.Height = 76;
        button.Padding = new Thickness(4, 2);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        ((ContentControl)button).Content = stack;
        WireControl(button, control, registry, afterExecute, palette, stateStore: stateStore);
        return button;
    }

    // WPF EnsureNaturalLabelWidth: a caption never crops. WrapWithOverflow keeps words whole but the
    // 74px cap would clip a single word wider than the hero button ("Recommended"), so measure the
    // longest word and widen the caption and button to fit it. Normal captions keep the 80px tile.
    private const double LargeButtonBaseWidth = 80;
    private const double LargeCaptionBaseMaxWidth = 74;

    private static TextBlock NewLargeCaption(string label)
    {
        var caption = new TextBlock
        {
            Text = label,
            FontSize = 12,
            FontFamily = RibbonFontFamily,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.WrapWithOverflow,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 0),
            MaxWidth = LargeCaptionBaseMaxWidth,
        };

        var longestWord = 0d;
        foreach (var word in (label ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var probe = new TextBlock { Text = word, FontSize = 12, FontFamily = RibbonFontFamily };
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            longestWord = Math.Max(longestWord, probe.DesiredSize.Width);
        }

        if (longestWord > LargeCaptionBaseMaxWidth)
        {
            caption.MaxWidth = Math.Ceiling(longestWord);
            caption.MinWidth = Math.Ceiling(longestWord);
        }

        return caption;
    }

    private static double LargeButtonWidth(TextBlock caption) =>
        caption.MaxWidth > LargeCaptionBaseMaxWidth
            ? Math.Max(LargeButtonBaseWidth, caption.MaxWidth + 8)
            : LargeButtonBaseWidth;

    private static Control BuildLargeSplitControl(
        RibbonSplitButton control,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        IRibbonStateStore? stateStore = null)
    {
        var splitCaption = NewLargeCaption(control.Label);
        var largeWidth = LargeButtonWidth(splitCaption);
        var primaryContent = new StackPanel
        {
            Orientation = Orientation.Vertical,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                NewIcon(control, RibbonVisualMetrics.LargeIconSize, HorizontalAlignment.Center),
                splitCaption,
            },
        };
        var primary = new Button
        {
            Content = primaryContent,
            Tag = control.CommandId.Value,
            Padding = new Thickness(4, 2, 4, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        primary.Click += (_, _) => Execute(control.CommandId, registry, afterExecute);

        // Use a plain Button with an attached flyout. DropDownButton supplies its own built-in
        // arrow in addition to Content, which doubled the shared chevron on Linux.
        var dropdown = new Button
        {
            Content = Chevron(new Thickness(0), palette),
            Tag = $"{control.CommandId.Value}.Dropdown",
            Width = largeWidth,
            MinWidth = largeWidth,
            Height = 20,
            MinHeight = 20,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        var dropdownFlyout = control.Menu.BuildFlyout(registry, afterExecute, stateStore);
        ConfigureMenuFlyout(dropdownFlyout, dropdown, palette, RibbonPopupInteractionContract.CollapsedGroup);
        dropdown.Flyout = dropdownFlyout;
        SetKeyTip(dropdown, control.KeyTip);

        ApplyStateAndEnablement(primary, control.CommandId, registry, palette);
        ApplyControlEnablement(dropdown, control, registry, palette);

        var split = new Grid
        {
            Width = largeWidth,
            Height = 76,
            RowDefinitions = new RowDefinitions("*,20"),
        };
        Grid.SetRow(primary, 0);
        Grid.SetRow(dropdown, 1);
        split.Children.Add(primary);
        split.Children.Add(dropdown);
        return split;
    }

    // WPF BuildMediumControl: small icon (16px) + label in a horizontal row.
    private static Control BuildMediumControl(RibbonControl control, IRibbonCommandRegistry? registry, Action? afterExecute, AvaloniaRibbonPalette palette, IRibbonStateStore? stateStore = null)
    {
        if (control is RibbonSplitButton splitButton)
            return BuildMediumSplitControl(splitButton, registry, afterExecute, palette, stateStore);

        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(NewIcon(control, RibbonVisualMetrics.MediumIconSize, HorizontalAlignment.Center));
        content.Children.Add(new TextBlock
        {
            Text = control.Label,
            FontSize = 12,
            FontFamily = RibbonFontFamily,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 2, 0),
        });
        if (HasMenu(control))
            content.Children.Add(Chevron(palette));

        // WPF RibbonBtn: Height 22, MinWidth 84, left-aligned content, Padding 4,2.
        var button = NewButtonLike(control, palette);
        button.Height = RibbonVisualMetrics.SmallRowHeight;
        button.MinWidth = 88;
        button.Padding = new Thickness(4, 2);
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        ((ContentControl)button).Content = content;
        WireControl(button, control, registry, afterExecute, palette, stateStore: stateStore);
        return button;
    }

    private static Control BuildMediumSplitControl(
        RibbonSplitButton control,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        IRibbonStateStore? stateStore = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(NewIcon(control, RibbonVisualMetrics.MediumIconSize, HorizontalAlignment.Center));
        content.Children.Add(new TextBlock
        {
            Text = control.Label,
            FontSize = 12,
            FontFamily = RibbonFontFamily,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 2, 0),
        });

        var primary = new Button
        {
            Content = content,
            Tag = control.CommandId.Value,
            MinWidth = 84,
            Height = RibbonVisualMetrics.SmallRowHeight,
            Padding = new Thickness(4, 2),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        WireControl(primary, control, registry, afterExecute, palette, attachMenu: false);

        var dropdown = new Button
        {
            Content = Chevron(palette),
            Tag = $"{control.CommandId.Value}.Dropdown",
            Width = 20,
            MinWidth = 20,
            Height = RibbonVisualMetrics.SmallRowHeight,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        WireControl(dropdown, control, registry, afterExecute, palette, stateStore: stateStore);
        SetKeyTip(dropdown, control.KeyTip);

        var split = new Grid { MinWidth = 104 };
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        Grid.SetColumn(primary, 0);
        Grid.SetColumn(dropdown, 1);
        split.Children.Add(primary);
        split.Children.Add(dropdown);
        return split;
    }

    // WPF BuildIconControl: Small layout is ICON-ONLY (~18px) — no label. With a menu, append a chevron.
    private static Control BuildIconControl(RibbonControl control, IRibbonCommandRegistry? registry, Action? afterExecute, AvaloniaRibbonPalette palette, IRibbonStateStore? stateStore = null)
    {
        if (control is RibbonSplitButton splitButton)
            return BuildIconSplitControl(splitButton, registry, afterExecute, palette, stateStore);

        var hasMenu = HasMenu(control);
        Control content;
        if (hasMenu)
        {
            var stack = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(NewIcon(control, RibbonVisualMetrics.SmallIconSize, HorizontalAlignment.Center));
            stack.Children.Add(Chevron(palette));
            content = stack;
        }
        else
        {
            content = NewIcon(control, RibbonVisualMetrics.SmallIconSize, HorizontalAlignment.Center);
        }

        // WPF RibbonIconButton / RibbonIconToggleButton: icon-centred compact button, wider when a menu chevron is present.
        var button = NewButtonLike(control, palette);
        button.Width = hasMenu ? 42 : 30;
        button.Height = RibbonVisualMetrics.SmallRowHeight;
        button.Padding = new Thickness(1, 0);
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        ((ContentControl)button).Content = content;
        WireControl(button, control, registry, afterExecute, palette, stateStore: stateStore);
        return button;
    }

    private static Control BuildIconSplitControl(
        RibbonSplitButton control,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        IRibbonStateStore? stateStore = null)
    {
        var primary = control.IsToggle ? NewToggleLike(control, palette) : new Button { Tag = control.CommandId.Value };
        primary.Content = NewIcon(control, RibbonVisualMetrics.SmallIconSize, HorizontalAlignment.Center);
        primary.Width = 30;
        primary.Height = RibbonVisualMetrics.SmallRowHeight;
        primary.Padding = new Thickness(1, 0);
        primary.HorizontalContentAlignment = HorizontalAlignment.Center;
        primary.VerticalContentAlignment = VerticalAlignment.Center;
        WireControl(primary, control, registry, afterExecute, palette, attachMenu: false, stateStore: control.IsToggle ? stateStore : null);

        var dropdown = new Button
        {
            Content = Chevron(new Thickness(0), palette),
            Tag = $"{control.CommandId.Value}.Dropdown",
            Width = 14,
            MinWidth = 14,
            Height = RibbonVisualMetrics.SmallRowHeight,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        WireControl(dropdown, control, registry, afterExecute, palette, stateStore: stateStore);
        SetKeyTip(dropdown, control.KeyTip);

        var split = new Grid { Width = 44, MinWidth = 44 };
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        Grid.SetColumn(primary, 0);
        Grid.SetColumn(dropdown, 1);
        split.Children.Add(primary);
        split.Children.Add(dropdown);
        return split;
    }

    private static Control BuildComboControl(RibbonComboBox combo, IRibbonCommandRegistry? registry, Action? afterExecute, AvaloniaRibbonPalette palette)
    {
        var box = new ComboBox
        {
            Width = combo.Width ?? 110,
            Height = RibbonVisualMetrics.SmallRowHeight,
            MinHeight = RibbonVisualMetrics.SmallRowHeight,
            MaxHeight = RibbonVisualMetrics.SmallRowHeight,
            IsEditable = true,
            FontSize = 12,
            FontFamily = RibbonFontFamily,
            Padding = new Thickness(6, 0, 18, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 2, 0),
            Background = palette.SurfaceBrush,
            BorderBrush = palette.DividerBrush,
            BorderThickness = new Thickness(1),
            ClipToBounds = false,
            Tag = combo.CommandId.Value,
        };
        box.TemplateApplied += (_, args) =>
        {
            if (MacOsChromeParity || OperatingSystem.IsLinux())
                CompactEditableComboParts(box, args.NameScope);
            if (args.NameScope.Find<TextBox>("PART_EditableTextBox") is { } editor)
            {
                var title = AutomationProperties.GetName(box);
                if (string.IsNullOrWhiteSpace(title))
                    title = !string.IsNullOrEmpty(combo.TooltipTitle) ? combo.TooltipTitle : combo.Label;
                var description = AutomationProperties.GetHelpText(box);
                ApplyRibbonAutomationMetadata(editor, title,
                    string.IsNullOrWhiteSpace(description) ? combo.TooltipDescription : description);
            }
        };
        if (combo.Choices.Count > 0)
        {
            if (combo.PresentationKind == RibbonComboBoxPresentationKind.Gallery)
            {
                // WPF RibbonGalleryComboBox: rich rows (preview glyph, label, description) in a
                // wide popup while the editable box still shows only the choice label.
                box.ItemTemplate = AvaloniaRibbonGalleryRow.CreateItemTemplate(RibbonFontFamily);
                global::Avalonia.Controls.Primitives.TextSearch.SetTextBinding(box, new Binding(nameof(RibbonComboBoxChoice.Label)));
                box.MaxDropDownHeight = 640;
                // WPF gallery popup is a white panel with a #5C5C5C 1px frame.
                box.Resources["ComboBoxDropDownBackground"] = Brushes.White;
                box.Resources["ComboBoxDropDownBorderBrush"] = new SolidColorBrush(Color.FromRgb(92, 92, 92));
            }
            else
            {
                box.DisplayMemberBinding = new Binding(nameof(RibbonComboBoxChoice.Label));
            }
            foreach (var choice in combo.Choices)
                box.Items.Add(choice);
        }
        else
        {
            foreach (var item in combo.Items)
                box.Items.Add(item);
        }
        var executionState = ComboExecutionStates.GetOrCreateValue(box);
        RibbonCommandState? state = null;
        if (registry is not null
            && registry.TryGet(combo.CommandId, out var command)
            && command is IRibbonStatefulCommand stateful)
        {
            state = stateful.GetState();
        }

        // Seed from the command state before applying the normal first-item fallback. This matters
        // for editable values such as a user-entered font or scale that are not in the catalog.
        executionState.IsSynchronizing = true;
        try
        {
            var stateIndex = state?.Value is { Length: > 0 } value
                ? FindComboValueIndex(box, value)
                : -1;
            if (stateIndex >= 0)
                box.SelectedIndex = stateIndex;
            else if (state?.Value is { } stateValue)
            {
                box.SelectedIndex = -1;
                box.Text = stateValue;
            }
            else if (box.Items.Count > 0)
                box.SelectedIndex = 0;
        }
        finally
        {
            executionState.IsSynchronizing = false;
        }

        if (combo.PresentationKind == RibbonComboBoxPresentationKind.Gallery && combo.Choices.Count > 0)
        {
            ConfigureGalleryKeyboardNavigation(box, executionState, index =>
            {
                var value = combo.Choices[index].Value;
                executionState.IsSynchronizing = true;
                try
                {
                    box.SelectedIndex = index;
                }
                finally
                {
                    executionState.IsSynchronizing = false;
                }

                ExecuteWithValue(combo.CommandId, registry, value, afterExecute);
                executionState.HasPendingSelectionCommit = true;
                executionState.PendingSelectionValue = value;
            });
        }

        // A user pick executes the control's command, passing the chosen value so the host applies it
        // (e.g. font size). The initial programmatic SelectedIndex is suppressed by a ready flag.
        var ready = false;
        box.SelectionChanged += (_, _) =>
        {
            if (!ready || executionState.IsSynchronizing)
                return;

            var value = ResolveComboValue(box);
            ExecuteWithValue(combo.CommandId, registry, value, afterExecute);
            executionState.HasPendingSelectionCommit = true;
            executionState.PendingSelectionValue = value;
        };
        box.KeyDown += (_, e) =>
        {
            if (!ready || executionState.IsSynchronizing)
                return;

            if (e.Key != Key.Enter)
            {
                // The WPF duplicate window only spans the selection event immediately followed by
                // Enter. Escape, arrow navigation, and text input begin a new interaction, so a
                // later Enter must not be swallowed by an old selection commit.
                ClearPendingComboSelection(executionState);
                return;
            }

            var value = ResolveComboValue(box);
            if (executionState.HasPendingSelectionCommit
                && string.Equals(executionState.PendingSelectionValue, value, StringComparison.Ordinal))
            {
                // Avalonia can deliver Enter after the selection event. WPF has already committed
                // that selection, so do not execute the same value a second time.
                executionState.HasPendingSelectionCommit = false;
                executionState.PendingSelectionValue = null;
            }
            else
            {
                executionState.HasPendingSelectionCommit = false;
                executionState.PendingSelectionValue = null;
                ExecuteWithValue(combo.CommandId, registry, value, afterExecute);
            }

            if (executionState.HasFocusSession)
                executionState.InitialText = box.Text;
            e.Handled = true;
        };
        box.GotFocus += (_, _) =>
        {
            if (!executionState.HasFocusSession)
            {
                executionState.HasFocusSession = true;
                executionState.InitialText = box.Text;
            }
        };
        void FinishComboFocus()
        {
            // Opening a gallery can move focus into its popup. Selection and Enter
            // already commit gallery values, so focus transitions must not apply them.
            if (!ready || executionState.IsSynchronizing ||
                combo.PresentationKind == RibbonComboBoxPresentationKind.Gallery ||
                box.IsKeyboardFocusWithin || box.IsDropDownOpen)
                return;

            var textChanged = executionState.HasFocusSession &&
                !string.Equals(executionState.InitialText, box.Text, StringComparison.Ordinal);
            executionState.HasFocusSession = false;
            executionState.InitialText = null;
            var value = ResolveComboValue(box);
            if (executionState.HasPendingSelectionCommit
                && string.Equals(executionState.PendingSelectionValue, value, StringComparison.Ordinal))
            {
                // SelectionChanged already committed this value. WPF does not execute it a second
                // time merely because the editable combo then loses keyboard focus.
                ClearPendingComboSelection(executionState);
                return;
            }

            ClearPendingComboSelection(executionState);
            if (textChanged)
                ExecuteWithValue(combo.CommandId, registry, value, afterExecute);
        }
        box.LostFocus += (_, _) => FinishComboFocus();
        box.DropDownClosed += (_, _) =>
            Dispatcher.UIThread.Post(FinishComboFocus, DispatcherPriority.Background);
        ready = true;

        ApplyEnablement(box, combo, registry, palette);
        return box;
    }

    // Keep keyboard highlighting separate from the selected value. A format is applied only
    // when the user confirms the highlighted row, or selects a row with the pointer.
    private static void ConfigureGalleryKeyboardNavigation(
        ComboBox box, ComboExecutionState executionState, Action<int> commit)
    {
        var index = -1;
        Control? highlighted = null;

        void ClearHighlight()
        {
            if (highlighted is not null)
                highlighted.Classes.Remove("gallery-keyboard-highlight");
            highlighted = null;
        }

        void Highlight(int next)
        {
            ClearHighlight();
            index = next;
            box.ScrollIntoView(index);
            void UpdateHighlight()
            {
                if (!box.IsDropDownOpen || index != next)
                    return;
                highlighted = box.ContainerFromIndex(next);
                highlighted?.Classes.Add("gallery-keyboard-highlight");
            }
            UpdateHighlight();
            Dispatcher.UIThread.Post(UpdateHighlight, DispatcherPriority.Background);
        }

        box.Styles.Add(new Style(selector => selector.OfType<ComboBoxItem>().Class("gallery-keyboard-highlight"))
        {
            Setters = { new Setter(TemplatedControl.BackgroundProperty, new SolidColorBrush(Color.FromRgb(218, 232, 247))) },
        });
        box.DropDownClosed += (_, _) =>
        {
            ClearHighlight();
            index = -1;
        };
        box.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (executionState.IsSynchronizing || e.KeyModifiers != KeyModifiers.None)
                return;

            if (e.Key == Key.Down && !box.IsDropDownOpen)
            {
                box.IsDropDownOpen = true;
                e.Handled = true;
            }
            else if (box.IsDropDownOpen && e.Key is Key.Down or Key.Up)
            {
                if (box.Items.Count > 0)
                    Highlight(e.Key == Key.Down
                        ? Math.Min(index + 1, box.Items.Count - 1)
                        : Math.Max(index - 1, 0));
                e.Handled = true;
            }
            else if (box.IsDropDownOpen && e.Key is Key.Enter or Key.Escape)
            {
                var selected = index;
                box.IsDropDownOpen = false;
                if (e.Key == Key.Enter && selected >= 0)
                    commit(selected);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>
    /// Fits Fluent's editable ComboBox parts into the 22px ribbon row. The stock template hosts a
    /// TextBox with a 32px minimum height, top-aligned 14px text and a 32px glyph column: inside a
    /// 22px combo the text is pushed above the field and clipped (the font name), and a narrow combo
    /// has no room left for its text at all (the font size). Local values set here take precedence
    /// over the template bindings without replacing the template, so selection, editing, popup and
    /// automation behaviour are unchanged.
    /// </summary>
    private static void CompactEditableComboParts(ComboBox box, INameScope nameScope)
    {
        const double glyphColumnWidth = 16;

        if (nameScope.Find<TextBox>("PART_EditableTextBox") is { } editor)
        {
            editor.MinHeight = 0;
            editor.MinWidth = 0;
            editor.FontSize = box.FontSize;
            editor.FontFamily = box.FontFamily;
            editor.Padding = new Thickness(5, 0, 2, 0);
            editor.VerticalAlignment = VerticalAlignment.Center;
            editor.VerticalContentAlignment = VerticalAlignment.Center;

            var partsGrid = editor.Parent as Grid ?? editor.GetVisualParent() as Grid;
            if (partsGrid is { ColumnDefinitions.Count: > 1 })
                partsGrid.ColumnDefinitions[1].Width = new GridLength(glyphColumnWidth);
        }

        if (nameScope.Find<PathIcon>("DropDownGlyph") is { } glyph)
        {
            glyph.Width = 8;
            glyph.Height = 8;
            glyph.Margin = new Thickness(0, 0, 4, 0);
        }

        if (nameScope.Find<Border>("DropDownOverlay") is { } overlay)
            overlay.Width = glyphColumnWidth - 2;
    }

    private static Control NewIcon(RibbonControl control, double size, HorizontalAlignment h)
    {
        // Pass the visible command label so the icon builder resolves the same per-command SVG slug the
        // WPF host uses; internal ids like "home.underline" deliberately stay out of the asset lookup.
        var icon = AvaloniaRibbonIcons.Build(
            control.Icon?.Kind ?? RibbonCommandIconKind.Generic,
            size,
            control.Label);
        icon.HorizontalAlignment = h;
        icon.VerticalAlignment = VerticalAlignment.Center;
        return icon;
    }

    private static Control Chevron(AvaloniaRibbonPalette palette) => Chevron(new Thickness(1, 0, 1, 0), palette);

    private static Control Chevron(Thickness margin, AvaloniaRibbonPalette palette)
    {
        var path = new global::Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse("M2,2 L6,6 L10,2"),
            Stroke = palette.TabTextBrush,
            StrokeThickness = 1.45,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Fill = Brushes.Transparent,
            Stretch = Stretch.None,
            IsHitTestVisible = false,
        };

        return new Viewbox
        {
            Width = 10,
            Height = 8,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = margin,
            Child = path,
            IsHitTestVisible = false,
        };
    }

    private static ContentControl NewButtonLike(RibbonControl control, AvaloniaRibbonPalette palette) =>
        control is RibbonToggleButton or RibbonCheckBox
            ? NewToggleLike(control, palette)
            : new Button { Tag = control.CommandId.Value };

    private static ToggleButton NewToggleLike(RibbonControl control, AvaloniaRibbonPalette palette)
    {
        var toggle = new ToggleButton
        {
            Tag = control.CommandId.Value,
            Template = RibbonToggleButtonTemplate,
        };
        toggle.PropertyChanged += (_, args) =>
        {
            if (args.Property == ToggleButton.IsCheckedProperty)
                ApplyToggleCheckedChrome(toggle, palette);
        };
        ApplyToggleCheckedChrome(toggle, palette);
        return toggle;
    }

    private static void ApplyToggleCheckedChrome(ToggleButton toggle, AvaloniaRibbonPalette palette)
    {
        if (toggle.IsChecked == true)
        {
            toggle.Background = palette.CheckedBrush;
            toggle.BorderBrush = palette.AccentBrush;
            toggle.BorderThickness = new Thickness(1);
            return;
        }

        toggle.ClearValue(TemplatedControl.BackgroundProperty);
        toggle.ClearValue(TemplatedControl.BorderBrushProperty);
        toggle.BorderThickness = new Thickness(1);
    }

    /// <summary>
    /// Attaches the menu flyout (for dropdown/split buttons), click routing, and enablement.
    /// </summary>
    private static void WireControl(
        ContentControl element,
        RibbonControl control,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        bool attachMenu = true,
        IRibbonStateStore? stateStore = null)
    {
        if (attachMenu && BuildMenu(control) is { } menu && element is Button menuButton)
        {
            var flyout = AvaloniaRibbonCellStyleGallery.IsGallery(control, menu)
                ? AvaloniaRibbonCellStyleGallery.BuildFlyout(
                    menu,
                    RibbonFontFamily,
                    commandId => Execute(commandId, registry, afterExecute))
                : menu.BuildFlyout(registry, afterExecute, stateStore);
            ConfigureMenuFlyout(flyout, menuButton, palette, RibbonPopupInteractionContract.CollapsedGroup);
            menuButton.Flyout = flyout;
        }
        else if (element is Button button)
        {
            button.Click += (_, _) => Execute(control.CommandId, registry, afterExecute);
        }
        else if (element is ToggleButton toggle)
        {
            toggle.Click += (_, _) => Execute(control.CommandId, registry, afterExecute);
        }

        if (attachMenu)
            ApplyControlEnablement(element, control, registry, palette);
        else
            ApplyStateAndEnablement(element, control.CommandId, registry, palette);
    }

    private static void ApplyEnablement(Control element, RibbonControl control, IRibbonCommandRegistry? registry, AvaloniaRibbonPalette? palette = null)
        => ApplyStateAndEnablement(element, control.CommandId, registry, palette);

    private static bool TryGetRenderedCommandId(Control control, out RibbonCommandId commandId)
    {
        commandId = default;
        if (control.Tag is not string tag || string.IsNullOrEmpty(tag) ||
            tag.StartsWith("collapsed:", StringComparison.Ordinal))
            return false;

        var value = tag.EndsWith(".Dropdown", StringComparison.Ordinal)
            ? tag[..^".Dropdown".Length]
            : tag;
        if (string.IsNullOrEmpty(value))
            return false;

        commandId = new RibbonCommandId(value);
        return true;
    }

    private static void ApplyStateAndEnablement(Control element, RibbonCommandId commandId, IRibbonCommandRegistry? registry, AvaloniaRibbonPalette? palette = null)
    {
        // No registry => preview/design mode: leave controls enabled so the layout renders fully.
        // With a registry, an unregistered command id renders disabled (never throws).
        if (registry is null)
            return;
        if (string.IsNullOrEmpty(commandId.Value))
            return;
        if (!registry.TryGet(commandId, out var cmd))
        {
            element.IsEnabled = false;
            return;
        }
        // Stateful commands expose IsEnabled in their state (e.g. Draw-tab commands disabled by
        // default when no stylus/pen context is active). Respect that at build time.
        if (cmd is IRibbonStatefulCommand stateful)
        {
            ApplyRibbonCommandState(element, stateful.GetState(), palette ?? ResolvePalette());
            return;
        }

        element.IsEnabled = true;
    }

    private static void ApplyControlEnablement(
        Control element,
        RibbonControl control,
        IRibbonCommandRegistry? registry,
        AvaloniaRibbonPalette palette)
    {
        if (registry is null || string.IsNullOrEmpty(control.CommandId.Value))
            return;

        var menu = BuildMenu(control);
        var commandIsLive = menu is { Items.Count: > 0 } || registry.TryGet(control.CommandId, out _);
        if (!commandIsLive)
        {
            element.IsEnabled = false;
            return;
        }

        if (registry.TryGet(control.CommandId, out var command) && command is IRibbonStatefulCommand stateful)
        {
            ApplyRibbonCommandState(element, stateful.GetState(), palette);
            return;
        }

        element.IsEnabled = true;
    }

    private static void ApplyRibbonCommandState(Control element, RibbonCommandState state, AvaloniaRibbonPalette palette)
    {
        element.IsEnabled = state.IsEnabled;
        switch (element)
        {
            case CheckBox checkBox:
                SetCheckBoxStateWithoutExecuting(checkBox, state.IsChecked);
                break;
            case ToggleButton toggle:
                toggle.IsChecked = state.IsChecked;
                ApplyToggleCheckedChrome(toggle, palette);
                break;
            case ComboBox combo when state.Value is { } value:
                SetComboValueWithoutExecuting(combo, value);
                break;
        }
    }

    private static string? ResolveComboValue(ComboBox box)
    {
        if (box.SelectedItem is RibbonComboBoxChoice choice)
            return choice.Value;

        var value = box.SelectedItem?.ToString();
        if (!string.IsNullOrWhiteSpace(value))
            return value;

        var typedChoice = box.Items
            .OfType<RibbonComboBoxChoice>()
            .FirstOrDefault(item =>
                string.Equals(item.Label, box.Text, StringComparison.Ordinal) ||
                string.Equals(item.Value, box.Text, StringComparison.Ordinal));
        return typedChoice?.Value ?? box.Text;
    }

    private static void ClearPendingComboSelection(ComboExecutionState executionState)
    {
        executionState.HasPendingSelectionCommit = false;
        executionState.PendingSelectionValue = null;
    }

    private static void SetComboValueWithoutExecuting(ComboBox combo, string value)
    {
        var executionState = ComboExecutionStates.GetOrCreateValue(combo);
        executionState.IsSynchronizing = true;
        try
        {
            var matchingIndex = FindComboValueIndex(combo, value);
            if (combo.SelectedIndex != matchingIndex)
                combo.SelectedIndex = matchingIndex;
            var displayText = matchingIndex >= 0 && combo.Items[matchingIndex] is RibbonComboBoxChoice choice
                ? choice.Label
                : value;
            if (!string.Equals(combo.Text, displayText, StringComparison.Ordinal))
                combo.Text = displayText;
            if (executionState.HasFocusSession)
                executionState.InitialText = combo.Text;
        }
        finally
        {
            executionState.IsSynchronizing = false;
            ClearPendingComboSelection(executionState);
        }
    }

    private static int FindComboValueIndex(ComboBox combo, string value)
    {
        for (var index = 0; index < combo.Items.Count; index++)
        {
            var item = combo.Items[index];
            var matches = item switch
            {
                RibbonComboBoxChoice choice => string.Equals(choice.Value, value, StringComparison.Ordinal),
                _ => string.Equals(item?.ToString(), value, StringComparison.Ordinal),
            };
            if (matches)
                return index;
        }

        return -1;
    }

    private static void SetCheckBoxStateWithoutExecuting(CheckBox checkBox, bool isChecked)
    {
        if (checkBox.IsChecked == isChecked)
            return;

        var executionState = CheckBoxExecutionStates.GetOrCreateValue(checkBox);
        executionState.IsSynchronizing = true;
        try
        {
            checkBox.IsChecked = isChecked;
        }
        finally
        {
            executionState.IsSynchronizing = false;
        }
    }

    private static RibbonMenu? BuildMenu(RibbonControl control) => control switch
    {
        RibbonSplitButton split => split.Menu,
        RibbonDropdown dropdown => dropdown.Menu,
        _ => null,
    };

    private static MenuFlyout BuildFlyout(this RibbonMenu menu, IRibbonCommandRegistry? registry, Action? afterExecute, IRibbonStateStore? stateStore = null)
    {
        var flyout = new MenuFlyout();
        foreach (var item in menu.Items)
            flyout.Items.Add(BuildMenuItem(item, registry, afterExecute, stateStore));
        flyout.Opened += (_, _) => RefreshMenuCommandStates(flyout, registry, stateStore);
        flyout.Closed += (_, _) => CancelMenuPreviews(flyout, registry);
        return flyout;
    }

    private static Control BuildMenuItem(RibbonMenuItem item, IRibbonCommandRegistry? registry, Action? afterExecute, IRibbonStateStore? stateStore = null)
    {
        if (item.Kind == RibbonMenuItemKind.Separator)
            return new Separator();

        var presentation = RibbonMenuItemPresentationPlanner.Plan(item);

        var menuItem = new MenuItem
        {
            Header = presentation.Header,
            Icon = item.Icon is null
                ? null
                : AvaloniaRibbonIcons.Build(
                    item.Icon,
                    RibbonVisualMetrics.SmallIconSize,
                    item.Header),
            InputGesture = null,
            Tag = item.CommandId?.Value,
            IsEnabled = item.IsEnabled,
        };
        if (item.IsChecked is { } isChecked)
        {
            menuItem.ToggleType = MenuItemToggleType.CheckBox;
            menuItem.IsChecked = isChecked;
        }
        RegisterMenuKeyTip(menuItem, presentation.KeyTip);

        if (!string.IsNullOrEmpty(presentation.InputGestureText))
            menuItem.InputGesture = TryParseGesture(presentation.InputGestureText);

        if (item.Children.Count > 0)
        {
            foreach (var child in item.Children)
                menuItem.Items.Add(BuildMenuItem(child, registry, afterExecute, stateStore));
        }
        else if (item.CommandId is { } commandId)
        {
            menuItem.Click += (_, _) => Execute(commandId, registry, afterExecute);
            MenuCommandStateBindings.Add(menuItem, new MenuCommandStateBinding
            {
                CommandId = commandId,
                Definition = item,
                StateStore = stateStore,
            });
            ApplyMenuCommandState(menuItem, registry, stateStore);
            WirePreview(menuItem, commandId, registry);
        }

        return menuItem;
    }

    private static void WirePreview(
        MenuItem item,
        RibbonCommandId commandId,
        IRibbonCommandRegistry? registry)
    {
        if (registry is null
            || !registry.TryGet(commandId, out var command)
            || command is not IRibbonPreviewCommand preview)
        {
            return;
        }

        item.PointerEntered += (_, _) => InvokePreview(commandId, preview.BeginPreview);
        item.PointerExited += (_, _) => InvokePreview(commandId, _ => preview.CancelPreview());
        item.GotFocus += (_, _) => InvokePreview(commandId, preview.BeginPreview);
        item.LostFocus += (_, _) => InvokePreview(commandId, _ => preview.CancelPreview());
    }

    private static void InvokePreview(
        RibbonCommandId commandId,
        Action<RibbonCommandContext> action)
    {
        try
        {
            action(RibbonCommandContext.Empty);
        }
        catch (Exception ex)
        {
            RibbonCommandFaultReporter.Report(ex, commandId.Value);
        }
    }

    private static void CancelMenuPreviews(
        MenuFlyout flyout,
        IRibbonCommandRegistry? registry)
    {
        if (registry is null)
            return;

        var pending = new Stack<MenuItem>(flyout.Items.OfType<MenuItem>().Reverse());
        var cancelled = new HashSet<IRibbonPreviewCommand>();
        while (pending.Count > 0)
        {
            var item = pending.Pop();
            foreach (var child in item.Items.OfType<MenuItem>().Reverse())
                pending.Push(child);

            if (item.Tag is not string commandId
                || !registry.TryGet(new RibbonCommandId(commandId), out var command)
                || command is not IRibbonPreviewCommand preview
                || !cancelled.Add(preview))
            {
                continue;
            }

            InvokePreview(new RibbonCommandId(commandId), _ => preview.CancelPreview());
        }
    }

    private static void RefreshMenuCommandStates(
        MenuFlyout flyout,
        IRibbonCommandRegistry? registry,
        IRibbonStateStore? stateStore)
    {
        var pending = new Stack<MenuItem>(flyout.Items.OfType<MenuItem>().Reverse());
        while (pending.Count > 0)
        {
            var item = pending.Pop();
            ApplyMenuCommandState(item, registry, stateStore);
            foreach (var child in item.Items.OfType<MenuItem>().Reverse())
                pending.Push(child);
        }
    }

    private static void ApplyMenuCommandState(
        MenuItem item,
        IRibbonCommandRegistry? registry,
        IRibbonStateStore? stateStore = null)
    {
        if (!MenuCommandStateBindings.TryGetValue(item, out var binding))
            return;

        stateStore ??= binding.StateStore;
        IRibbonCommand? command = null;
        var commandAvailable = registry is not null
            && registry.TryGet(binding.CommandId, out command);
        var commandState = command is IRibbonStatefulCommand stateful
            ? stateful.GetState()
            : stateStore?.TryGetState(binding.CommandId, out var storedState) == true
                ? storedState
                : null;
        var plan = binding.Definition is { } definition
            ? RibbonMenuCommandStatePlanner.Plan(definition, commandAvailable, commandState)
            : RibbonMenuCommandStatePlanner.PlanCollapsedControl(
                binding.CollapsedControl
                    ?? throw new InvalidOperationException("Collapsed menu state binding has no control."),
                commandAvailable,
                commandState);
        item.IsEnabled = plan.IsEnabled;
        if (plan.IsChecked is { } isChecked)
        {
            item.ToggleType = MenuItemToggleType.CheckBox;
            item.IsChecked = isChecked;
        }
    }

    private static global::Avalonia.Input.KeyGesture? TryParseGesture(string gesture)
    {
        try
        {
            return global::Avalonia.Input.KeyGesture.Parse(RibbonShortcutText.ToGestureForPlatform(gesture, OperatingSystem.IsMacOS()));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void ApplyEnablement(MenuItem item, RibbonCommandId commandId, IRibbonCommandRegistry? registry)
    {
        if (registry is null || string.IsNullOrEmpty(commandId.Value))
            return;
        item.IsEnabled = registry.TryGet(commandId, out var cmd)
            && (cmd is not IRibbonStatefulCommand stateful || stateful.GetState().IsEnabled);
    }

    private static void Execute(RibbonCommandId commandId, IRibbonCommandRegistry? registry, Action? afterExecute)
    {
        if (registry is null)
            return;
        if (registry.TryGet(commandId, out var command) && command is not null)
        {
            // Runs from a click handler: an escaping exception would tear the process down, since
            // Avalonia has no dispatcher-level unhandled-exception hook. Report and keep running.
            try
            {
                command.Execute(RibbonCommandContext.Empty);
            }
            catch (Exception ex)
            {
                RibbonCommandFaultReporter.Report(ex, commandId.Value);
                return;
            }

            afterExecute?.Invoke();
        }
    }

    private static void ExecuteWithValue(
        RibbonCommandId commandId,
        IRibbonCommandRegistry? registry,
        string? value,
        Action? afterExecute)
    {
        if (registry is null)
            return;
        if (registry.TryGet(commandId, out var command) && command is not null)
        {
            try
            {
                command.Execute(RibbonCommandContext.ForSelectedValue(value));
            }
            catch (Exception ex)
            {
                RibbonCommandFaultReporter.Report(ex, commandId.Value);
                return;
            }

            afterExecute?.Invoke();
        }
    }

    private static bool HasMenu(RibbonControl control) =>
        control is RibbonSplitButton or RibbonDropdown;

    private static MenuFlyout BuildCollapsedGroupFlyout(
        RibbonGroup group,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        AvaloniaRibbonPalette palette,
        IRibbonStateStore? stateStore = null)
    {
        var flyout = new MenuFlyout();
        foreach (var control in RibbonCollapsedGroupPresentationPlanner.GetOverflowControls(group))
        {
            switch (control)
            {
                case RibbonSeparator:
                    flyout.Items.Add(new Separator());
                    break;
                case RibbonSplitButton split:
                    AddCollapsedSplitButtonItems(flyout, split, registry, afterExecute, stateStore);
                    break;
                default:
                    flyout.Items.Add(BuildCollapsedGroupMenuItem(control, registry, afterExecute, stateStore));
                    break;
            }
        }

        if (group.Launcher is { } launcher)
        {
            if (flyout.Items.Count > 0 && flyout.Items[^1] is not Separator)
                flyout.Items.Add(new Separator());

            var control = new RibbonButton(launcher.CommandId, launcher.TooltipTitle)
            {
                KeyTip = launcher.KeyTip,
                TooltipTitle = launcher.TooltipTitle,
                TooltipDescription = launcher.TooltipDescription,
            };
            var item = BuildCollapsedGroupMenuItem(control, registry, afterExecute, stateStore);
            ApplyRibbonAutomationMetadata(item, launcher.TooltipTitle, launcher.TooltipDescription);
            ToolTip.SetTip(item, BuildRibbonTooltipContent(
                launcher.TooltipTitle, launcher.TooltipDescription, RibbonKeyTipText.NormalizeOrEmpty(launcher.KeyTip)));
            flyout.Items.Add(item);
        }

        flyout.Closed += (_, _) => CancelMenuPreviews(flyout, registry);
        flyout.Opened += (_, _) => RefreshMenuCommandStates(flyout, registry, stateStore);

        return flyout;
    }

    private static void AddCollapsedSplitButtonItems(
        MenuFlyout flyout,
        RibbonSplitButton split,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        IRibbonStateStore? stateStore)
    {
        // A collapsed ribbon group cannot preserve the two independent hit targets of an
        // expanded split button. Keep the primary action as an invokable leaf, then append any
        // additional menu actions. Skipping the menu's duplicate primary command turns Outline
        // into Group, Ungroup, Clear Outline instead of two submenu parents that cannot execute.
        flyout.Items.Add(BuildCollapsedGroupPrimaryAction(split, registry, afterExecute, stateStore));

        foreach (var menuItem in split.Menu.Items)
        {
            if (menuItem.Kind != RibbonMenuItemKind.Separator &&
                menuItem.CommandId is { } commandId &&
                (commandId == split.CommandId ||
                 string.Equals(menuItem.Header, split.Label, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            flyout.Items.Add(BuildMenuItem(menuItem, registry, afterExecute, stateStore));
        }
    }

    private static MenuItem BuildCollapsedGroupPrimaryAction(
        RibbonControl control,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        IRibbonStateStore? stateStore)
    {
        var item = new MenuItem
        {
            Header = control.Label,
            Tag = control.CommandId.Value,
        };
        RegisterMenuKeyTip(item, control.KeyTip);
        item.Click += (_, _) => Execute(control.CommandId, registry, afterExecute);
        BindCollapsedGroupCommandState(item, control, registry, stateStore);
        return item;
    }

    private static Control BuildCollapsedGroupMenuItem(
        RibbonControl control,
        IRibbonCommandRegistry? registry,
        Action? afterExecute,
        IRibbonStateStore? stateStore)
    {
        var item = new MenuItem
        {
            Header = control.Label,
            Tag = control.CommandId.Value,
        };
        RegisterMenuKeyTip(item, control.KeyTip);

        if (BuildMenu(control) is { } menu)
        {
            foreach (var menuItem in menu.Items)
                item.Items.Add(BuildMenuItem(menuItem, registry, afterExecute, stateStore));
        }
        else
        {
            item.Click += (_, _) => Execute(control.CommandId, registry, afterExecute);
        }

        if (BuildMenu(control) is { Items.Count: > 0 })
            ApplyControlEnablement(item, control, registry, ResolvePalette());
        else
            BindCollapsedGroupCommandState(item, control, registry, stateStore);
        return item;
    }

    private static void BindCollapsedGroupCommandState(
        MenuItem item,
        RibbonControl control,
        IRibbonCommandRegistry? registry,
        IRibbonStateStore? stateStore = null)
    {
        MenuCommandStateBindings.Add(item, new MenuCommandStateBinding
        {
            CommandId = control.CommandId,
            CollapsedControl = control,
            StateStore = stateStore,
        });
        ApplyMenuCommandState(item, registry, stateStore);
    }

    // WPF BuildInlineDivider: a 1px theme-owned rule, stretched, margin 3.
    private static Control BuildInlineDivider(AvaloniaRibbonPalette palette) => new Rectangle
    {
        Width = 1,
        Margin = new Thickness(3),
        Fill = palette.InlineDividerBrush,
        VerticalAlignment = VerticalAlignment.Stretch,
    };

    // WPF RibbonGroupDivider: a 1px theme divider between groups, margin 2,5,3,18.
    private static Control BuildGroupDivider(AvaloniaRibbonPalette palette) => new Rectangle
    {
        Width = 1,
        Margin = new Thickness(2, 5, 3, 18),
        Fill = palette.DividerBrush,
        VerticalAlignment = VerticalAlignment.Stretch,
    };

    private sealed class AvaloniaRibbonGroupHost : ContentControl
    {
        public const double CollapsedWidth = 64;

        private readonly RibbonGroup _group;
        private readonly Control _full;
        private readonly Func<RibbonAdaptiveGroupState, Control> _presentationFactory;
        private readonly IRibbonCommandRegistry? _registry;
        private readonly IRibbonStateStore? _stateStore;
        private readonly Action? _afterExecute;
        private readonly AvaloniaRibbonPalette _palette;
        private readonly string _collapsedKeyTip;
        private readonly bool _enableIntermediatePresentations;
        private readonly Dictionary<RibbonAdaptiveGroupState, double> _styledWidths = [];
        private Control? _collapsedButton;
        private RibbonAdaptiveGroupState _layoutState;

        public AvaloniaRibbonGroupHost(
            RibbonGroup group,
            Control full,
            Func<RibbonAdaptiveGroupState, Control> presentationFactory,
            IRibbonCommandRegistry? registry,
            IRibbonStateStore? stateStore,
            Action? afterExecute,
            AvaloniaRibbonPalette palette,
            string collapsedKeyTip,
            bool enableIntermediatePresentations)
        {
            _group = group;
            _full = full;
            _presentationFactory = presentationFactory;
            _registry = registry;
            _stateStore = stateStore;
            _afterExecute = afterExecute;
            _palette = palette;
            _collapsedKeyTip = collapsedKeyTip;
            _enableIntermediatePresentations = enableIntermediatePresentations;
            Priority = group.Priority;
            VerticalAlignment = VerticalAlignment.Stretch;
            Content = full;
        }

        public int Priority { get; }
        public string GroupId => _group.Id;
        internal Control GroupContent => _full;
        public double FullWidth { get; set; }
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
                    Content = _collapsedButton ??= BuildCollapsedButton();
                    return;
                }

                var presentation = GetPresentation(value);
                Content = presentation;
                if (ReferenceEquals(presentation, _full))
                    return;

                // The ribbon root's state-store binding only saw the controls present when it attached;
                // give the fresh presentation its own so it starts from (and follows) the current
                // command states, e.g. the selected font name.
                if (_stateStore is not null && _registry is not null)
                    BindStateStore(presentation, _stateStore, _registry, _palette);
                RaiseEvent(new RibbonGroupPresentationShownEventArgs(GroupPresentationShownEvent, presentation));
            }
        }

        public bool MatchesCollapsedLauncher(string keyTip) =>
            Collapsed && _group.Launcher is { } launcher &&
            string.Equals(RibbonKeyTipText.NormalizeOrEmpty(launcher.KeyTip), keyTip, StringComparison.OrdinalIgnoreCase);

        public bool ActivateCollapsedLauncher()
        {
            if (_group.Launcher is not { } launcher)
                return false;

            if (_registry is not null &&
                (!_registry.TryGet(launcher.CommandId, out var command) || command is null ||
                 command is IRibbonStatefulCommand stateful && !stateful.GetState().IsEnabled))
                return false;

            Execute(launcher.CommandId, _registry, _afterExecute);
            return true;
        }

        public bool Collapsed
        {
            get => LayoutState == RibbonAdaptiveGroupState.Collapsed;
            set => LayoutState = value ? RibbonAdaptiveGroupState.Collapsed : RibbonAdaptiveGroupState.Full;
        }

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
            return Math.Max(
                Math.Max(presentation.DesiredSize.Width, WidthHintFor(state)),
                _styledWidths.GetValueOrDefault(state));
        }

        public void SetAdaptiveWidth(double width) => Width = Math.Max(0, width);

        /// <summary>
        /// <see cref="MeasureWidth"/> sees a detached presentation, whose controls have no template or font yet
        /// and so come out too narrow. Measures the shown one instead, and returns true when it needs more than
        /// <paramref name="plannedWidth"/>; later plans then use the real width.
        /// </summary>
        public bool NeedsMoreThan(double plannedWidth, Size availableSize)
        {
            if (Collapsed)
                return false;

            Width = double.NaN;
            Measure(availableSize);
            if (DesiredSize.Width <= plannedWidth + 0.5)
                return false;

            _styledWidths[LayoutState] = DesiredSize.Width;
            return true;
        }

        private bool Supports(RibbonAdaptiveGroupState state, double adaptiveAvailableWidth) =>
            state is RibbonAdaptiveGroupState.Full or RibbonAdaptiveGroupState.Collapsed ||
            _enableIntermediatePresentations &&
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
                    _ => 0,
                }
                : 0;

        private Control GetPresentation(RibbonAdaptiveGroupState state)
        {
            if (!_enableIntermediatePresentations)
                return _full;

            // Avalonia may defer detaching a replaced ContentControl child until its pending layout
            // work runs. Reusing an intermediate tree during a rapid resize can therefore attempt to
            // attach one visual to two presenters. Every declarative group form is inexpensive, so
            // create a fresh tree for each presentation transition rather than retaining visual state.
            return _presentationFactory(state);
        }

        private Control BuildCollapsedButton()
        {
            var representativeIcon = RibbonCollapsedGroupPresentationPlanner.GetRepresentativeIcon(_group);

            var stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var collapsedIcon = AvaloniaRibbonIcons.Build(
                representativeIcon.Icon.Kind,
                MacOsChromeParity ? 22 : 34,
                representativeIcon.CommandName ?? _group.Header);
            var collapsedLabel = new TextBlock
            {
                Text = _group.Header,
                FontSize = 11,
                Foreground = _palette.GroupLabelBrush,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center,
                Width = 58,
                Margin = new Thickness(0, 2, 0, 0),
            };
            var collapsedChevronMargin = new Thickness(0, 2, 0, 0);
            if (MacOsChromeParity)
            {
                // Windows shows a compact ~20px glyph over a regular 12px near-black caption, with
                // the caption and chevron spread down the button rather than hugging the icon.
                collapsedIcon.HorizontalAlignment = HorizontalAlignment.Center;
                collapsedIcon.Margin = new Thickness(0, 8, 0, 4);
                collapsedLabel.FontSize = 12;
                collapsedLabel.FontFamily = RibbonFontFamily;
                collapsedLabel.Foreground = _palette.TabTextBrush;
                collapsedLabel.Margin = new Thickness(0, 6, 0, 0);
                collapsedChevronMargin = new Thickness(0, 4, 0, 0);
            }

            stack.Children.Add(collapsedIcon);
            stack.Children.Add(collapsedLabel);
            stack.Children.Add(Chevron(collapsedChevronMargin, _palette));

            var button = new Button
            {
                Width = 58,
                Height = 76,
                Padding = new Thickness(2),
                // Center the collapsed-group icon/label cluster within the button so the icon sits in
                // the middle of the row (Windows parity) rather than top-pinned.
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Content = stack,
                Tag = $"collapsed:{_group.Id}",
            };
            var flyout = BuildCollapsedGroupFlyout(_group, _registry, _afterExecute, _palette, _stateStore);
            ConfigureCollapsedGroupFlyout(flyout, button, _palette);
            button.Flyout = flyout;
            SetKeyTip(button, _collapsedKeyTip);
            button.Classes.Add("free-ribbon-collapsed-group");
            ApplyRibbonAutomationMetadata(button, _group.Header);
            return button;
        }
    }

    private static void ConfigureCollapsedGroupFlyout(
        MenuFlyout flyout,
        Button anchor,
        AvaloniaRibbonPalette palette)
        => ConfigureMenuFlyout(flyout, anchor, palette, RibbonPopupInteractionContract.CollapsedGroup);

    private static void ConfigureMenuFlyout(
        MenuFlyout flyout,
        Control anchor,
        AvaloniaRibbonPalette palette,
        RibbonPopupInteractionContract contract)
    {
        var chrome = RibbonVisualMetrics.PopupChrome;
        flyout.Placement = contract.Placement switch
        {
            RibbonPopupPlacement.BelowAnchor => PlacementMode.Bottom,
            RibbonPopupPlacement.AboveAnchor => PlacementMode.Top,
            _ => PlacementMode.Bottom,
        };
        flyout.HorizontalOffset = 0;
        flyout.VerticalOffset = contract.AnchorGap;
        if (contract.RepositionAtScreenEdge)
        {
            flyout.PlacementConstraintAdjustment =
                PopupPositionerConstraintAdjustment.SlideX |
                PopupPositionerConstraintAdjustment.FlipY;
        }
        flyout.FlyoutPresenterClasses.Add(PopupChromeClass);
        if (Application.Current is { } application)
        {
            PopupChromeStyleApplications.GetValue(application, _ =>
            {
                application.Styles.Add(CreatePopupPresenterStyle(chrome, palette));
                application.Styles.Add(CreatePopupPresenterBorderStyle(chrome, palette));
                application.Styles.Add(CreateSubmenuPopupPlacementStyle(contract));
                foreach (var style in CreateSquareMenuPopupStyles())
                    application.Styles.Add(style);
                application.Styles.Add(CreateSubmenuPopupBorderStyle(chrome, palette));
                return new object();
            });
        }
        var topLevelItems = flyout.Items.OfType<MenuItem>().ToArray();
        foreach (var item in topLevelItems)
            ConfigureMenuItem(item, parent: null, topLevelItems, flyout, contract, chrome);
        flyout.Opened += (_, _) =>
        {
            if (!contract.FocusFirstEnabledItemOnOpen)
                return;

            var items = flyout.Items.OfType<MenuItem>().ToArray();
            var states = items
                .Select(item => new RibbonPopupFocusItem(item.Focusable, item.IsEnabled))
                .ToArray();
            var index = RibbonPopupInteractionPlanner.FindFirstFocusableItem(states);
            if (index >= 0)
                items[index].Focus(NavigationMethod.Tab);
        };
        flyout.Closed += (_, _) =>
        {
            if (contract.RestoreFocusToAnchorOnClose)
                anchor.Focus(NavigationMethod.Tab);
        };

    }

    private static void ConfigureMenuItem(
        MenuItem item,
        MenuItem? parent,
        IReadOnlyList<MenuItem> siblings,
        MenuFlyout flyout,
        RibbonPopupInteractionContract contract,
        RibbonPopupChromeMetrics chrome)
    {
        item.MinHeight = parent is null ? chrome.ItemMinHeight : chrome.Submenu.ItemMinHeight;
        item.Padding = ToThickness(parent is null ? chrome.ItemPadding : chrome.Submenu.ItemPadding);

        var children = item.Items.OfType<MenuItem>().ToArray();
        if (children.Length > 0)
            item.Classes.Add(SubmenuPlacementClass);
        foreach (var child in children)
            ConfigureMenuItem(child, item, children, flyout, contract, chrome);

        item.AddHandler(
            InputElement.KeyDownEvent,
            (_, args) => HandleMenuItemKey(flyout, contract, item, parent, siblings, args),
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
            handledEventsToo: true);
    }

    private static Style CreatePopupPresenterStyle(
        RibbonPopupChromeMetrics chrome,
        AvaloniaRibbonPalette palette) => new(x => x.OfType<MenuFlyoutPresenter>().Class(PopupChromeClass))
    {
        Setters =
        {
            new Setter(TemplatedControl.BackgroundProperty, palette.SurfaceBrush),
            new Setter(TemplatedControl.BorderBrushProperty, palette.DividerBrush),
            new Setter(TemplatedControl.MinWidthProperty, chrome.MinWidth),
            new Setter(TemplatedControl.MaxWidthProperty, chrome.MaxWidth),
            new Setter(TemplatedControl.PaddingProperty, ToThickness(chrome.PopupPadding)),
            new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(chrome.BorderThickness)),
            // WPF: MainWindowResources.xaml <Style TargetType="MenuItem"> FontSize=12 (Fluent: 14).
            // Submenu items inherit it through their parent MenuItem.
            new Setter(TemplatedControl.FontSizeProperty, 12d),
        },
    };

    private static Style CreatePopupPresenterBorderStyle(
        RibbonPopupChromeMetrics chrome,
        AvaloniaRibbonPalette palette) => new(x => x.OfType<MenuFlyoutPresenter>().Class(PopupChromeClass).Template().OfType<Border>())
    {
        Setters =
        {
            new Setter(Border.BackgroundProperty, palette.SurfaceBrush),
            new Setter(Border.BorderBrushProperty, palette.DividerBrush),
            new Setter(Border.BorderThicknessProperty, new Thickness(chrome.BorderThickness)),
            new Setter(Border.CornerRadiusProperty, new CornerRadius(chrome.CornerRadius)),
            new Setter(Border.BoxShadowProperty, new BoxShadows(new BoxShadow
            {
                OffsetX = 0,
                OffsetY = chrome.ShadowDepth,
                Blur = chrome.ShadowBlurRadius,
                Color = Color.FromArgb((byte)(chrome.ShadowOpacity * 255), 0, 0, 0),
            })),
        },
    };

    private static Style CreateSubmenuPopupPlacementStyle(
        RibbonPopupInteractionContract contract) => new(x => x.OfType<MenuItem>().Class(SubmenuPlacementClass).Template().OfType<Popup>())
    {
        Setters =
        {
            // Top edge level with the parent item, as the WPF adapter's PlanSubmenu (y = anchor.Y)
            // places it. PlacementMode.Right centres the popup on the item, which lifts a short
            // submenu a row above its parent.
            new Setter(Popup.PlacementProperty, PlacementMode.RightEdgeAlignedTop),
            new Setter(
                Popup.PlacementConstraintAdjustmentProperty,
                contract.Submenu.RepositionAtScreenEdge
                    ? PopupPositionerConstraintAdjustment.FlipX | PopupPositionerConstraintAdjustment.SlideY
                    : PopupPositionerConstraintAdjustment.None),
            new Setter(Popup.HorizontalOffsetProperty, contract.Submenu.AnchorGap),
        },
    };

    // The Fluent MenuItem template hosts its submenu in an unnamed Border inside PART_Popup that
    // takes OverlayCornerRadius (8px), so a ribbon submenu came up
    // rounded next to its square first-level popup. Give it the first-level chrome.
    private static Style CreateSubmenuPopupBorderStyle(
        RibbonPopupChromeMetrics chrome,
        AvaloniaRibbonPalette palette) => new(x => x.OfType<MenuItem>().Class(SubmenuPlacementClass).Template().OfType<Popup>().Child().OfType<Border>())
    {
        Setters =
        {
            new Setter(Border.BackgroundProperty, palette.SurfaceBrush),
            new Setter(Border.BorderBrushProperty, palette.DividerBrush),
            new Setter(Border.BorderThicknessProperty, new Thickness(chrome.Submenu.BorderThickness)),
            new Setter(Border.CornerRadiusProperty, new CornerRadius(chrome.CornerRadius)),
            // Padding stays on the theme's flyout padding, which is what the first-level popup
            // border renders with, so both levels inset their items identically.
        },
    };

    // WPF menus are square at every level (MainWindowResources.xaml ContextMenu template and the
    // system MenuItem submenu). Fluent rounds context menus, menu flyouts and every submenu popup
    // with OverlayCornerRadius, which the app-wide ControlCornerRadius override does not reach.
    private static IReadOnlyList<Style> CreateSquareMenuPopupStyles() =>
    [
        new Style(x => x.Is<ContextMenu>())
        {
            Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(0)) },
        },
        new Style(x => x.Is<MenuFlyoutPresenter>())
        {
            Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(0)) },
        },
        new Style(x => x.Is<MenuItem>().Template().OfType<Popup>().Child().OfType<Border>())
        {
            Setters = { new Setter(Border.CornerRadiusProperty, new CornerRadius(0)) },
        },
    ];

    private static Thickness ToThickness(RibbonPopupInsets insets) =>
        new(insets.Left, insets.Top, insets.Right, insets.Bottom);


    private static void HandleMenuItemKey(
        MenuFlyout flyout,
        RibbonPopupInteractionContract contract,
        MenuItem currentItem,
        MenuItem? parent,
        IReadOnlyList<MenuItem> siblings,
        KeyEventArgs args)
    {
        if (args.Handled || !ReferenceEquals(args.Source, currentItem))
            return;

        var children = currentItem.Items.OfType<MenuItem>().ToArray();
        var key = args.Key switch
        {
            Key.Escape => RibbonPopupKeyboardKey.Escape,
            Key.Left => RibbonPopupKeyboardKey.Left,
            Key.Right => RibbonPopupKeyboardKey.Right,
            Key.Up => RibbonPopupKeyboardKey.Up,
            Key.Down => RibbonPopupKeyboardKey.Down,
            Key.Home => RibbonPopupKeyboardKey.Home,
            Key.End => RibbonPopupKeyboardKey.End,
            _ => (RibbonPopupKeyboardKey?)null,
        };

        if (key is null)
            return;

        var currentIndex = -1;
        for (var siblingIndex = 0; siblingIndex < siblings.Count; siblingIndex++)
        {
            if (ReferenceEquals(siblings[siblingIndex], currentItem))
            {
                currentIndex = siblingIndex;
                break;
            }
        }

        var states = siblings
            .Select(item => new RibbonPopupFocusItem(item.Focusable, item.IsEnabled))
            .ToArray();
        var decision = RibbonPopupInteractionPlanner.PlanKey(
            key.Value,
            states,
            currentIndex,
            children.Length > 0,
            parent is not null,
            contract);
        switch (decision.Action)
        {
            case RibbonPopupKeyboardAction.OpenSubmenu:
                currentItem.IsSubMenuOpen = true;
                FocusFirstEnabledChild(currentItem, children, contract);
                args.Handled = true;
                return;
            case RibbonPopupKeyboardAction.CloseSubmenu when parent is not null:
                parent.IsSubMenuOpen = false;
                if (contract.Submenu.RestoreFocusToParentOnClose)
                    AvaloniaMenuFocusRestorer.RestoreToParentAfterSubmenuClose(
                        parent,
                        currentItem,
                        () => flyout.IsOpen);
                args.Handled = true;
                return;
            case RibbonPopupKeyboardAction.ClosePopup:
                flyout.Hide();
                args.Handled = true;
                return;
            case RibbonPopupKeyboardAction.FocusItem when decision.TargetIndex >= 0:
                siblings[decision.TargetIndex].Focus(NavigationMethod.Directional);
                args.Handled = true;
                return;
        }
    }

    private static void FocusFirstEnabledChild(
        MenuItem parent,
        IReadOnlyList<MenuItem> children,
        RibbonPopupInteractionContract contract)
    {
        if (!contract.Submenu.FocusFirstEnabledItemOnOpen)
            return;

        var states = children
            .Select(child => new RibbonPopupFocusItem(child.Focusable, child.IsEnabled))
            .ToArray();
        var index = RibbonPopupInteractionPlanner.FindFirstFocusableItem(states);
        if (index < 0)
            return;

        Dispatcher.UIThread.Post(
            () =>
            {
                if (parent.IsSubMenuOpen)
                    TopLevel.GetTopLevel(parent)?.FocusManager?.Focus(children[index], NavigationMethod.Directional);
            },
            DispatcherPriority.Input);
    }

    private sealed class AvaloniaRibbonAdaptivePanel : Panel
    {
        private const double GroupSpacing = 6;

        public bool EnableIntermediateGroupPresentations { get; init; }

        public IReadOnlyList<RibbonScalingStep>? ScalingPolicy { get; init; }

        protected override Size MeasureOverride(Size availableSize)
        {
            var children = Children.ToList();
            var hosts = children.OfType<AvaloniaRibbonGroupHost>().ToList();
            var infinite = new Size(double.PositiveInfinity, availableSize.Height);
            var spacing = GroupSpacing * Math.Max(0, children.Count - 1);

            if (EnableIntermediateGroupPresentations)
                return MeasureWithIntermediatePresentations(children, hosts, infinite, availableSize, spacing, ScalingPolicy);

            foreach (var child in children)
                child.Measure(infinite);

            foreach (var host in hosts)
            {
                if (!host.Collapsed && host.DesiredSize.Width > host.FullWidth)
                    host.FullWidth = host.DesiredSize.Width;
                else if (host.FullWidth <= 0)
                    host.FullWidth = host.DesiredSize.Width;
            }

            var nonHostWidth = children
                .Where(child => child is not AvaloniaRibbonGroupHost)
                .Sum(child => child.DesiredSize.Width);
            var available = double.IsInfinity(availableSize.Width) ? double.MaxValue : availableSize.Width;
            var decisions = RibbonAdaptiveCollapsePolicy.Plan(
                available,
                hosts
                    .Select(host => new RibbonAdaptiveCollapseGroup(
                        host.GroupId,
                        host.FullWidth,
                        AvaloniaRibbonGroupHost.CollapsedWidth,
                        host.Priority))
                    .ToList(),
                fixedChromeWidth: nonHostWidth + spacing);

            for (var index = 0; index < hosts.Count; index++)
                hosts[index].Collapsed = decisions[index].IsCollapsed;

            foreach (var child in children)
                child.Measure(infinite);

            var width = children.Sum(child => child.DesiredSize.Width) + spacing;
            var height = children.Count > 0 ? children.Max(child => child.DesiredSize.Height) : 0;
            return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, available), height);
        }

        private static Size MeasureWithIntermediatePresentations(
            IReadOnlyList<Control> children,
            IReadOnlyList<AvaloniaRibbonGroupHost> hosts,
            Size infinite,
            Size availableSize,
            double spacing,
            IReadOnlyList<RibbonScalingStep>? scalingPolicy)
        {
            var available = double.IsInfinity(availableSize.Width) ? double.MaxValue : availableSize.Width;
            var nonHostWidth = children
                .Where(child => child is not AvaloniaRibbonGroupHost)
                .Sum(child =>
                {
                    child.Measure(infinite);
                    return child.DesiredSize.Width;
                });
            var orderedHosts = hosts
                .Select((host, index) => new { Host = host, Index = index })
                .OrderByDescending(entry => entry.Host.Priority)
                .ThenBy(entry => entry.Index)
                .Select(entry => entry.Host)
                .ToList();

            // Each retry records a real width for at least one group form, so this settles quickly; a group
            // has at most three forms with contents.
            for (var attempt = 0; attempt <= hosts.Count * 3; attempt++)
            {
                if (PlanGroups(orderedHosts, infinite, available, nonHostWidth + spacing, scalingPolicy))
                    break;
            }

            foreach (var child in children)
                child.Measure(infinite);

            var width = children.Sum(child => child.DesiredSize.Width) + spacing;
            var height = children.Count > 0 ? children.Max(child => child.DesiredSize.Height) : 0;
            return new Size(double.IsInfinity(availableSize.Width) ? width : Math.Min(width, available), height);
        }

        /// <summary>Lays the groups out once; returns false when a shown group turned out wider than planned.</summary>
        private static bool PlanGroups(
            IReadOnlyList<AvaloniaRibbonGroupHost> orderedHosts,
            Size infinite,
            double available,
            double fixedChromeWidth,
            IReadOnlyList<RibbonScalingStep>? scalingPolicy)
        {
            foreach (var host in orderedHosts)
                host.FullWidth = host.MeasureWidth(RibbonAdaptiveGroupState.Full, infinite, available);

            var groups = orderedHosts
                .Select(host => new RibbonAdaptiveGroup(
                    host.GroupId,
                    host.FullWidth,
                    host.MeasureWidth(RibbonAdaptiveGroupState.SmallWithLabels, infinite, available),
                    host.MeasureWidth(RibbonAdaptiveGroupState.IconOnly, infinite, available),
                    AvaloniaRibbonGroupHost.CollapsedWidth,
                    host.GroupId))
                .ToList();
            var states = RibbonAdaptiveLayoutPlanner.Plan(
                available,
                groups,
                fixedChromeWidth: fixedChromeWidth,
                scalingPolicy: scalingPolicy);
            var fits = true;
            for (var index = 0; index < orderedHosts.Count; index++)
            {
                orderedHosts[index].LayoutState = states[index];
                var hostWidth = states[index] switch
                {
                    RibbonAdaptiveGroupState.SmallWithLabels => groups[index].SmallWithLabelsWidth,
                    RibbonAdaptiveGroupState.IconOnly => groups[index].IconOnlyWidth,
                    RibbonAdaptiveGroupState.Collapsed => groups[index].CollapsedWidth,
                    _ => groups[index].FullWidth,
                };
                if (orderedHosts[index].NeedsMoreThan(hostWidth, infinite))
                    fits = false;
                orderedHosts[index].SetAdaptiveWidth(hostWidth);
            }

            return fits;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double x = 0;
            foreach (var child in Children)
            {
                var width = child.DesiredSize.Width;
                child.Arrange(new Rect(x, 0, width, finalSize.Height));
                x += width + GroupSpacing;
            }

            return finalSize;
        }
    }
}
