namespace Free.Shared.Ribbon;

/// <summary>Optional first-frame width estimates per size variant, used before the renderer measures.</summary>
public sealed record RibbonWidthHints(
    double FullWidth,
    double SmallWithLabelsWidth,
    double IconOnlyWidth,
    double CollapsedWidth);

public sealed record RibbonGroupSizing(
    IReadOnlyList<RibbonAdaptiveGroupState> SupportedVariants,
    RibbonWidthHints? Hints = null,
    bool EnableCompactPresentation = false,
    bool CompactControlsAsIcons = false,
    double? CompactPresentationMaximumWidth = null,
    double? CompactPresentationMinimumWidth = null,
    int? MaximumRowsPerColumn = null)
{
    /// <summary>
    /// Office keeps a group's large buttons (Paste, Sort &amp; Filter, Find &amp; Select) large while it
    /// reduces the group's smaller commands to icons. When set, the icon-compact
    /// <see cref="RibbonAdaptiveGroupState.SmallWithLabels"/> form and <see cref="RibbonAdaptiveGroupState.IconOnly"/>
    /// keep <see cref="RibbonCommandLayoutKind.Large"/> controls large.
    /// </summary>
    public bool KeepLargeControlsWhenCompact { get; init; }

    /// <summary>Opt-in Office-style command compaction before a group becomes overflow-only.</summary>
    public static readonly RibbonGroupSizing OfficeAdaptive = new(new[]
    {
        RibbonAdaptiveGroupState.Full,
        RibbonAdaptiveGroupState.SmallWithLabels,
        RibbonAdaptiveGroupState.Collapsed
    }, EnableCompactPresentation: true);

    /// <summary>Opt-in adaptive form that uses direct command icons where long compact captions would crop.</summary>
    public static readonly RibbonGroupSizing OfficeIconAdaptive = new(new[]
    {
        RibbonAdaptiveGroupState.Full,
        RibbonAdaptiveGroupState.SmallWithLabels,
        RibbonAdaptiveGroupState.Collapsed
    }, EnableCompactPresentation: true, CompactControlsAsIcons: true);

    // Keep this model default broad for renderer-neutral planning. Renderers that historically exposed
    // only a full and collapsed group preserve that behavior until a definition opts in explicitly.
    public static readonly RibbonGroupSizing Default = new(new[]
    {
        RibbonAdaptiveGroupState.Full,
        RibbonAdaptiveGroupState.SmallWithLabels,
        RibbonAdaptiveGroupState.IconOnly,
        RibbonAdaptiveGroupState.Collapsed
    });
}

public sealed record RibbonGroup(
    string Id,
    string Header,
    string? KeyTip,
    int Priority,
    IReadOnlyList<RibbonControl> Controls,
    RibbonGroupSizing Sizing)
{
    /// <summary>
    /// Optional Office-style dialog launcher shown beside the group label in full ribbon layouts.
    /// It remains outside <see cref="Controls"/> to preserve the expanded command layout. The
    /// collapsed overflow projects it as a final command when that command is not already present.
    /// </summary>
    public RibbonGroupLauncher? Launcher { get; init; }

    /// <summary>
    /// Optional authored key tip for the group's collapsed overflow button. Office uses a Z prefix
    /// (Excel Home: ZL Clipboard, ZF Font, ZA Alignment, ZN Number, ZC Cells, ZE Editing) so it never
    /// shadows the key tips of the commands inside the group. When absent, renderers derive one from
    /// the header.
    /// </summary>
    public string? CollapsedKeyTip { get; init; }

    /// <summary>
    /// Optional reflowed layouts for reduced states. Office does not only shrink a group's commands; it
    /// also rearranges them, e.g. Excel's compact Font group moves Borders, Fill Color and Font Color to
    /// a third row and its compact Number group splits the decimal buttons onto their own row. A state
    /// without an arrangement keeps the authored <see cref="Controls"/> order.
    /// </summary>
    public IReadOnlyList<RibbonGroupArrangement>? Arrangements { get; init; }
}

/// <summary>
/// The rows a group shows in one adaptive state, each row listing command ids
/// (<see cref="RibbonControl.CommandId"/>) left to right.
/// </summary>
public sealed record RibbonGroupArrangement(
    RibbonAdaptiveGroupState State,
    IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>Command and accessible tooltip metadata for a ribbon group's dialog launcher.</summary>
public sealed record RibbonGroupLauncher(
    RibbonCommandId CommandId,
    string TooltipTitle,
    string? TooltipDescription = null,
    string? KeyTip = null);
