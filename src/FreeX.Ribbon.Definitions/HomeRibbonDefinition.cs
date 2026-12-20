using Free.Shared.Ribbon;
using Ico = Free.Shared.Ribbon.RibbonCommandIconKind;

namespace FreeX.Ribbon.Definitions;

/// <summary>
/// The Home tab authored declaratively to match the original FreeX/Excel layout: per-command preferred
/// sizes (Paste large, Cut/Copy/Format Painter medium, Bold/Italic/… icon-only), explicit two-row groups
/// (Font, Alignment, Number), inline separators, and a narrow font-size combo. Stable command ids bind
/// directly to the host's typed command registry.
/// </summary>
public static class HomeRibbonDefinition
{
    public static RibbonDefinition Build() => new(new[] { HomeTab() });

    // Editing keeps Excel's three stages: labelled AutoSum/Fill/Clear beside large Sort & Filter and
    // Find & Select, then all-medium, then icons beside the two large buttons.
    private static readonly RibbonGroupSizing EditingSizing = new(new[]
    {
        RibbonAdaptiveGroupState.Full,
        RibbonAdaptiveGroupState.SmallWithLabels,
        RibbonAdaptiveGroupState.IconOnly,
        RibbonAdaptiveGroupState.Collapsed
    }, EnableCompactPresentation: true)
    {
        KeepLargeControlsWhenCompact = true
    };

    // Alignment has Excel's two reduced forms: icons on two rows (~204 DIP), then three rows (~141 DIP).
    private static readonly RibbonGroupSizing AlignmentSizing = RibbonGroupSizing.OfficeIconAdaptive with
    {
        SupportedVariants = new[]
        {
            RibbonAdaptiveGroupState.Full,
            RibbonAdaptiveGroupState.SmallWithLabels,
            RibbonAdaptiveGroupState.IconOnly,
            RibbonAdaptiveGroupState.Collapsed
        }
    };

