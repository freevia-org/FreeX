using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FluentAssertions;
using FreeX.App.UI;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using Microsoft.Extensions.Logging.Abstractions;
using SheetGridView = FreeX.App.UI.GridView;

namespace FreeX.App.Host.Tests;

public sealed partial class MainWindowFormulaBarSyncTests
{
    [Fact]
    public void NewWorkbook_SelectsA1AndBindsFormulaBarEditsToA1()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            var expected = new GridRange(
                new CellAddress(harness.CurrentSheetId, 1, 1),
                new CellAddress(harness.CurrentSheetId, 1, 1));

            harness.SelectedRange.Should().Be(expected);
            harness.CellAddressBoxText.Should().Be("A1");

            harness.SetFormulaBarText("fresh value");
            harness.CommitEdit().Should().BeTrue();

            harness.CellText(1, 1).Should().Be("fresh value");
            harness.SelectedRange.Should().Be(expected);
            harness.CellAddressBoxText.Should().Be("A1");
        });
    }

    [Fact]
    public void CommitEdit_EnablesTitleBarUndoButton()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.UndoQatEnabled.Should().BeFalse();

            harness.SetFormulaBarText("fresh value");
            harness.CommitEdit().Should().BeTrue();

            harness.UndoQatEnabled.Should().BeTrue();
        });
    }

    [Fact]
    public void CommandStackChange_EnablesTitleBarUndoButtonAfterDirectCommandBusMutation()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            var address = new CellAddress(harness.CurrentSheetId, 1, 1);

            harness.UndoQatEnabled.Should().BeFalse();

            harness.ExecuteCommandDirectly(new EditCellsCommand(
                harness.CurrentSheetId,
                [(address, Cell.FromValue(new TextValue("direct change")))]));

            harness.UndoQatEnabled.Should().BeTrue();
        });
    }

    [Fact]
    public void InsertedSheet_RebindsActiveCellToCurrentSheet()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            var firstSheetId = harness.CurrentSheetId;

            harness.SetFormulaBarText("first sheet");
            harness.CommitEdit().Should().BeTrue();
            harness.SelectActiveCell(100, 20);
            var firstSheetSelection = new GridRange(
                new CellAddress(firstSheetId, 100, 20),
                new CellAddress(firstSheetId, 100, 20));
            harness.SelectedRange.Should().Be(firstSheetSelection);

            harness.InsertNewSheet();

            harness.CurrentSheetId.Should().NotBe(firstSheetId);
            harness.SelectedRange.Should().Be(new GridRange(
                new CellAddress(harness.CurrentSheetId, 1, 1),
                new CellAddress(harness.CurrentSheetId, 1, 1)));
            harness.CellAddressBoxText.Should().Be("A1");
            harness.VerticalScrollValue.Should().Be(1);
            harness.HorizontalScrollValue.Should().Be(1);

            harness.SetFormulaBarText("second sheet");
            harness.CommitEdit().Should().BeTrue();

            harness.CellText(1, 1, firstSheetId).Should().Be("first sheet");
            harness.CellText(1, 1, harness.CurrentSheetId).Should().Be("second sheet");

            harness.SelectSheet(firstSheetId);
            harness.SelectedRange.Should().Be(firstSheetSelection);
        });
    }

    [Fact]
    public void InsertCurrentDateOrTime_UsesActiveCellWithinExtendedSelection()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            harness.SetCellText(1, 1, "keep");
            harness.SetCellText(2, 2, "replace");
            harness.SelectActiveCell(2, 2);
            harness.SelectRange(1, 1, 2, 2);
            var grid = (SheetGridView)harness.Window.FindName("SheetGrid");
            grid.ActiveCell = new CellAddress(harness.CurrentSheetId, 2, 2);

            SourceTextTestSupport.GetPrivateMethod(harness.Window, "InsertCurrentDateOrTime")
                .Invoke(harness.Window, [true]);

            harness.CellText(1, 1).Should().Be("keep");
            harness.CellValue(2, 2).Should().BeOfType<DateTimeValue>();
        });
    }

    [Fact]
    public void InsertSelectedSymbol_UsesActiveCellWithinExtendedSelection()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            harness.SetCellText(1, 1, "keep");
            harness.SetCellText(2, 2, "target");
            harness.SelectActiveCell(2, 2);
            harness.SelectRange(1, 1, 2, 2);
            var grid = (SheetGridView)harness.Window.FindName("SheetGrid");
            grid.ActiveCell = new CellAddress(harness.CurrentSheetId, 2, 2);

            harness.Window.InsertSelectedSymbol("Ω");

            harness.CellText(1, 1).Should().Be("keep");
            harness.CellText(2, 2).Should().Be("targetΩ");
        });
    }

    [Fact]
    public void ClearSelection_RefreshesFormulaBarForClearedActiveCell()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();

            harness.SetCellText(1, 1, "stale text");
            harness.SelectActiveCell(1, 1);
            harness.FormulaBarText.Should().Be("stale text");

            harness.ClearSelectedContents();

            harness.CellText(1, 1).Should().BeNull();
            harness.FormulaBarText.Should().BeEmpty();
        });
    }
}
