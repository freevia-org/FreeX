namespace Free.Shared.Ribbon;

/// <summary>Fluent, type-safe construction of a <see cref="RibbonDefinition"/>.</summary>
public sealed class RibbonDefinitionBuilder
{
    private readonly List<RibbonTab> _tabs = new();

    public RibbonDefinitionBuilder Tab(string id, string header, string? keyTip, Action<RibbonTabBuilder> configure)
        => AddTab(id, header, keyTip, context: null, configure);

    public RibbonDefinitionBuilder ContextualTab(string id, string header, RibbonTabContext context, Action<RibbonTabBuilder> configure)
        => AddTab(id, header, context.KeyTip, context, configure);

    private RibbonDefinitionBuilder AddTab(string id, string header, string? keyTip, RibbonTabContext? context, Action<RibbonTabBuilder> configure)
    {
        var builder = new RibbonTabBuilder(id, header, keyTip, context);
        configure(builder);
        _tabs.Add(builder.Build());
        return this;
    }

    public RibbonDefinition Build() => new(_tabs.ToArray());
}

public sealed class RibbonTabBuilder
{
    private readonly string _id;
    private readonly string _header;
    private readonly string? _keyTip;
    private readonly RibbonTabContext? _context;
    private readonly List<RibbonGroup> _groups = new();
    private readonly List<RibbonScalingStep> _scalingPolicy = new();

    internal RibbonTabBuilder(string id, string header, string? keyTip, RibbonTabContext? context)
    {
        _id = id;
        _header = header;
        _keyTip = keyTip;
        _context = context;
    }

    public RibbonTabBuilder Group(string id, string header, string? keyTip, int priority, Action<RibbonGroupBuilder> configure)
    {
        var builder = new RibbonGroupBuilder(id, header, keyTip, priority);
        configure(builder);
        _groups.Add(builder.Build());
        return this;
    }

    /// <summary>Appends the next size reduction of this tab's scaling policy (applied in call order).</summary>
    public RibbonTabBuilder Scale(string groupId, RibbonAdaptiveGroupState state)
    {
        _scalingPolicy.Add(new RibbonScalingStep(groupId, state));
        return this;
    }

    internal RibbonTab Build() => new(_id, _header, _keyTip, _context, _groups.ToArray())
    {
        ScalingPolicy = _scalingPolicy.Count > 0 ? _scalingPolicy.ToArray() : null
    };
}

public sealed class RibbonGroupBuilder
{
    private readonly string _id;
    private readonly string _header;
    private readonly string? _keyTip;
    private readonly int _priority;
    private readonly List<RibbonControl> _controls = new();
    private RibbonGroupSizing _sizing = RibbonGroupSizing.Default;
    private RibbonGroupLauncher? _launcher;
    private string? _collapsedKeyTip;
    private List<RibbonGroupArrangement>? _arrangements;

    internal RibbonGroupBuilder(string id, string header, string? keyTip, int priority)
    {
        _id = id;
        _header = header;
        _keyTip = keyTip;
        _priority = priority;
    }

    public RibbonGroupBuilder Button(string commandId, string label, Func<RibbonButton, RibbonButton>? configure = null)
        => Add(new RibbonButton(commandId, label), configure);

    public RibbonGroupBuilder Toggle(string commandId, string label, Func<RibbonToggleButton, RibbonToggleButton>? configure = null)
        => Add(new RibbonToggleButton(commandId, label), configure);

    public RibbonGroupBuilder CheckBox(string commandId, string label, Func<RibbonCheckBox, RibbonCheckBox>? configure = null)
        => Add(new RibbonCheckBox(commandId, label), configure);

    public RibbonGroupBuilder ComboBox(string commandId, string label, Func<RibbonComboBox, RibbonComboBox>? configure = null)
        => Add(new RibbonComboBox(commandId, label), configure);

    public RibbonGroupBuilder SplitButton(string commandId, string label, RibbonMenu menu, Func<RibbonSplitButton, RibbonSplitButton>? configure = null)
        => Add(new RibbonSplitButton(commandId, label, menu), configure);

    public RibbonGroupBuilder SplitButton(
        string commandId,
        string label,
        Action<RibbonMenuBuilder> menu,
        Func<RibbonSplitButton, RibbonSplitButton>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(menu);
        var menuBuilder = new RibbonMenuBuilder();
        menu(menuBuilder);
        return SplitButton(commandId, label, menuBuilder.Build(), configure);
    }

