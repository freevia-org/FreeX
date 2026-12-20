using Free.Shared.Ribbon;
using FreeW.App.Avalonia.Ribbon;

namespace FreeW.App.Avalonia.Tests;

public sealed class KeyTipProjectionTests
{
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
