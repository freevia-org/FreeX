using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed class KeyboardFileBackstageParityTests
{
    [Fact]
    public void AltFThenEscape_ClearsKeyTipsAndKeepsBackstageOpen()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = BackstageRailHarness.Create();

            harness.EnterBackstageFromAltF().Should().BeTrue();
            harness.IsBackstageVisible.Should().BeTrue();
            harness.IsKeyTipModeActive.Should().BeTrue();

            harness.PressEscapeThroughWindowRouting();

            harness.IsBackstageVisible.Should().BeTrue();
            harness.IsKeyTipModeActive.Should().BeFalse();
        });
    }

    [Fact]
    public void MouseFileTabThenEscape_ReturnsToWorksheet()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = BackstageRailHarness.Create();

            harness.SelectFileTab();
            harness.IsBackstageVisible.Should().BeTrue();
            harness.IsKeyTipModeActive.Should().BeFalse();

            harness.PressEscapeThroughWindowRouting();

            harness.IsBackstageVisible.Should().BeFalse();
        });
    }

    [Fact]
    public void MouseOpenRailEntry_NavigatesToOpenPaneWithoutLaunchingPicker()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = BackstageRailHarness.Create();
            var sheet = harness.Workbook.Sheets.Single();
            var address = new CellAddress(sheet.Id, 1, 1);
            sheet.SetCell(address, new TextValue("keep"));
            harness.OpenBackstage();

            var open = harness.RailButton("BackstageOpenButton");
            open.Should().NotBeNull();
            harness.Click(open!);

            harness.CurrentEntryId.Should().Be("freex.backstage.pane.open");
            harness.HasAutomationId("BackstageOpenBrowseButton").Should().BeTrue();
            harness.Workbook.Sheets.Single().GetCell(address)!.Value.Should().Be(new TextValue("keep"));
        });
    }

    [Fact]
    public void KeyboardOpen_RoutesToOpenPaneWithoutChangingWorkbook()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = BackstageRailHarness.Create();
            var sheet = harness.Workbook.Sheets.Single();
            var address = new CellAddress(sheet.Id, 1, 1);
            sheet.SetCell(address, new TextValue("keep"));
            var activeCellBefore = harness.ActiveCell;

            harness.ExecuteOpenShortcut();

            harness.IsBackstageVisible.Should().BeTrue();
            harness.CurrentEntryId.Should().Be("freex.backstage.pane.open");
            harness.HasAutomationId("BackstageOpenBrowseButton").Should().BeTrue();
            harness.HasAutomationId("BackstageOpenRecentLocation").Should().BeTrue();
            harness.BackstageContentButton("BackstageOpenWorkbooksTab").Should().NotBeNull();
            harness.BackstageContentButton("BackstageOpenFoldersTab").Should().NotBeNull();
            sheet.GetCell(address)!.Value.Should().Be(new TextValue("keep"));

            harness.Click(harness.BackstageContentButton("BackstageOpenFoldersTab")!);
            harness.BackstageContentButton("BackstageOpenFoldersTab")!.FontWeight.Should().Be(FontWeights.SemiBold);
            harness.BackstageContentButton("BackstageOpenWorkbooksTab")!.FontWeight.Should().Be(FontWeights.Normal);

            harness.PressKeyOnFrame(Key.Escape);

            harness.IsBackstageVisible.Should().BeFalse();
            harness.CurrentEntryId.Should().Be("freex.backstage.pane.open");
            harness.ActiveCell.Should().Be(activeCellBefore);
            harness.Workbook.Sheets.Single().GetCell(address)!.Value.Should().Be(new TextValue("keep"));
        });

        var routing = DialogSourceTestSupport.ReadHostSources("MainWindow.ApplicationCommandRouting.cs");
        routing.Should().Contain("invocation.Route.SourceKey == nameof(WorkbookShortcutRoute.OpenBackstage)")
            .And.Contain("OpenWorkbookBackstageForKeyboard();")
            .And.Contain("OpenButton_Click(NativeSource(invocation), RoutedArgs(invocation));");

        var backstage = DialogSourceTestSupport.ReadHostSources("MainWindow.Backstage.cs", "MainWindow.BackstageFrame.cs");
        backstage.Should().Contain("GetPaneStableId(FreeXBackstagePaneId.Open)")
            .And.Contain("browse.Click += (_, _) => RunGuardedUiCommand(\"Browse for Workbook\", OpenFromBackstageAsync);");
    }

    [Fact]
    public void SaveAsKeyTip_OpensSaveAsPageAndEscapeDoesNotChangeWorkbook()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = BackstageRailHarness.Create();
            var sheet = harness.Workbook.Sheets.Single();
            var address = new CellAddress(sheet.Id, 1, 1);
            sheet.SetCell(address, new TextValue("keep"));
            harness.OpenBackstage();

            harness.ActivateSaveAsFromKeyTip();
            harness.CurrentEntryId.Should().Be("freex.backstage.pane.saveas");
            harness.IsBackstageVisible.Should().BeTrue("Excel's Alt+F, A opens the Save As page without launching the picker");

            harness.PressKeyOnFrame(Key.Escape);

            harness.IsBackstageVisible.Should().BeFalse();
            harness.Workbook.Sheets.Single().GetCell(address)!.Value.Should().Be(new TextValue("keep"));
        });

        var keyTips = DialogSourceTestSupport.ReadHostSources("MainWindow.KeyTips.cs", "MainWindow.BackstageFrame.cs");
        keyTips.Should().NotContain("TryFocusBackstageSaveAsKeyTip(button)")
            .And.Contain("FreeXBackstagePaneId.SaveAs => BuildBackstageSaveAsPane()")
            .And.Contain("SaveWorkbookAsAsync: () => RunBackstageCommand(() => SaveAsButton_Click(this, new RoutedEventArgs()))");
    }
}
