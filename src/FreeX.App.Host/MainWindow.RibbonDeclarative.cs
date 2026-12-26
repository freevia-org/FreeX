using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Free.Shared.Ribbon;
using Free.Shared.Ribbon.Wpf;

using FreeX.App.Presentation.PageLayout;
using FreeX.App.Services;

namespace FreeX.App.Host;

public partial class MainWindow
{
    /// <summary>
    /// The Home ▸ Borders menu icons built at ribbon materialization, tracked so the theme-backed
    /// "Accent n" swatches can be repainted when the workbook theme changes
    /// (freex-border-accent-swatch-F1).
    /// </summary>
    private readonly List<BorderMenuIcon> _homeBorderMenuIcons = [];

    /// <summary>
    /// Installs the declarative <see cref="FreeXRibbonDefinition"/> through the shared WPF renderer.
    /// Tab shells, commands, keytips, and adaptive policy all come from the shared definition before
    /// workbook and option state is applied.
    /// </summary>
    private void TryApplyDeclarativeRibbon()
    {
        if (RibbonTabs is null)
            return;

        try
        {
            var definition = FreeXRibbonCompositionPlanner.Compose(FreeXRibbon.Build(), UiText.Get, FreeX.App.Localization.EnglishUiTextLocalizer.Localize);
            BuildRibbonTabShells(definition);

            // Hidden backplane controls (MainWindow.RibbonBackplane.g.cs) hold state and serve as the
            // fallback sender for handlers. Definition commands bind directly to typed delegates; the
            // control bridge remains only for non-definition backplane commands.
            InitializeRibbonControlBackplane();
            var originals = RibbonBackplaneControls;
            var registry = BuildNativeRibbonRegistry();
            RefreshCalculationModeRibbonStates();
            foreach (var (name, control) in originals)
            {
                if (!registry.TryGet(name, out _))
                    registry.Register(name, new WpfControlRibbonCommand(control));
            }

            foreach (var item in RibbonTabs.Items)
            {
                if (item is not TabItem tabItem)
                    continue;
                if (!RibbonMetadata.TryGetCatalogId(tabItem, out var catalogId))
                    continue;
                if (definition.FindTab(catalogId) is not { } definitionTab)
                    continue;

                if (definitionTab.Groups.Count == 0)
                    continue;

                var content = Free.Shared.Ribbon.Wpf.RibbonWpfRenderer.BuildTabContent(
                    definitionTab,
                    this,
                    registry,
                    _ribbonState,
                    RibbonWpfRendererOptions.FreeXHost);

                // The Home tab keeps the HomeRibbonPanel backplane in its rendered subtree so commands
                // injected into it at runtime (Excel add-ins / tests) still surface as keytip candidates.
                // It carries no laid-out children normally, so it does not affect the visual ribbon.
                if (string.Equals(catalogId, "HomeTab", StringComparison.Ordinal) &&
                    HomeRibbonPanel.Parent is null && content is Border { Child: Panel rootPanel })
                {
                    rootPanel.Children.Add(HomeRibbonPanel);
                }

                tabItem.Content = content;
                WireDeclarativeDropdownZones(content);
            }

            // Toggle/combo/enablement state now flows from the neutral RibbonStateStore to the rendered
            // controls (bound in RibbonWpfRenderer), so there is no hidden control to mirror. We still
            // capture the rendered controls by command name so the host can (a) share imperatively-built
            // context menus (e.g. the Shapes gallery) and (b) update per-control help text/labels that
            // are not part of RibbonCommandState.
            var renderedByName = CollectControlsByName();
            _renderedRibbonControls = renderedByName;
            AttachFillColorGallery(renderedByName);
            WireDeclarativeStateSync(originals, renderedByName);
            // The Insert Shapes gallery menu is built imperatively (InitializeInsertShapeGalleryContextMenu)
            // before the ribbon exists, so attach it to the now-rendered "Shapes" button here.
            AttachInsertShapeGalleryContextMenu();
            // The Format as Table / Table Styles galleries are likewise populated imperatively
            // (PopulateFormatTableGalleryMenu / PopulateTableDesignStyleGalleryMenu, which may run before
            // the ribbon exists), so attach them to the now-rendered gallery buttons; their click handlers
            // (FormatTableBtn_Click / TableDesignStylesBtn_Click) open the attached menu.
            AttachFormatTableGalleryContextMenu();
            AttachTableDesignStyleGalleryContextMenu();
            // The gallery buttons (Shapes / Format as Table / Table Styles) only get their ContextMenu in
            // the Attach* calls above, after the per-tab pass ran — wire the dropdown split zone for them now.
            foreach (var item in RibbonTabs.Items)
            {
                if (item is TabItem { Content: DependencyObject tabContent })
                    WireDeclarativeDropdownZones(tabContent);
            }
            RepointBackplaneNamesToRenderedControls(renderedByName);
            WireRenderedMenuOpenedHandlers(renderedByName);
            WireRenderedFormatPainterDoubleClick(renderedByName);
            PopulateAndWireRenderedHomeCombos(renderedByName);
            PopulateAndWireRenderedPageLayoutCombos(renderedByName);
            ApplyRenderedHomeBorderMenuIcons(renderedByName);
            _fullRenderedRibbonControls = renderedByName;
            HookRibbonGroupPresentationChanges();
        }
        catch (Exception ex)
        {
            // Ribbon materialization must not take down the rest of the workbook shell.
            System.Diagnostics.Debug.WriteLine($"Declarative ribbon swap failed: {ex}");
        }
    }

