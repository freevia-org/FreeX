using Avalonia.Controls;
using Avalonia.Interactivity;
using System.Threading;

using Avalonia.Headless;

using FluentAssertions;

using FreeX.Core.Model;

using Xunit;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Round-23 regression guard for finding R23-workbook-calc-settings-1: the Avalonia
/// "Automatic Except Data Tables" menu item (Formulas ▸ Calculation ▸ Calculation Options)
/// used to be wired to <c>SetCalculationModeAutomatic</c>, so choosing it silently set the
/// workbook to plain <see cref="WorkbookCalculationMode.Automatic"/> instead of
/// <see cref="WorkbookCalculationMode.AutomaticExceptDataTables"/> — a parity regression versus
/// the Windows host's dedicated <c>CalcAutoExceptDataTablesMenuItem_Click</c>. The fix adds a
/// dedicated <c>SetCalculationModeAutomaticExceptDataTables</c> handler and re-wires the menu
/// item to it.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class R23_CalcModeAutomaticExceptDataTablesTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task CalculationOptionsFlyout_OffersAllModesAndAppliesSelection()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var menu = window.CreateCalculationOptionsFlyout();
            var items = menu.Items.Cast<MenuItem>().ToArray();
            items.Should().HaveCount(3);
            items.Select(item => item.IsChecked).Should().Equal(true, false, false);

            items[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            window.Session.Workbook.CalculationMode.Should().Be(WorkbookCalculationMode.AutomaticExceptDataTables);

            var updated = window.CreateCalculationOptionsFlyout().Items.Cast<MenuItem>().ToArray();
            updated.Select(item => item.IsChecked).Should().Equal(false, true, false);
            updated[2].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            window.Session.Workbook.CalculationMode.Should().Be(WorkbookCalculationMode.Manual);
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SetCalculationModeAutomaticExceptDataTables_SetsDedicatedMode_NotPlainAutomatic()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);

            // Sanity: the workbook must not already be in the target mode, otherwise the
            // assertion below would be vacuously true.
            window.Session.Workbook.CalculationMode.Should().NotBe(WorkbookCalculationMode.AutomaticExceptDataTables);

            window.SetCalculationModeAutomaticExceptDataTablesForTest();

            window.Session.Workbook.CalculationMode.Should().Be(
                WorkbookCalculationMode.AutomaticExceptDataTables,
                "the 'Automatic Except Data Tables' menu handler must set the dedicated " +
                "AutomaticExceptDataTables calculation mode, not fall back to plain Automatic");

            window.AllowCloseWithoutDirtyPromptForParityCapture();

            window.Close();
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SetCalculationModeAutomaticExceptDataTables_DiffersFromPlainAutomaticHandler()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);

            window.SetCalculationModeAutomaticExceptDataTablesForTest();
            var modeAfterExceptDataTables = window.Session.Workbook.CalculationMode;

            window.SetCalculationModeAutomaticForTest();
            var modeAfterPlainAutomatic = window.Session.Workbook.CalculationMode;

            modeAfterExceptDataTables.Should().Be(WorkbookCalculationMode.AutomaticExceptDataTables);
            modeAfterPlainAutomatic.Should().Be(WorkbookCalculationMode.Automatic);
            modeAfterExceptDataTables.Should().NotBe(modeAfterPlainAutomatic,
                "the two menu choices are distinct Excel calculation modes and must not collapse to the same value");

            window.AllowCloseWithoutDirtyPromptForParityCapture();

            window.Close();
        }, CancellationToken.None);
    }

}