    public static RibbonTab HomeTab() => new RibbonDefinitionBuilder()
        .Tab("HomeTab", "Home", "H", tab => tab
            .Group("HomeClipboardGroup", "Clipboard", "C", priority: 95, g => g
                .CollapsedKeyTip("ZL")
                .Sizing(RibbonGroupSizing.OfficeIconAdaptive with { KeepLargeControlsWhenCompact = true })
                .SplitButton("Paste", "Paste", HomeRibbonMenus.Paste, control => control with
                {
                    PreferredLayout = RibbonCommandLayoutKind.Large,
                    Icon = new RibbonCommandIcon(Ico.Paste),
                    KeyTip = "V"
                })
                .Medium("Cut", "Cut", Ico.Cut, "X")
                .SplitButton("Copy", "Copy", HomeRibbonMenus.Copy, control => control with
                {
                    PreferredLayout = RibbonCommandLayoutKind.Medium,
                    Icon = new RibbonCommandIcon(Ico.Copy),
                    KeyTip = "C"
                })
                .Medium("Format Painter", "Format Painter", Ico.FormatPainter, "FP"))

            .Group("HomeFontGroup", "Font", "F", priority: 90, g => g
                .CollapsedKeyTip("ZF")
                .Sizing(RibbonGroupSizing.OfficeIconAdaptive)
                // Excel's compact Font (~161 DIP): the two combos, then the toggles and font-size
                // buttons, then the color and border dropdowns on a third row.
                .Arrange(RibbonAdaptiveGroupState.SmallWithLabels,
                    ["Font", "Font Size"],
                    ["Bold", "Italic", "Underline", "Increase Font Size", "Decrease Font Size"],
                    ["Strikethrough", "Borders", "Fill Color", "Font Color"])
                .DialogLauncher("Format Cells Font", "Font dialog", "Open Format Cells on the Font tab.", "FN")
                .ComboBox("Font", "Font", c => c with
                {
                    Width = 120,
                    KeyTip = "FF",
                    Items = new[] { "Aptos Narrow", "Calibri", "Arial", "Times New Roman", "Segoe UI", "Verdana" }
                })
                .ComboBox("Font Size", "Font Size", c => c with
                {
                    Width = 44,
                    KeyTip = "FS",
                    Items = new[] { "8", "9", "10", "11", "12", "14", "16", "18", "20", "24", "28", "36", "48", "72" }
                })
                .Icon("Increase Font Size", "Increase Font Size", Ico.Font, "FG")
                .Icon("Decrease Font Size", "Decrease Font Size", Ico.Font, "FK")
                .RowBreak()
                .IconToggle("Bold", "Bold", Ico.Bold, "1")
                .IconToggle("Italic", "Italic", Ico.Italic, "2")
                // Excel's Underline is a split button: Alt, H, 3 opens Underline / Double Underline.
                .SplitButton("Underline", "Underline", HomeRibbonMenus.Underline, control => control with
                {
                    PreferredLayout = RibbonCommandLayoutKind.Small,
                    Icon = new RibbonCommandIcon(Ico.Underline),
                    KeyTip = "3",
                    IsToggle = true
                })
                .IconToggle("Strikethrough", "Strikethrough", Ico.Strikethrough, "4")
                .Separator()
                .Icon("Borders", "Borders", Ico.Border, "B", menu: HomeRibbonMenus.Borders)
                .Icon("Fill Color", "Fill Color", Ico.Fill, "H", dropdown: true)
                .Icon("Font Color", "Font Color", Ico.Color, "FC", dropdown: true))

            .Group("HomeAlignmentGroup", "Alignment", "A", priority: 80, g => g
                .CollapsedKeyTip("ZA")
                .Sizing(AlignmentSizing)
                // Excel's narrowest Alignment (~141 DIP) reflows onto three rows.
                .Arrange(RibbonAdaptiveGroupState.IconOnly,
                    ["Top Align", "Middle Align", "Bottom Align", "Wrap Text"],
                    ["Align Left", "Center", "Align Right", "Merge & Center"],
                    ["Decrease Indent", "Increase Indent", "Orientation"])
                .DialogLauncher("Format Cells Alignment", "Alignment dialog", "Open Format Cells on the Alignment tab.", "FA")
                .IconToggle("Top Align", "Top Align", Ico.Align, "AT")
                .IconToggle("Middle Align", "Middle Align", Ico.Align, "AM")
                .IconToggle("Bottom Align", "Bottom Align", Ico.Align, "AB")
                .Separator()
                .Icon("Orientation", "Orientation", Ico.Orientation, "FQ", menu: HomeRibbonMenus.Orientation)
                .MediumToggle("Wrap Text", "Wrap Text", Ico.Wrap, "W")
                .RowBreak()
                .IconToggle("Align Left", "Align Left", Ico.Align, "AL")
                .IconToggle("Center", "Center", Ico.Align, "AC")
                .IconToggle("Align Right", "Align Right", Ico.Align, "AR")
                .Separator()
                .Icon("Decrease Indent", "Decrease Indent", Ico.Align, "5")
                .Icon("Increase Indent", "Increase Indent", Ico.Align, "6")
                .Medium("Merge & Center", "Merge & Center", Ico.Merge, "M", menu: HomeRibbonMenus.MergeCenter))

            .Group("HomeNumberGroup", "Number", "N", priority: 70, g => g
                .CollapsedKeyTip("ZN")
                .Sizing(RibbonGroupSizing.OfficeIconAdaptive)
                // Excel's compact Number (~107 DIP): the format box, the style buttons, then the decimals.
                .Arrange(RibbonAdaptiveGroupState.SmallWithLabels,
                    ["Number Format"],
                    ["Accounting Number Format", "Percent Style", "Comma Style"],
                    ["Increase Decimal Places", "Decrease Decimal Places"])
                .DialogLauncher("Format Cells Number", "Number dialog", "Open Format Cells on the Number tab.", "FM")
                .ComboBox("Number Format", "Number Format", c => c with
                {
                    Width = 124,
                    KeyTip = "N",
                    PresentationKind = RibbonComboBoxPresentationKind.Gallery,
                    Items = new[] { "General", "Number", "Currency", "Accounting", "Date", "Percentage", "Text" }
                })
                .RowBreak()
                .Icon("Accounting Number Format", "Accounting", Ico.Currency, "AN", menu: HomeRibbonMenus.AccountingNumberFormat)
                .Icon("Percent Style", "Percent Style", Ico.Percent, "P")
                .Icon("Comma Style", "Comma Style", Ico.Comma, "K")
                .Separator()
                .Icon("Increase Decimal Places", "Increase Decimal", Ico.Decimal, "0")
                .Icon("Decrease Decimal Places", "Decrease Decimal", Ico.Decimal, "9"))

            .Group("HomeStylesGroup", "Styles", "Y", priority: 100, g => g
                .Sizing(RibbonGroupSizing.OfficeAdaptive)
                .Large("Conditional Formatting", "Conditional Formatting", Ico.Effects, "L", menu: HomeRibbonMenus.ConditionalFormatting)
                .Large("Format as Table", "Format as Table", Ico.Table, "T", dropdown: true)
                .Large("Cell Styles", "Cell Styles", Ico.Theme, "J", menu: HomeRibbonMenus.CellStyles))

            .Group("HomeCellsGroup", "Cells", "E", priority: 65, g => g
                .CollapsedKeyTip("ZC")
                .Sizing(RibbonGroupSizing.OfficeAdaptive)
                .Large("Insert", "Insert", Ico.Insert, "I", menu: HomeRibbonMenus.Insert)
                .Large("Delete", "Delete", Ico.Delete, "D", menu: HomeRibbonMenus.Delete)
                .Large("Format", "Format", Ico.Size, "O", menu: HomeRibbonMenus.Format))

            .Group("HomeEditingGroup", "Editing", "G", priority: 40, g => g
                .CollapsedKeyTip("ZE")
                .Sizing(EditingSizing)
                .Medium("AutoSum", "AutoSum", Ico.Sum, "U", menu: HomeRibbonMenus.AutoSum)
                .Medium("Fill", "Fill", Ico.Fill, "FI", menu: HomeRibbonMenus.Fill)
                .Medium("Clear", "Clear", Ico.Clear, "E", menu: HomeRibbonMenus.Clear)
                .Large("Sort & Filter", "Sort & Filter", Ico.Sort, "S", menu: HomeRibbonMenus.SortFilter)
                .Large("Find & Select", "Find & Select", Ico.Search, "FD", menu: HomeRibbonMenus.FindSelect))

            // Desktop Excel's Home-tab reduction sequence, measured with UI Automation on Microsoft 365
            // (narrowing the window from 1707 to 700 DIP). Groups compact in this order and collapse
            // Editing -> Cells -> Number -> Alignment -> Font -> Clipboard; Styles collapses last.
            .Scale("HomeClipboardGroup", RibbonAdaptiveGroupState.SmallWithLabels)
            .Scale("HomeAlignmentGroup", RibbonAdaptiveGroupState.SmallWithLabels)
            .Scale("HomeCellsGroup", RibbonAdaptiveGroupState.SmallWithLabels)
            .Scale("HomeEditingGroup", RibbonAdaptiveGroupState.SmallWithLabels)
            .Scale("HomeNumberGroup", RibbonAdaptiveGroupState.SmallWithLabels)
            .Scale("HomeStylesGroup", RibbonAdaptiveGroupState.SmallWithLabels)
            .Scale("HomeEditingGroup", RibbonAdaptiveGroupState.IconOnly)
            .Scale("HomeFontGroup", RibbonAdaptiveGroupState.SmallWithLabels)
            .Scale("HomeAlignmentGroup", RibbonAdaptiveGroupState.IconOnly)
            .Scale("HomeEditingGroup", RibbonAdaptiveGroupState.Collapsed)
            .Scale("HomeCellsGroup", RibbonAdaptiveGroupState.Collapsed)
            .Scale("HomeNumberGroup", RibbonAdaptiveGroupState.Collapsed)
            .Scale("HomeAlignmentGroup", RibbonAdaptiveGroupState.Collapsed)
            .Scale("HomeFontGroup", RibbonAdaptiveGroupState.Collapsed)
            .Scale("HomeClipboardGroup", RibbonAdaptiveGroupState.Collapsed)
            .Scale("HomeStylesGroup", RibbonAdaptiveGroupState.Collapsed))
        .Build()
        .FindTab("HomeTab")!;
}