    private readonly Dictionary<string, TabItem> _ribbonTabsByCatalogId =
        new(StringComparer.Ordinal);

    private void BuildRibbonTabShells(RibbonDefinition definition)
    {
        var selectedCatalogId = RibbonTabs.SelectedItem is DependencyObject selected &&
                                RibbonMetadata.TryGetCatalogId(selected, out var selectedId)
            ? selectedId
            : FreeXRibbonTabIds.Home;

        _suppressRibbonSelectionChangedNormalization = true;
        try
        {
            RibbonTabs.Items.Clear();
            _ribbonTabsByCatalogId.Clear();

            foreach (var tab in definition.Tabs)
            {
                var item = new TabItem
                {
                    Header = tab.Header,
                    Visibility = tab.IsContextual ? Visibility.Collapsed : Visibility.Visible,
                };
                RibbonMetadata.SetCatalogId(item, tab.Id);
                RibbonTooltip.SetKeyTip(item, tab.KeyTip ?? string.Empty);
                RibbonTabs.Items.Add(item);
                _ribbonTabsByCatalogId.Add(tab.Id, item);
            }

            RibbonTabs.SelectedItem = FindRibbonTabByCatalogId(selectedCatalogId) ??
                                      FindRibbonTabByCatalogId(FreeXRibbonTabIds.Home);
        }
        finally
        {
            _suppressRibbonSelectionChangedNormalization = false;
        }
    }

    private TabItem? FindRibbonTabByCatalogId(string catalogId) =>
        _ribbonTabsByCatalogId.GetValueOrDefault(catalogId);

    private void ApplyRenderedHomeBorderMenuIcons(
        IReadOnlyDictionary<string, Control> renderedByName,
        bool replaceExisting = true)
    {
        if (replaceExisting)
            _homeBorderMenuIcons.Clear();
        if (!renderedByName.TryGetValue("Borders", out var borders) || borders.ContextMenu is not { } menu)
            return;

        foreach (var item in EnumerateMenuItems(menu.Items))
        {
            if (RibbonMetadata.TryGetCommandName(item, out var commandId) &&
                BorderMenuIconCatalog.TryGetKind(commandId, out var kind))
            {
                var icon = new BorderMenuIcon { Kind = kind, Theme = _workbook.Theme };
                item.Icon = icon;
                _homeBorderMenuIcons.Add(icon);
            }
        }
    }

    /// <summary>
    /// freex-border-accent-swatch-F1: the "Accent n" Line Color swatches are painted from the workbook
    /// theme, so they must be repainted when the theme changes. The icons are built once at ribbon
    /// materialization, so they are tracked here and refreshed from <c>RefreshViewport</c> alongside
    /// <c>SheetGrid.WorkbookTheme</c>, which is the shell's existing theme-propagation point.
    /// </summary>
    private void RefreshHomeBorderMenuIconTheme()
    {
        foreach (var icon in _homeBorderMenuIcons)
            icon.Theme = _workbook.Theme;
    }

    private static IEnumerable<MenuItem> EnumerateMenuItems(ItemCollection items)
    {
        foreach (var item in items.OfType<MenuItem>())
        {
            yield return item;
            foreach (var child in EnumerateMenuItems(item.Items))
                yield return child;
        }
    }

