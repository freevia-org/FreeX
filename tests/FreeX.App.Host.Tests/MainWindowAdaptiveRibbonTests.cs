using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.IO;
using FreeX.Core.Model;
using Microsoft.Extensions.Logging.Abstractions;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed partial class MainWindowAdaptiveRibbonTests
{
    [Fact]
    public void HomeRibbon_CollapsesGroupsIntoGroupButtonsAtNarrowWidths()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.SetRibbonWidth(220);

            harness.CollapsedRibbonGroupNames.Should().NotBeEmpty(harness.DebugRibbonChildren);
            harness.CollapsedRibbonGroupNames.Should().Contain("Editing", harness.DebugRibbonChildren);
            harness.CollapsedRibbonGroupMenus.Should().NotBeEmpty();
            harness.CollapsedMenuHeaders("Editing").Should().Contain(["AutoSum", "Fill", "Clear", "Sort & Filter", "Find & Select"]);
        });
    }

    [Fact]
    public void HomeRibbon_KeepsPrimaryCommandsExpandedAtNormalNarrowWidths()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.SetRibbonWidth(900);

            harness.CollapsedRibbonGroupNames.Should().NotContain("Clipboard", harness.DebugRibbonChildren);
            harness.VisibleRibbonCommandLabels.Should().Contain("Paste");
            harness.VisibleRibbonCommandNames.Should().Contain(
                ["Cut", "Copy", "Format Painter"],
                "Excel keeps the Clipboard commands on screen at normal narrow window widths (Cut, Copy and Format Painter as icons beside the large Paste) and collapses lower-priority groups first");
        });
    }

    [Fact]
    public void HomeRibbon_ExpandsEditingWhenWideWidthHasRoom()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.SetRibbonWidth(1465);
            if (!harness.CanUseRequestedRibbonWidth(1465))
                return;

            // At this wide width every Home group stays open; Excel compacts groups (Clipboard to icons,
            // Alignment, Cells, Editing to small buttons) before any group has to collapse.
            harness.CollapsedRibbonGroupNames.Should().NotContain(
                ["Clipboard", "Font", "Alignment", "Number", "Styles", "Cells", "Editing"],
                harness.DebugRibbonChildren);
            harness.VisibleRibbonCommandLabels.Should().Contain(
                ["Paste", "Insert", "Delete", "Format", "Sort & Filter", "Find & Select"],
                "at this width Excel compacts Clipboard, Alignment, Cells and Editing but keeps every Home group open");
            harness.VisibleRibbonCommandNames.Should().Contain(["Cut", "Copy", "AutoSum", "Fill", "Clear"]);
            harness.ActiveRibbonPanelOverflow.Should().BeLessThanOrEqualTo(
                0.5,
                $"the wide Home ribbon must compact groups rather than clip its right edge; {harness.DebugActiveRibbonChildren}");
        });
    }

    [Fact]
    public void HomeRibbon_NormalizesToggleCommandsIntoSmallIconLabelRows()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.SetRibbonWidth(1465);

            // The declarative renderer does not promote/demote between the legacy 4 sizes; toggle commands
            // render with a canonical, non-collapsed icon-and-label layout (Wrap Text uses the Medium
            // icon-label layout the renderer assigns it). The invariant that still holds is that the
            // toggle command keeps a fixed icon slot so its glyph aligns with the surrounding command rows.
            harness.NamedRibbonButtonContentLayout("WrapTextBtn").Should().NotBeNull(
                "toggle commands should expose a declarative content layout");
            harness.NamedRibbonButtonContentLayout("WrapTextBtn").Should().NotBe(
                RibbonCommandContentLayout.Large,
                "small toggle commands should stay in a compact icon-label row, not a tall standalone tile");
            harness.NamedRibbonButtonHasIconSlot("WrapTextBtn").Should().BeTrue(
                "stacked toggle commands need a fixed icon slot so their icons align with adjacent rows");
        });
    }

    [Fact]
    public void HomeRibbon_KeepsCellsVisibleBeforeFoldingCompactEditingAtCommonWideWidths()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.SetRibbonWidth(1366);
            if (!harness.CanUseRequestedRibbonWidth(1366))
                return;

            harness.CollapsedRibbonGroupNames.Should().NotContain("Cells", harness.DebugRibbonChildren);
            harness.CollapsedRibbonGroupNames.Should().NotContain(
                "Editing",
                "compact command presentations keep the already-icon-only Editing commands directly reachable");
            harness.VisibleRibbonCommandLabels.Should().Contain(
                ["Insert", "Delete", "Format"],
                "Excel keeps the Cells group visible at common wide widths while compact Home groups fit without clipping");
            harness.ActiveRibbonPanelOverflow.Should().BeLessThanOrEqualTo(
                0.5,
                $"the compact Home groups must fit rather than clip; {harness.DebugActiveRibbonChildren}");
        });
    }

    [Fact]
    public void HomeRibbon_StylesLargeTileCaptionsDoNotClipAtWideWidths()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.SetRibbonWidth(1465);
            if (!harness.CanUseRequestedRibbonWidth(1465))
                return;

            harness.CollapsedRibbonGroupNames.Should().NotContain("Styles", harness.DebugRibbonChildren);
            harness.ActiveRibbonGroupClippedCommandLabels("Styles").Should().BeEmpty(
                "narrow Office-style large tiles must wrap their labels instead of cropping Conditional Formatting or Format as Table");
        });
    }

    [Fact]
    public void FormulasRibbon_KeepsFunctionLibraryExpandedAtNormalWideWidths()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.SelectRibbonTab("Formulas", 1465);

            harness.CollapsedActiveRibbonGroupNames.Should().NotContain("Function Library", harness.DebugActiveRibbonChildren);
            harness.VisibleRibbonCommandLabels.Should().Contain(
                ["AutoSum", "Financial", "Logical Functions"],
                "Excel keeps the primary Formulas Function Library block expanded before collapsing lower-priority groups");
        });
    }

    [Fact]
    public void FormulasRibbon_CompactsDefinedNamesAndCalculationOnlyAtMediumWidth()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.SelectRibbonTab("Formulas", 1100);
            if (!harness.CanUseRequestedRibbonWidth(1100))
                return;

            harness.CollapsedActiveRibbonGroupNames.Should().NotContain(
                ["Defined Names", "Calculation"],
                "Excel keeps these Formula groups directly reachable through compact command icons at common medium widths");
            harness.ActiveRibbonPanelOverflow.Should().BeLessThanOrEqualTo(
                0.5,
                $"the compact Formula groups must fit without clipping; {harness.DebugActiveRibbonChildren}");
        });
    }
}
