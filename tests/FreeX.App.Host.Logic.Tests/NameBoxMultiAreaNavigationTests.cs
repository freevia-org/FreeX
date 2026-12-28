using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FluentAssertions;
using FreeX.Core.Model;
using SheetGridView = FreeX.App.UI.GridView;

namespace FreeX.App.Host.Tests;

public sealed class NameBoxMultiAreaNavigationTests
{
    [Fact]
    public void ParseAreas_UsesActiveSheetScopedNamesAndRejectsInvalidArea()
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.Sheets[0];
                var global = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
                var local = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 2, 2));
                workbook.DefineNamedRange("LocalChoice", global);
                workbook.DefineNamedRange("LocalChoice", local, null, sheet.Id);

                object?[] arguments = ["LocalChoice,C3", null];
                R49MainWindowTestHarness.Invoke(window, "TryParseNameBoxReferenceAreas", arguments).Should().Be(true);
                var areas = (IReadOnlyList<GridRange>)arguments[1]!;
                areas.Should().Equal(local, new GridRange(new CellAddress(sheet.Id, 3, 3), new CellAddress(sheet.Id, 3, 3)));

                object?[] invalid = ["A1,NotACell", null];
                R49MainWindowTestHarness.Invoke(window, "TryParseNameBoxReferenceAreas", invalid).Should().Be(false);
                ((IReadOnlyList<GridRange>)invalid[1]!).Should().BeEmpty();
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }

    [Fact]
    public void Enter_DisjointReferences_SelectsBothAreasAndKeepsFirstActive()
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.Sheets[0];
                var first = new CellAddress(sheet.Id, 1, 1);
                var second = new CellAddress(sheet.Id, 3, 3);
                sheet.SetCell(first, new TextValue("first"));
                var box = (ComboBox)window.FindName("CellAddressBox")!;
                box.Text = "A1,C3";
                var source = PresentationSource.FromVisual(window)!;
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Enter)
                {
                    RoutedEvent = Keyboard.KeyDownEvent
                };
                R49MainWindowTestHarness.Invoke(window, "CellAddressBox_KeyDown", box, args);
                R49MainWindowTestHarness.PumpDispatcher();

                args.Handled.Should().BeTrue();
                var grid = (SheetGridView)window.FindName("SheetGrid")!;
                grid.SelectedRange.Should().Be(new GridRange(first, first));
                grid.SelectedRanges.Should().Equal(new GridRange(first, first), new GridRange(second, second));
                ((TextBox)window.FindName("FormulaBar")!).Text.Should().Be("first");
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }

    [Fact]
    public void Enter_RangeAndCell_ExpandsMergedAreasWithoutSelectingTheGap()
    {
        StaTestRunner.Run(() =>
        {
            var (window, workbook) = R49MainWindowTestHarness.CreateWindow();
            try
            {
                var sheet = workbook.Sheets[0];
                var merge = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 2, 2));
                var other = new GridRange(new CellAddress(sheet.Id, 5, 5), new CellAddress(sheet.Id, 6, 6));
                sheet.AddMergedRegion(merge);
                var box = (ComboBox)window.FindName("CellAddressBox")!;
                box.Text = "B2,E5:F6";
                var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, Environment.TickCount, Key.Enter)
                {
                    RoutedEvent = Keyboard.KeyDownEvent
                };
                R49MainWindowTestHarness.Invoke(window, "CellAddressBox_KeyDown", box, args);
                R49MainWindowTestHarness.PumpDispatcher();

                args.Handled.Should().BeTrue();
                var grid = (SheetGridView)window.FindName("SheetGrid")!;
                grid.SelectedRange.Should().Be(merge);
                grid.SelectedRanges.Should().Equal(merge, other);
            }
            finally
            {
                R49MainWindowTestHarness.Close(window);
            }
        });
    }
}
