using System;
using System.Collections.Generic;
using System.Linq;

using FreeX.Ribbon.Definitions;
using Free.Shared.Ribbon;

namespace FreeX.App.Avalonia.Tests.Parity;

/// <summary>
/// Ribbon surface metadata from the canonical shared definition. Legacy dialog/backstage/menu lists
/// below are inventory only; they do not prove implementation or behavioral coverage.
/// Registered command evidence must come from an explicit runtime registry, never source references.
/// </summary>
public static class SurfaceCatalog
{
    private static readonly RibbonDefinition Definition = FreeXRibbon.Build();

    /// <summary>One ribbon command: its canonical id, owning tab/group, display label and keytip.</summary>
    public sealed record RibbonCommandEntry(
        string CommandId,
        string TabHeader,
        string TabId,
        string GroupHeader,
        string GroupId,
        string ControlKind,
        string Display,
        string? KeyTip,
        bool IsContextual,
        bool IsMenuItem);

    /// <summary>The ordered ribbon surfaces (group launchers, controls and menu items) the shared definition emits.</summary>
    public static IReadOnlyList<RibbonCommandEntry> RibbonCommands { get; } = BuildRibbonCommands();

    /// <summary>Distinct command ids from the canonical enumerator, including group launchers.</summary>
    public static IReadOnlyList<string> CanonicalCommandIds { get; } = FreeXRibbonCommandCatalog.Enumerate(Definition)
        .Select(id => id.Value)
        .Distinct(StringComparer.Ordinal)
        .OrderBy(id => id, StringComparer.Ordinal)
        .ToArray();

    /// <summary>
    /// Canonical ids with a non-null command object in the supplied runtime registry. This proves
    /// registration only: enablement, execution, native effects and persistence need separate tests.
    /// State stores, typed source references and declared controls cannot add entries to this set.
    /// </summary>
    public static IReadOnlySet<string> RegisteredCanonicalIds(IRibbonCommandRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return FreeXRibbonCommandCatalog.All
            .Where(id => registry.TryGet(id, out var command) && command is not null)
            .Select(id => id.Value)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Top-level dialog surfaces present in the app. Explicit (dialogs are not declaratively enumerable);
    /// grounded in the Avalonia dialog automation ids and the WPF <c>*Dialog</c> classes.
    /// </summary>
    public static IReadOnlyList<string> Dialogs { get; } = new[]
    {
        "FormatCells", "Find", "Replace", "GoTo", "GoToSpecial", "Sort", "AdvancedFilter",
        "DataValidation", "ConditionalFormatRule", "ManageConditionalFormats", "InsertFunction",
        "FunctionArguments", "NameManager", "DefineName", "CreateNamesFromSelection", "PasteNames",
        "AllowEditRange", "Consolidate", "RemoveDuplicates", "TextToColumns", "GoalSeek", "DataTable",
        "ScenarioManager", "ForecastSheet", "InsertPivotTable", "PivotTableOptions", "PivotFieldSettings",
        "PivotGroupField", "PivotCalculatedField", "PivotCalculatedItem", "PivotDataSource",
        "PivotStyleGallery", "PivotName", "MovePivot", "PivotChartOptions", "PivotLabelFilter",
        "PivotValueFilter", "PivotItemFilter", "InsertSlicer", "InsertTimeline", "ChangeChartType",
        "SelectChartData", "ChartTitles", "ChartLegend", "MoveChart", "FormatObject", "ShapeGradient",
        "PictureCrop", "ObjectSize", "SelectionPane", "InsertSparkline", "EditSparkline", "TableName",
        "TableResize", "PageSetup", "PageBreak", "MoveCopySheet", "SheetTabColor", "Options", "Hyperlink",
        "ProtectSheet", "ProtectWorkbook", "ReviewSummary", "ShowNotes", "FillSeries", "CustomViews",
        "CustomViewAdd", "GetData", "PasteSpecial", "MoreColors", "About", "Print", "OutlineSettings",
        "SheetOption",
    };

    /// <summary>Backstage (File) panes the shells render.</summary>
    public static IReadOnlyList<string> BackstagePanes { get; } = new[]
    {
        "Home", "New", "Open", "Info", "Save", "SaveAs", "Print", "Export", "Share", "Account", "Options", "Close",
    };

    /// <summary>Right-click context menus the shells expose.</summary>
    public static IReadOnlyList<string> ContextMenus { get; } = new[]
    {
        "CellContextMenu", "RowHeaderContextMenu", "ColumnHeaderContextMenu", "SheetTabContextMenu",
        "ChartContextMenu", "PictureContextMenu", "ShapeContextMenu", "PivotTableContextMenu",
        "StatusBarCustomizeMenu",
    };

    private static IReadOnlyList<RibbonCommandEntry> BuildRibbonCommands()
    {
        var definition = Definition;
        var entries = new List<RibbonCommandEntry>();

        foreach (var tab in definition.Tabs)
        {
            var isContextual = tab.Context is not null;
            foreach (var group in tab.Groups)
            {
                if (group.Launcher is { } launcher && !string.IsNullOrEmpty(launcher.CommandId.Value))
                {
                    entries.Add(new RibbonCommandEntry(
                        launcher.CommandId.Value, tab.Header, tab.Id, group.Header, group.Id,
                        "DialogLauncher", launcher.TooltipTitle, launcher.KeyTip, isContextual, IsMenuItem: false));
                }

                foreach (var control in group.Controls)
                {
                    if (!string.IsNullOrEmpty(control.CommandId.Value))
                    {
                        entries.Add(new RibbonCommandEntry(
                            control.CommandId.Value, tab.Header, tab.Id, group.Header, group.Id,
                            ControlKindName(control), control.Label, control.KeyTip, isContextual, IsMenuItem: false));
                    }

                    foreach (var (menuId, menuLabel, menuKeyTip) in EnumerateMenuItems(control))
                    {
                        entries.Add(new RibbonCommandEntry(
                            menuId, tab.Header, tab.Id, group.Header, group.Id,
                            "MenuItem", menuLabel, menuKeyTip, isContextual, IsMenuItem: true));
                    }
                }
            }
        }

        return entries;
    }

    private static string ControlKindName(RibbonControl control) => control switch
    {
        RibbonComboBox => "ComboBox",
        RibbonCheckBox => "CheckBox",
        RibbonToggleButton => "ToggleButton",
        RibbonSplitButton => "SplitButton",
        RibbonDropdown => "Dropdown",
        RibbonGallery => "Gallery",
        RibbonLabel => "Label",
        _ => "Button",
    };

    private static IEnumerable<(string Id, string Label, string? KeyTip)> EnumerateMenuItems(RibbonControl control)
    {
        var menu = control switch
        {
            RibbonSplitButton split => split.Menu,
            RibbonDropdown dropdown => dropdown.Menu,
            _ => null,
        };
        if (menu is null)
            yield break;

        foreach (var item in EnumerateMenuItems(menu.Items))
            yield return item;
    }

    private static IEnumerable<(string Id, string Label, string? KeyTip)> EnumerateMenuItems(
        IReadOnlyList<RibbonMenuItem> items)
    {
        foreach (var item in items)
        {
            if (item.CommandId is { } id && !string.IsNullOrEmpty(id.Value))
                yield return (id.Value, item.Header, item.KeyTip);
            foreach (var child in EnumerateMenuItems(item.Children))
                yield return child;
        }
    }
}