    public RibbonGroupBuilder Dropdown(string commandId, string label, RibbonMenu menu, Func<RibbonDropdown, RibbonDropdown>? configure = null)
        => Add(new RibbonDropdown(commandId, label, menu), configure);

    public RibbonGroupBuilder Gallery(string commandId, string label, Func<RibbonGallery, RibbonGallery>? configure = null)
        => Add(new RibbonGallery(commandId, label), configure);

    public RibbonGroupBuilder Separator()
    {
        _controls.Add(new RibbonSeparator());
        return this;
    }

    public RibbonGroupBuilder RowBreak()
    {
        _controls.Add(new RibbonRowBreak());
        return this;
    }

    /// <summary>A large "hero" button: big icon, label below, optional dropdown (with optional menu contents).</summary>
    public RibbonGroupBuilder Large(string commandId, string label, RibbonCommandIconKind icon, string? keyTip = null, bool dropdown = false, Action<RibbonMenuBuilder>? menu = null, RibbonCommandIconAccent accent = RibbonCommandIconAccent.None)
        => AddSized(RibbonCommandLayoutKind.Large, commandId, label, icon, keyTip, dropdown, menu, accent);

    /// <summary>An icon-only button (no label), optionally a dropdown (with optional menu contents).</summary>
    public RibbonGroupBuilder Icon(string commandId, string label, RibbonCommandIconKind icon, string? keyTip = null, bool dropdown = false, Action<RibbonMenuBuilder>? menu = null, RibbonCommandIconAccent accent = RibbonCommandIconAccent.None)
        => AddSized(RibbonCommandLayoutKind.Small, commandId, label, icon, keyTip, dropdown, menu, accent);

    /// <summary>An icon-only button with a colour accent (e.g. green table glyphs).</summary>
    public RibbonGroupBuilder Icon(string commandId, string label, RibbonCommandIconKind icon, RibbonCommandIconAccent accent)
        => AddSized(RibbonCommandLayoutKind.Small, commandId, label, icon, keyTip: null, dropdown: false, menu: null, accent);

    /// <summary>A medium button: small icon with a label to the right, optional dropdown (with optional menu contents).</summary>
    public RibbonGroupBuilder Medium(string commandId, string label, RibbonCommandIconKind icon, string? keyTip = null, bool dropdown = false, Action<RibbonMenuBuilder>? menu = null, RibbonCommandIconAccent accent = RibbonCommandIconAccent.None)
        => AddSized(RibbonCommandLayoutKind.Medium, commandId, label, icon, keyTip, dropdown, menu, accent);

    /// <summary>An icon-only toggle button (no label).</summary>
    public RibbonGroupBuilder IconToggle(string commandId, string label, RibbonCommandIconKind icon, string? keyTip = null)
    {
        _controls.Add(new RibbonToggleButton(commandId, label) with
        {
            PreferredLayout = RibbonCommandLayoutKind.Small,
            Icon = new RibbonCommandIcon(icon),
            KeyTip = keyTip
        });
        return this;
    }

    /// <summary>A medium toggle button: small icon with a label to the right (labelled on/off command).</summary>
    public RibbonGroupBuilder MediumToggle(string commandId, string label, RibbonCommandIconKind icon, string? keyTip = null)
    {
        _controls.Add(new RibbonToggleButton(commandId, label) with
        {
            PreferredLayout = RibbonCommandLayoutKind.Medium,
            Icon = new RibbonCommandIcon(icon),
            KeyTip = keyTip
        });
        return this;
    }

    private RibbonGroupBuilder AddSized(RibbonCommandLayoutKind layout, string commandId, string label, RibbonCommandIconKind icon, string? keyTip, bool dropdown, Action<RibbonMenuBuilder>? menu, RibbonCommandIconAccent accent = RibbonCommandIconAccent.None)
    {
        RibbonMenu? builtMenu = null;
        if (menu is not null)
        {
            var mb = new RibbonMenuBuilder();
            menu(mb);
            builtMenu = mb.Build();
        }

        RibbonControl control = (dropdown || builtMenu is not null)
            ? new RibbonDropdown(commandId, label, builtMenu ?? RibbonMenu.Empty)
            : new RibbonButton(commandId, label);

        _controls.Add(control with
        {
            PreferredLayout = layout,
            Icon = new RibbonCommandIcon(icon, accent),
            KeyTip = keyTip
        });
        return this;
    }

