using System.Windows.Input;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

// Excel keeps a command's key tip working while its Home group is collapsed (measured on Microsoft 365:
// with Number collapsed, Alt, H, P still applies Percent Style), and gives each collapsed group a Z key
// tip (ZE Editing, ZN Number, ...) that never shadows the commands inside it.
public sealed partial class MainWindowRibbonKeyTipTests
{
    [Fact]
    public void HomeKeyTips_ReachCommandsInsideCollapsedGroupsLikeExcel()
    {
        RunSta(() =>
        {
            using var harness = MainWindowHarness.Create();
            harness.SelectRibbonTab("Home", 820);
            harness.BeginKeyTipSequence();

            harness.EnterKeyTipScope("TopLevel");
            harness.HandleKeyTip(Key.H);
            harness.VisibleCommandKeyTips("ZE").Should().ContainSingle(
                "the collapsed Editing group shows Excel's ZE key tip");
            harness.VisibleCommandKeyTips("ZN").Should().ContainSingle(
                "the collapsed Number group shows Excel's ZN key tip");

            harness.HandleKeyTip(Key.F);
            harness.KeyTipScope.Should().Be("Commands", "F is a prefix of the hidden Fill key tip (FI)");
            harness.HandleKeyTip(Key.I);
            if (harness.WindowDeactivatedDuringSequence)
                return;

            harness.KeyTipScope.Should().Be("Menu", "FI opens Fill inside the collapsed Editing group");
            harness.ActiveMenuItemGestureText("Down").Should().Be("D");
            harness.ActiveMenuItemGestureText("Right").Should().Be("R");
        });
    }
}