    private TabItem? FileTab => FindRibbonTabByCatalogId(FreeXRibbonTabIds.File);
    private TabItem? ShapeFormatTab => FindRibbonTabByCatalogId(FreeXRibbonTabIds.ShapeFormat);
    private TabItem? PictureFormatTab => FindRibbonTabByCatalogId(FreeXRibbonTabIds.PictureFormat);
    private TabItem? ChartDesignTab => FindRibbonTabByCatalogId(FreeXRibbonTabIds.ChartDesign);
    private TabItem? ChartFormatTab => FindRibbonTabByCatalogId(FreeXRibbonTabIds.ChartFormat);
    private TabItem? TableDesignTab => FindRibbonTabByCatalogId(FreeXRibbonTabIds.TableDesign);
    private TabItem? PivotTableAnalyzeTab => FindRibbonTabByCatalogId(FreeXRibbonTabIds.PivotTableAnalyze);
    private TabItem? PivotTableDesignTab => FindRibbonTabByCatalogId(FreeXRibbonTabIds.PivotTableDesign);

    /// <summary>
    /// Attaches the Excel-style split-button dropdown zone (hover highlight + click-zone handler) to every
    /// rendered menu button in a tab. The renderer already gives menu buttons a ContextMenu and a tagged
    /// dropdown chevron; this wires the same runtime zone treatment the XAML ribbon used, directly on the
    /// rendered controls so it does not depend on the static-surface normalization pass. The Ensure* calls
    /// are idempotent (guarded by attached flags) and the highlight recomputes lazily on hover/resize.
    /// </summary>
    private void WireDeclarativeDropdownZones(DependencyObject content)
    {
        foreach (var button in EnumerateLogicalDescendants(content)
                     .Concat(EnumerateVisualDescendants(content))
                     .OfType<ButtonBase>()
                     .Distinct())
        {
            if (RibbonMetadata.IsCollapsedGroupButton(button) ||
                (button.ContextMenu is null && !RibbonMetadata.IsDropdownMenuButton(button)))
                continue;

            EnsureRibbonDropdownChevron(button);
            if (IsDedicatedRibbonSplitDropdownButton(button))
                continue;

            EnsureRibbonDropdownZoneHandler(button);
            EnsureRibbonDropdownZoneHighlight(button);
        }
    }

    /// <summary>
    /// Builds the native command registry from the generated typed delegate catalog, so command
    /// execution does not depend on reflection or the XAML control tree.
    /// </summary>
    private RibbonCommandRegistry BuildNativeRibbonRegistry()
    {
        var registry = new RibbonCommandRegistry();
        foreach (var (commandId, binding) in FreeXRibbonHandlers)
            registry.Register(commandId, new WpfDelegateRibbonCommand(
                this,
                binding.Handler,
                RibbonBackplaneControls.GetValueOrDefault(commandId)));

        return registry;
    }

