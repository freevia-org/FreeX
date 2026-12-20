using Free.Shared.Ribbon;

namespace FreeW.App.Avalonia.Ribbon;

internal static class FreeWAvaloniaKeyTipProjection
{
    internal static RibbonDefinition Apply(RibbonDefinition portable, RibbonDefinition desktop) => portable with
    {
        Tabs = portable.Tabs.Select(tab => ProjectTab(tab, desktop.FindTab(tab.Id))).ToArray()
    };

    private static RibbonTab ProjectTab(RibbonTab tab, RibbonTab? desktop)
    {
        if (desktop is null)
            return tab;

        var controls = desktop.Groups.SelectMany(group => group.Controls)
            .GroupBy(control => control.CommandId)
            .ToDictionary(group => group.Key, group => group.First());

        RibbonControl ProjectControl(RibbonControl control)
        {
            if (!controls.TryGetValue(control.CommandId, out var source))
                return control;

            var projected = control with { KeyTip = control.KeyTip ?? source.KeyTip };
            var sourceMenu = Menu(source);
            if (sourceMenu is null)
                return projected;

            return projected switch
            {
                RibbonDropdown dropdown => dropdown with { Menu = ProjectMenu(dropdown.Menu, sourceMenu) },
                RibbonSplitButton split => split with { Menu = ProjectMenu(split.Menu, sourceMenu) },
                _ => projected
            };
        }

        return tab with
        {
            Groups = AllocateCollapsedTips(tab.Groups.Select(group =>
            {
                var sourceLauncher = desktop.FindGroup(group.Id)?.Launcher;
                return group with
                {
                    Controls = group.Controls.Select(ProjectControl).ToArray(),
                    Launcher = group.Launcher is { } launcher
                        ? launcher with { KeyTip = launcher.KeyTip ?? sourceLauncher?.KeyTip }
                        : null
                };
            }).ToArray())
        };
    }

    private static RibbonGroup[] AllocateCollapsedTips(RibbonGroup[] groups)
    {
        var commands = groups.SelectMany(group => group.Controls.Select(control => control.KeyTip)
            .Append(group.Launcher?.KeyTip)).Where(tip => !string.IsNullOrWhiteSpace(tip)).Cast<string>().ToList();
        var derived = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reserved = new List<string>(commands);
        var result = new RibbonGroup[groups.Length];
        for (var index = 0; index < groups.Length; index++)
        {
            var group = groups[index];
            var preferred = RibbonCollapsedGroupPresentationPlanner.ResolveGroupKeyTip(group, derived);
            var tip = new[] { preferred }.Concat(AlternateTips()).First(candidate =>
                !reserved.Any(other => other.StartsWith(candidate, StringComparison.OrdinalIgnoreCase)
                    || candidate.StartsWith(other, StringComparison.OrdinalIgnoreCase)));
            reserved.Add(tip);
            result[index] = group with { CollapsedKeyTip = tip };
        }
        return result;
    }

    private static IEnumerable<string> AlternateTips()
    {
        const string letters = "ZQJXWVYUKGHTRPEASDFLBNMOCI";
        const string suffixes = "123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        foreach (var first in letters)
        foreach (var second in suffixes)
            yield return $"{first}{second}";
    }

    private static RibbonMenu? Menu(RibbonControl control) => control switch
    {
        RibbonDropdown dropdown => dropdown.Menu,
        RibbonSplitButton split => split.Menu,
        _ => null
    };

    private static RibbonMenu ProjectMenu(RibbonMenu menu, RibbonMenu source)
    {
        var items = Flatten(source.Items).Where(item => item.CommandId is not null)
            .GroupBy(item => item.CommandId!.Value)
            .ToDictionary(group => group.Key, group => group.First());
        return new RibbonMenu(ProjectItems(menu.Items, items));
    }

    private static RibbonMenuItem[] ProjectItems(
        IReadOnlyList<RibbonMenuItem> items,
        IReadOnlyDictionary<RibbonCommandId, RibbonMenuItem> source) => items.Select(item =>
    {
        var keyTip = item.CommandId is { } id && source.TryGetValue(id, out var match) ? match.KeyTip : null;
        return item with { KeyTip = item.KeyTip ?? keyTip, Children = ProjectItems(item.Children, source) };
    }).ToArray();

    private static IEnumerable<RibbonMenuItem> Flatten(IEnumerable<RibbonMenuItem> items) =>
        items.SelectMany(item => new[] { item }.Concat(Flatten(item.Children)));
}
