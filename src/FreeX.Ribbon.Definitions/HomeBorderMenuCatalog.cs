using Free.Shared.Ribbon;

namespace FreeX.Ribbon.Definitions;

public enum HomeBorderMenuSection
{
    Presets,
    Draw,
    LineColor,
    LineStyle,
    Actions,
}

public enum HomeBorderLineStyleKind
{
    Thin,
    Medium,
    Thick,
    Dashed,
    Dotted,
    Double,
}

public record HomeBorderMenuCatalogItem(
    string CommandId,
    string Header,
    string KeyTip,
    HomeBorderMenuSection Section);

public sealed record HomeBorderLineColorCatalogItem(
    string CommandId,
    string Header,
    string KeyTip,
    string HexColor)
    : HomeBorderMenuCatalogItem(CommandId, Header, KeyTip, HomeBorderMenuSection.LineColor);

public sealed record HomeBorderLineStyleCatalogItem(
    string CommandId,
    string Header,
    string KeyTip,
    HomeBorderLineStyleKind Style)
    : HomeBorderMenuCatalogItem(CommandId, Header, KeyTip, HomeBorderMenuSection.LineStyle);

/// <summary>
/// Authoritative typed catalog for the Home Borders split-button menu and popup evidence.
/// </summary>
public static class HomeBorderMenuCatalog
{
    // Key tips match desktop Excel's Borders menu (Alt, H, B, then O = Bottom, P = Top, S = Outside,
    // T = Thick Outside, ...). Inside Borders is FreeX-only and takes an unused letter.
    public static readonly IReadOnlyList<HomeBorderMenuCatalogItem> Presets =
    [
        Item("Bottom Border", "O", HomeBorderMenuSection.Presets),
        Item("Top Border", "P", HomeBorderMenuSection.Presets),
        Item("Left Border", "L", HomeBorderMenuSection.Presets),
        Item("Right Border", "R", HomeBorderMenuSection.Presets),
        Item("No Border", "N", HomeBorderMenuSection.Presets),
        Item("All Borders", "A", HomeBorderMenuSection.Presets),
        Item("Outside Borders", "S", HomeBorderMenuSection.Presets),
        Item("Inside Borders", "J", HomeBorderMenuSection.Presets),
        Item("Thick Outside Borders", "T", HomeBorderMenuSection.Presets),
        Item("Bottom Double Border", "B", HomeBorderMenuSection.Presets),
        Item("Thick Bottom Border", "H", HomeBorderMenuSection.Presets),
        Item("Top and Bottom Border", "D", HomeBorderMenuSection.Presets),
        Item("Top and Thick Bottom Border", "C", HomeBorderMenuSection.Presets),
        Item("Top and Double Bottom Border", "U", HomeBorderMenuSection.Presets),
    ];

    public static readonly IReadOnlyList<HomeBorderMenuCatalogItem> Draw =
    [
        Item("Draw Border", "W", HomeBorderMenuSection.Draw),
        Item("Draw Border Grid", "G", HomeBorderMenuSection.Draw),
        Item("Erase Border", "E", HomeBorderMenuSection.Draw),
    ];

    public static readonly IReadOnlyList<HomeBorderLineColorCatalogItem> LineColors =
    [
        new("Black", "Black", "K", "#000000"),
        new("Gray", "Gray", "G", "#808080"),
        // freex-border-accent-swatch-F1: these are the DEFAULT (Office theme) accents, matching what
        // BorderLineColorAccent1/2MenuItem_Click applies via WorkbookTheme.GetColor and what
        // BorderMenuIcon paints. They were the legacy Office 2013-2021 palette (#4472C4/#ED7D31), which
        // matched neither. This catalog is a static ribbon definition with no workbook in reach, so it
        // can only carry the default-theme value; the rendered swatch itself follows the live theme.
        new("Accent 1", "Accent 1", "1", "#156082"),
        new("Accent 2", "Accent 2", "2", "#E97132"),
    ];

    public static readonly IReadOnlyList<HomeBorderLineStyleCatalogItem> LineStyles =
    [
        new("Thin", "Thin", "T", HomeBorderLineStyleKind.Thin),
        new("Medium", "Medium", "M", HomeBorderLineStyleKind.Medium),
        new("Thick", "Thick", "K", HomeBorderLineStyleKind.Thick),
        new("Dashed", "Dashed", "D", HomeBorderLineStyleKind.Dashed),
        new("Dotted", "Dotted", "O", HomeBorderLineStyleKind.Dotted),
        new("Double", "Double", "U", HomeBorderLineStyleKind.Double),
    ];

    public static readonly IReadOnlyList<HomeBorderMenuCatalogItem> Actions =
    [
        new("More Borders", "More Borders...", "M", HomeBorderMenuSection.Actions),
    ];

    public static IReadOnlyList<HomeBorderMenuCatalogItem> All { get; } =
        Presets.Concat(Draw).Concat(LineColors).Concat(LineStyles).Concat(Actions).ToArray();

    public static void Build(RibbonMenuBuilder menu)
    {
        Add(menu, Presets.Take(5));
        menu.Separator();
        Add(menu, Presets.Skip(5).Take(4));
        menu.Separator();
        Add(menu, Presets.Skip(9));
        menu.Separator();
        Add(menu, Draw);
        menu.Separator();
        menu.Submenu("Line Color", "I", submenu => Add(submenu, LineColors));
        menu.Submenu("Line Style", "Y", submenu => Add(submenu, LineStyles));
        menu.Separator();
        Add(menu, Actions);
    }

    private static HomeBorderMenuCatalogItem Item(
        string label,
        string keyTip,
        HomeBorderMenuSection section) =>
        new(label, label, keyTip, section);

    private static void Add(RibbonMenuBuilder menu, IEnumerable<HomeBorderMenuCatalogItem> items)
    {
        foreach (var item in items)
            menu.Item(item.CommandId, item.Header, item.KeyTip);
    }
}