    private sealed class WpfDelegateRibbonCommand(
        MainWindow owner,
        Action<MainWindow, object, RoutedEventArgs> handler,
        object? fallbackSender) : IRibbonCommand
    {
        public void Execute(RibbonCommandContext context)
        {
            var sender = (context.Parameters.TryGetValue(
                    Free.Shared.Ribbon.Wpf.RibbonWpfRenderer.SenderKey,
                    out var value)
                    ? value
                    : null)
                ?? fallbackSender
                ?? owner;

            try
            {
                // A RoutedEventArgs needs its RoutedEvent before a handler may set Handled; a bare
                // one threw from every handler that does (Fill Color, Font Color), so the command
                // silently did nothing.
                handler(owner, sender, new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, sender));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ribbon command delegate threw: {ex}");
                Serilog.Log.Warning(ex, "Ribbon command {Handler} threw", handler.Method.Name);
            }
        }
    }

    /// <summary>Maps each ribbon control (and menu item) to the first instance found, keyed by CommandName.</summary>
    private Dictionary<string, Control> CollectControlsByName()
    {
        var map = new Dictionary<string, Control>(StringComparer.Ordinal);
        foreach (var item in RibbonTabs!.Items)
        {
            if (item is not TabItem { Content: DependencyObject content })
                continue;

            foreach (var element in EnumerateLogicalTree(content))
            {
                if (element is Control control &&
                    RibbonMetadata.TryGetCommandName(control, out var name) &&
                    !map.ContainsKey(name))
                {
                    map[name] = control;
                }
            }
        }

        return map;
    }

    /// <summary>Rendered ribbon controls keyed by command name, captured at swap time. Used to share
    /// imperatively-built context menus and to update per-control help text/labels that are not part
    /// of the neutral <see cref="RibbonCommandState"/>.</summary>
    private IReadOnlyDictionary<string, Control> _renderedRibbonControls =
        new Dictionary<string, Control>(StringComparer.Ordinal);

    /// <summary>Returns the visible rendered ribbon control for a command name, if the declarative
    /// ribbon has been built.</summary>
    private Control? FindRenderedRibbonControl(string commandName) =>
        _renderedRibbonControls.TryGetValue(commandName, out var control) ? control : null;

    /// <summary>
    /// Shares imperatively-built context menus from the legacy backplane buttons onto the rendered
    /// buttons. Toggle/combo/enablement state is no longer mirrored here — it flows from the
    /// <see cref="RibbonStateStore"/> to the rendered controls via the renderer's store binding.
    /// </summary>
    private static void WireDeclarativeStateSync(
        IReadOnlyDictionary<string, Control> originals,
        IReadOnlyDictionary<string, Control> rendered)
    {
        foreach (var (name, original) in originals)
        {
            if (!rendered.TryGetValue(name, out var target))
                continue;

            // Some ribbon buttons own a context menu that is built imperatively in code (e.g. the Draw
            // "Shapes" gallery in InitializeInsertShapeGalleryContextMenu), not from the declarative
            // menu model. Share that live menu onto the rendered button so a keytip opens the same
            // gallery (the keytip path resets PlacementTarget when it opens the menu).
            if (original is ButtonBase { ContextMenu: { } sourceMenu } &&
                target is ButtonBase targetButton && targetButton.ContextMenu is null)
            {
                targetButton.ContextMenu = sourceMenu;
            }
        }
    }

    /// <summary>
    /// Wires the on-open refresh for rendered dropdowns whose menu reflects live state (e.g. Arrange
    /// All check-marks the current window arrangement). The declarative menu model is static, so the
    /// host attaches the same Opened handler the original XAML used.
    /// </summary>
    private void WireRenderedMenuOpenedHandlers(IReadOnlyDictionary<string, Control> rendered)
    {
        if (rendered.TryGetValue("Arrange All", out var arrangeAll) &&
            arrangeAll is ButtonBase { ContextMenu: { } arrangeMenu })
        {
            arrangeMenu.Opened += ArrangeAllContextMenu_Opened;
        }
    }

    /// <summary>Rendered Format Painter buttons (full and compact presentations) whose double-click handler is attached.</summary>
    private readonly HashSet<ButtonBase> _wiredRenderedFormatPainterButtons = [];

    /// <summary>
    /// Attaches the persistent (double-click) capture handler to the *rendered* Format Painter button.
    /// The single-click path routes through the command binding (<see cref="FormatPainterBtn_Click"/> via
    /// the registry), but the double-click <see cref="FormatPainterBtn_PreviewMouseLeftButtonDown"/> handler
    /// — which arms persistent painter mode — is not part of the command model, so the XAML→declarative
    /// cutover dropped it. Re-attach it here by command name, mirroring how the original XAML button wired
    /// <c>PreviewMouseLeftButtonDown="FormatPainterBtn_PreviewMouseLeftButtonDown"</c>.
    /// </summary>
    private void WireRenderedFormatPainterDoubleClick(IReadOnlyDictionary<string, Control> rendered)
    {
        if (rendered.TryGetValue("Format Painter", out var control) &&
            control is ButtonBase formatPainterButton &&
            _wiredRenderedFormatPainterButtons.Add(formatPainterButton))
        {
            formatPainterButton.PreviewMouseLeftButtonDown += FormatPainterBtn_PreviewMouseLeftButtonDown;
        }
    }

    /// <summary>Rendered combos whose host commit handlers are attached. Tracked per control because a
    /// group's compact presentation renders its own copy of each combo.</summary>
    private readonly HashSet<ComboBox> _wiredRenderedRibbonCombos = [];

    /// <summary>
    /// Populates the three editable Home combos (Font, Font Size, Number Format) on the *rendered*
    /// declarative ribbon with their full item sources and wires their commit events to the existing
    /// host handlers. Selecting/typing now drives <see cref="ApplyStyleDiff"/> through the rendered
    /// control (its <c>sender</c>), so the combos are functional without any hidden backplane stub.
    /// </summary>
    private void PopulateAndWireRenderedHomeCombos(IReadOnlyDictionary<string, Control> rendered)
    {
        if (rendered.TryGetValue("Font", out var fontControl) && fontControl is ComboBox fontBox)
        {
            PopulateRenderedComboItems(fontBox, HomeFontFamilyNames);
            SetRenderedComboInitialSelection(fontBox,
                HomeFontFamilyNames.Contains("Calibri") ? "Calibri" : HomeFontFamilyNames.FirstOrDefault());
            if (_wiredRenderedRibbonCombos.Add(fontBox))
            {
                fontBox.SelectionChanged += FontNameBox_SelectionChanged;
                // handledEventsToo: an open drop-down (key tip FF) marks Enter handled before it bubbles here.
                fontBox.AddHandler(PreviewKeyDownEvent, new System.Windows.Input.KeyEventHandler(FontNameBox_KeyDown), handledEventsToo: true);
                fontBox.GotKeyboardFocus += FontCombo_GotKeyboardFocus;
                fontBox.LostKeyboardFocus += FontNameBox_LostKeyboardFocus;
            }
        }

        if (rendered.TryGetValue("Font Size", out var sizeControl) && sizeControl is ComboBox sizeBox)
        {
            PopulateRenderedComboItems(sizeBox, HomeFontSizeOptions);
            SetRenderedComboInitialSelection(sizeBox, "11");
            if (_wiredRenderedRibbonCombos.Add(sizeBox))
            {
                sizeBox.SelectionChanged += FontSizeBox_SelectionChanged;
                sizeBox.AddHandler(PreviewKeyDownEvent, new System.Windows.Input.KeyEventHandler(FontSizeBox_KeyDown), handledEventsToo: true);
                sizeBox.GotKeyboardFocus += FontCombo_GotKeyboardFocus;
                sizeBox.LostKeyboardFocus += FontSizeBox_LostKeyboardFocus;
            }
        }

        if (rendered.TryGetValue("Number Format", out var numberControl) && numberControl is ComboBox numberBox)
        {
            _suppressToolbarSync = true;
            try
            {
                numberBox.SelectedIndex = HomeNumberFormatDropdownPlanner.DefaultSelectionIndex;
            }
            finally
            {
                _suppressToolbarSync = false;
            }
            if (_wiredRenderedRibbonCombos.Add(numberBox))
            {
                numberBox.SelectionChanged += NumberFormatBox_SelectionChanged;
                _renderedNumberFormatCombos.Add(numberBox);
                if (!_numberFormatWindowKeyHandlerAttached)
                {
                    // At window level so it runs before the ribbon combo's own class key handling.
                    AddHandler(PreviewKeyDownEvent, new System.Windows.Input.KeyEventHandler(NumberFormatWindow_PreviewKeyDown), handledEventsToo: false);
                    _numberFormatWindowKeyHandlerAttached = true;
                }
            }
        }

    }

    /// <summary>
    /// Populates the three editable Page Layout Scale-to-Fit combos (Scale Width, Scale Height,
    /// Scale Percent) on the *rendered* declarative ribbon with their item sources and wires their
    /// commit events to the existing host handlers. Typing/selecting drives
    /// <see cref="ApplyPageLayoutScaleToFit"/> through the rendered control (its <c>sender</c>), so the
    /// combos are functional without any hidden backplane stub. After population the current sheet's
    /// scale values are synced into the rendered combos for the initial display.
    /// </summary>
    private void PopulateAndWireRenderedPageLayoutCombos(IReadOnlyDictionary<string, Control> rendered)
    {
        if (rendered.TryGetValue("Scale Width", out var widthControl) && widthControl is ComboBox widthBox)
        {
            if (_wiredRenderedRibbonCombos.Add(widthBox))
            {
                widthBox.SelectionChanged += PageLayoutScaleWidthBox_SelectionChanged;
                widthBox.AddHandler(
                    UIElement.KeyDownEvent,
                    new System.Windows.Input.KeyEventHandler(PageLayoutScaleWidthBox_KeyDown),
                    handledEventsToo: true);
                widthBox.LostKeyboardFocus += PageLayoutScaleWidthBox_LostKeyboardFocus;
            }
        }

        if (rendered.TryGetValue("Scale Height", out var heightControl) && heightControl is ComboBox heightBox)
        {
            if (_wiredRenderedRibbonCombos.Add(heightBox))
            {
                heightBox.SelectionChanged += PageLayoutScaleHeightBox_SelectionChanged;
                heightBox.AddHandler(
                    UIElement.KeyDownEvent,
                    new System.Windows.Input.KeyEventHandler(PageLayoutScaleHeightBox_KeyDown),
                    handledEventsToo: true);
                heightBox.LostKeyboardFocus += PageLayoutScaleHeightBox_LostKeyboardFocus;
            }
        }

        if (rendered.TryGetValue("Scale Percent", out var percentControl) && percentControl is ComboBox percentBox)
        {
            if (_wiredRenderedRibbonCombos.Add(percentBox))
            {
                percentBox.SelectionChanged += PageLayoutScalePercentBox_SelectionChanged;
                percentBox.AddHandler(
                    UIElement.KeyDownEvent,
                    new System.Windows.Input.KeyEventHandler(PageLayoutScalePercentBox_KeyDown),
                    handledEventsToo: true);
                percentBox.LostKeyboardFocus += PageLayoutScalePercentBox_LostKeyboardFocus;
            }
        }

        // The rendered combos now exist; push the current sheet's scale values into them for display.
        SyncPageLayoutScaleToFitControls(_workbook.GetSheet(_currentSheetId));
    }

    /// <summary>System font families (sorted), cached for the rendered Home Font combo.</summary>
    private static readonly System.Collections.Generic.IReadOnlyList<string> HomeFontFamilyNames =
        System.Windows.Media.Fonts.SystemFontFamilies
            .Select(f => f.Source)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>Default font-size choices for the rendered Home Font Size combo.</summary>
    private static readonly System.Collections.Generic.IReadOnlyList<string> HomeFontSizeOptions =
        new[] { "8", "9", "10", "11", "12", "14", "16", "18", "20", "24", "28", "36", "48", "72" };

    /// <summary>Replaces a rendered combo's declarative placeholder items with the full host source.</summary>
    private static void PopulateRenderedComboItems(
        ComboBox combo,
        System.Collections.Generic.IReadOnlyList<string> items)
    {
        combo.ItemsSource = null;
        combo.Items.Clear();
        foreach (var item in items)
            combo.Items.Add(item);
    }

    /// <summary>Sets a combo's initial selected item without raising the host commit handlers.</summary>
    private void SetRenderedComboInitialSelection(ComboBox combo, string? value)
    {
        if (value is null) return;
        _suppressToolbarSync = true;
        try
        {
            combo.SelectedItem = value;
            combo.Text = value;
        }
        finally
        {
            _suppressToolbarSync = false;
        }
    }

    /// <summary>
    /// Re-points each backplane control's original x:Name to the visible rendered control so that
    /// <see cref="FrameworkElement.FindName"/> resolves the on-screen control (e.g. opening
    /// NumberFormatBox's dropdown via keytip is observable). Handlers keep using the backplane C#
    /// fields directly, so their state holders are unaffected — only name-based lookups move.
    /// </summary>
    private void RepointBackplaneNamesToRenderedControls(IReadOnlyDictionary<string, Control> rendered)
    {
        foreach (var (commandName, xName) in RibbonBackplaneControlNames)
        {
            if (!rendered.TryGetValue(commandName, out var target))
                continue;

            // Unregister any prior binding (a stub-backed control, or none for commands whose stub
            // was retired) then point the x:Name at the visible rendered control. These are split so
            // that when no prior name is registered, UnregisterName throwing does not skip RegisterName.
            try { UnregisterName(xName); }
            catch (System.ArgumentException) { /* name was not registered (retired stub) — fine */ }

            try { RegisterName(xName, target); }
            catch (System.ArgumentException) { /* already registered to this target — fine */ }
        }
    }

    /// <summary>Rendered controls of every group's full presentation, keyed by command name.</summary>
    private IReadOnlyDictionary<string, Control> _fullRenderedRibbonControls =
        new Dictionary<string, Control>(StringComparer.Ordinal);

    /// <summary>Compact group presentations that already received the host wiring.</summary>
    private readonly HashSet<FrameworkElement> _wiredRibbonGroupPresentations = [];

    private bool _ribbonPresentationToolbarRefreshQueued;

    /// <summary>
    /// As the window narrows, a ribbon group swaps its full presentation for a compact one (Excel's
    /// icon-only Clipboard, the narrower Font combos, Editing's small buttons). The shared renderer
    /// builds that presentation fresh, so it carries none of the host wiring the full controls got at
    /// materialization: dropdown chevrons and split zones, the Font/Number combos' items and commit
    /// handlers, the imperatively-built gallery menus. Wire each compact presentation the first time
    /// it appears and point the name lookups at whichever presentation is on screen.
    /// </summary>
    private void HookRibbonGroupPresentationChanges()
    {
        foreach (var item in RibbonTabs!.Items)
        {
            if (item is not TabItem { Content: DependencyObject content })
                continue;

            foreach (var host in EnumerateLogicalTree(content).OfType<RibbonGroupHost>().ToList())
            {
                host.PresentationChanged -= RibbonGroupHost_PresentationChanged;
                host.PresentationChanged += RibbonGroupHost_PresentationChanged;
                if (host.LayoutState is not RibbonAdaptiveGroupState.Full)
                    RibbonGroupHost_PresentationChanged(host, EventArgs.Empty);
            }
        }
    }

    private void RibbonGroupHost_PresentationChanged(object? sender, EventArgs e)
    {
        if (sender is not RibbonGroupHost { Content: FrameworkElement presentation } host ||
            host.LayoutState == RibbonAdaptiveGroupState.Collapsed)
        {
            return;
        }

        var rendered = CollectControlsByName(presentation);
        if (host.LayoutState != RibbonAdaptiveGroupState.Full &&
            _wiredRibbonGroupPresentations.Add(presentation))
        {
            WireCompactRibbonGroupPresentation(presentation, rendered);
        }

        if (rendered.Count == 0)
            return;

        var current = new Dictionary<string, Control>(_renderedRibbonControls, StringComparer.Ordinal);
        foreach (var (name, control) in rendered)
            current[name] = control;
        _renderedRibbonControls = current;
        RepointBackplaneNamesToRenderedControls(rendered);
        QueueRibbonPresentationToolbarRefresh();
    }

    private void WireCompactRibbonGroupPresentation(
        FrameworkElement presentation,
        IReadOnlyDictionary<string, Control> rendered)
    {
        // Menus the host builds imperatively (Shapes, Format as Table, Table Styles galleries) live on
        // the full presentation's buttons; share them with the compact copies.
        foreach (var (name, control) in rendered)
        {
            if (control is ButtonBase { ContextMenu: null } button &&
                _fullRenderedRibbonControls.TryGetValue(name, out var full) &&
                full is ButtonBase { ContextMenu: { } fullMenu })
            {
                button.ContextMenu = fullMenu;
            }
        }

        WireDeclarativeDropdownZones(presentation);
        WireRenderedMenuOpenedHandlers(rendered);
        WireRenderedFormatPainterDoubleClick(rendered);
        PopulateAndWireRenderedHomeCombos(rendered);
        PopulateAndWireRenderedPageLayoutCombos(rendered);
        ApplyRenderedHomeBorderMenuIcons(rendered, replaceExisting: false);
    }

    // The swap happens during the ribbon panel's layout pass; re-sync the newly visible controls
    // (font name, size, number format) with the selection once that pass is done.
    private void QueueRibbonPresentationToolbarRefresh()
    {
        if (_ribbonPresentationToolbarRefreshQueued)
            return;

        _ribbonPresentationToolbarRefreshQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            _ribbonPresentationToolbarRefreshQueued = false;
            InvalidateToolbarVisualState();
            RefreshToolbarVisualState();
        });
    }

    private static Dictionary<string, Control> CollectControlsByName(DependencyObject root)
    {
        var map = new Dictionary<string, Control>(StringComparer.Ordinal);
        foreach (var element in EnumerateLogicalTree(root))
        {
            if (element is Control control &&
                RibbonMetadata.TryGetCommandName(control, out var name) &&
                !map.ContainsKey(name))
            {
                map[name] = control;
            }
        }

        return map;
    }

    private static IEnumerable<DependencyObject> EnumerateLogicalTree(DependencyObject root)
    {
        // A control's ContextMenu (its dropdown contents) is not always reached by GetChildren,
        // so descend into it explicitly to register the menu-item commands too.
        if (root is FrameworkElement { ContextMenu: { } contextMenu })
        {
            yield return contextMenu;
            foreach (var descendant in EnumerateLogicalTree(contextMenu))
                yield return descendant;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject node)
                continue;

            yield return node;
            foreach (var descendant in EnumerateLogicalTree(node))
                yield return descendant;
        }
    }

}
