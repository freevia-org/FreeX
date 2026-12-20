using Free.Shared.Ribbon;
using FreeW.App.Avalonia.Ribbon;
using FreeW.Ribbon.Definitions;

namespace FreeW.App.Avalonia.Tests;

public sealed class KeyTipProjectionTests
{
    [Fact]
    public void CollapsedGroupTipsDoNotShadowCommandTips()
    {
        var ribbon = FreeWAvaloniaKeyTipProjection.Apply(
            FreeWRibbon.Build(FreeWRibbonCapabilities.Avalonia), FreeWRibbon.Build());
        foreach (var tab in ribbon.Tabs)
        {
            var commands = tab.Groups.SelectMany(group => group.Controls.Select(control => control.KeyTip)
                .Append(group.Launcher?.KeyTip)).Where(tip => !string.IsNullOrWhiteSpace(tip)).ToArray();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in tab.Groups)
            {
                var tip = RibbonCollapsedGroupPresentationPlanner.ResolveGroupKeyTip(group, used);
                commands.Should().NotContain(command => command!.StartsWith(tip, StringComparison.OrdinalIgnoreCase)
                    || tip.StartsWith(command, StringComparison.OrdinalIgnoreCase), $"{tab.Id}/{group.Id} must remain reachable");
                used.Where(other => !string.Equals(other, tip, StringComparison.OrdinalIgnoreCase))
                    .Should().NotContain(other => other.StartsWith(tip, StringComparison.OrdinalIgnoreCase)
                        || tip.StartsWith(other, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    [Fact]
    public void ProjectsMatchingDesktopTipsWithoutReplacingPortableTipsOrMenuStructure()
    {
        var desktopMenu = new RibbonMenu([
            new RibbonMenuItem("Parent", "parent", "P", Children: [new RibbonMenuItem("Child", "child", "C")])
        ]);
        var portableMenu = new RibbonMenu([
            new RibbonMenuItem("Parent", "parent", Children: [new RibbonMenuItem("Child", "child", "X")])
        ]);
        var desktop = Definition(new RibbonDropdown("menu", "Menu", desktopMenu) { KeyTip = "M" });
        var portable = Definition(new RibbonDropdown("menu", "Menu", portableMenu));

        var projected = FreeWAvaloniaKeyTipProjection.Apply(portable, desktop);
        var menu = (RibbonDropdown)projected.Tabs[0].Groups[0].Controls[0];
        menu.KeyTip.Should().Be("M");
        menu.Menu.Items[0].KeyTip.Should().Be("P");
        menu.Menu.Items[0].Children[0].KeyTip.Should().Be("X");
        ((RibbonDropdown)portable.Tabs[0].Groups[0].Controls[0]).KeyTip.Should().BeNull();
    }

    private static RibbonDefinition Definition(RibbonControl control) => new([
        new RibbonTab("home", "Home", "H", null, [
            new RibbonGroup("group", "Group", null, 0, [control], RibbonGroupSizing.Default)
        ])
    ]);
}