    public RibbonGroupBuilder Sizing(RibbonGroupSizing sizing)
    {
        _sizing = sizing;
        return this;
    }

    /// <summary>Adds the compact Office-style dialog launcher beside this group's label.</summary>
    public RibbonGroupBuilder DialogLauncher(
        string commandId,
        string tooltipTitle,
        string? tooltipDescription = null,
        string? keyTip = null)
    {
        _launcher = new RibbonGroupLauncher(commandId, tooltipTitle, tooltipDescription, keyTip);
        return this;
    }

    private RibbonGroupBuilder Add<T>(T control, Func<T, T>? configure) where T : RibbonControl
    {
        _controls.Add(configure is null ? control : configure(control));
        return this;
    }

    /// <summary>The key tip the group's collapsed overflow button shows (Excel uses Z + a letter, e.g. ZN).</summary>
    public RibbonGroupBuilder CollapsedKeyTip(string keyTip)
    {
        _collapsedKeyTip = keyTip;
        return this;
    }

    /// <summary>
    /// Reflows the group's commands into these rows (command ids, left to right) in the given reduced
    /// state, as Office does when it compacts a group onto three rows.
    /// </summary>
    public RibbonGroupBuilder Arrange(RibbonAdaptiveGroupState state, params string[][] rows)
    {
        (_arrangements ??= []).Add(new RibbonGroupArrangement(state, rows.Select(row => (IReadOnlyList<string>)row).ToArray()));
        return this;
    }

    internal RibbonGroup Build() => new(_id, _header, _keyTip, _priority, _controls.ToArray(), _sizing)
    {
        Launcher = _launcher,
        CollapsedKeyTip = _collapsedKeyTip,
        Arrangements = _arrangements?.ToArray()
    };
}

/// <summary>Fluent construction of a dropdown's menu contents.</summary>
public sealed class RibbonMenuBuilder
{
    private readonly List<RibbonMenuItem> _items = new();

    public RibbonMenuBuilder Item(
        string commandId,
        string header,
        string? keyTip = null,
        string? gesture = null,
        bool? isChecked = null)
    {
        _items.Add(new RibbonMenuItem(header, new RibbonCommandId(commandId), keyTip, gesture)
        {
            IsChecked = isChecked,
        });
        return this;
    }

    public RibbonMenuBuilder Item(
        string commandId,
        string header,
        RibbonCommandIconKind icon,
        string? keyTip = null,
        string? gesture = null,
        RibbonCommandIconAccent accent = RibbonCommandIconAccent.None,
        bool? isChecked = null)
    {
        _items.Add(new RibbonMenuItem(
            header,
            new RibbonCommandId(commandId),
            keyTip,
            gesture,
            Icon: new RibbonCommandIcon(icon, accent))
        {
            IsChecked = isChecked,
        });
        return this;
    }

    /// <summary>Adds a submenu: a header item whose children are built by <paramref name="build"/>.</summary>
    public RibbonMenuBuilder Submenu(string header, string? keyTip, Action<RibbonMenuBuilder> build)
        => Submenu(header, keyTip, icon: null, build);

    public RibbonMenuBuilder Submenu(
        string header,
        string? keyTip,
        RibbonCommandIconKind icon,
        Action<RibbonMenuBuilder> build,
        RibbonCommandIconAccent accent = RibbonCommandIconAccent.None)
        => Submenu(header, keyTip, new RibbonCommandIcon(icon, accent), build);

    private RibbonMenuBuilder Submenu(
        string header,
        string? keyTip,
        RibbonCommandIcon? icon,
        Action<RibbonMenuBuilder> build)
    {
        var child = new RibbonMenuBuilder();
        build(child);
        _items.Add(new RibbonMenuItem(
            header,
            CommandId: null,
            KeyTip: keyTip,
            Children: child._items.ToArray(),
            Icon: icon));
        return this;
    }

    public RibbonMenuBuilder Separator()
    {
        _items.Add(RibbonMenuItem.Separator());
        return this;
    }

    internal RibbonMenu Build() => new(_items.ToArray());
}
