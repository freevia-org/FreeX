using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Free.Shared.Shell;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;

using FluentAssertions;

using Free.Shared.Ribbon;
using FreeX.App.Avalonia.Ribbon;
using FreeX.App.Services;
using FreeX.Core.Calc;
using FreeX.Core.Model;
using FreeX.Ribbon.Definitions;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaZoomToSelectionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task RibbonCommandFitsVisibleExtentOfAllSelectedAreasAndRevealsTheStart()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                var session = window.Session;
                var sheet = session.Workbook.AddSheet("Zoom");
                session.SelectSheet(sheet.Id);
                sheet.DefaultColumnWidth = 11;
                sheet.ColumnWidths[3] = 35;
                sheet.ColumnWidths[6] = 100;
                sheet.HiddenCols.Add(6);
                sheet.DefaultRowHeight = 100;
                sheet.RowHeights[10] = 150;
                sheet.HiddenRows.Add(12);

                window.Show();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var start = new CellAddress(sheet.Id, 10, 3);
                var end = new CellAddress(sheet.Id, 15, 8);
                var first = new GridRange(start, start);
                var primary = new GridRange(end, end);
                session.SelectRanges(primary, [first, primary]);
                session.SetViewportOrigin(100, 100).Should().BeTrue();

                double[] widths =
                [
                    ColumnWidthPixelMapper.ColumnWidthToPixels(35),
                    .. Enumerable.Repeat(ColumnWidthPixelMapper.ColumnWidthToPixels(11), 4),
                ];
                double[] heights = [150, 100, 100, 100, 100];
                var expectedZoom = ZoomSelectionPlanner.CalculateFitWholePercent(
                    session.ViewportWidth, session.ViewportHeight, widths, heights);
                expectedZoom.Should().BeInRange(11, 399);

                ExecuteZoomToSelection(window);

                session.ZoomPercent.Should().Be(expectedZoom);
                session.Viewport.RowMetrics[0].Row.Should().Be(start.Row);
                session.Viewport.ColMetrics[0].Col.Should().Be(start.Col);
                session.SelectedRange.Should().Be(primary);
                session.SelectedRanges.Should().Equal(first, primary);
                session.ActiveCell.Should().Be(end);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ZoomDialogFitsAllSelectedAreasAndRevealsTheirStart()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            Window? dialog = null;
            Task? opener = null;
            try
            {
                window.Show();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var session = window.Session;
                var sheet = session.ActiveSheet;
                var start = new CellAddress(sheet.Id, 10, 3);
                var end = new CellAddress(sheet.Id, 40, 15);
                var first = new GridRange(start, start);
                var primary = new GridRange(end, end);
                session.SelectRanges(primary, [first, primary]);
                session.SetViewportOrigin(100, 100).Should().BeTrue();
                var range = ZoomSelectionPlanner.ResolveFitRange(primary, session.SelectedRanges);
                var expected = ZoomSelectionPlanner.CalculateFitWholePercent(
                    session.ViewportWidth, session.ViewportHeight, sheet, range);

                opener = (Task)typeof(MainWindow).GetMethod("ShowZoomDialogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, null)!;
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (dialog is null && DateTimeOffset.UtcNow < deadline)
                {
                    dialog = window.OwnedWindows.FirstOrDefault(candidate => candidate.IsVisible);
                    if (dialog is null)
                        await Task.Delay(25);
                }

                dialog.Should().NotBeNull();
                var controls = dialog!.GetVisualDescendants().OfType<Control>().ToArray();
                var fit = controls.OfType<RadioButton>().Single(control =>
                    AutomationProperties.GetAutomationId(control) == ZoomDialogVisualMetrics.FitSelectionButtonAutomationId);
                var ok = controls.OfType<Button>().Single(control =>
                    AutomationProperties.GetAutomationId(control) == ZoomDialogVisualMetrics.OkButtonAutomationId);
                fit.IsChecked = true;
                ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await opener;

                session.ZoomPercent.Should().Be(expected);
                session.Viewport.RowMetrics[0].Row.Should().Be(start.Row);
                session.Viewport.ColMetrics[0].Col.Should().Be(start.Col);
                session.SelectedRanges.Should().Equal(first, primary);
            }
            finally
            {
                if (dialog?.IsVisible == true)
                    dialog.Close();
                if (opener is not null)
                    await opener;
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                if (window.IsVisible)
                    window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RibbonCommandFitsTheSourceCellAfterCompletingCrossSheetFormulaEdit()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var session = window.Session;
                var sourceSheet = session.ActiveSheet;
                var targetSheet = session.Workbook.AddSheet("Reference");
                var source = new CellAddress(sourceSheet.Id, 10, 10);
                var targetRange = new GridRange(
                    new CellAddress(targetSheet.Id, 1, 1),
                    new CellAddress(targetSheet.Id, 200, 100));
                window.BeginFormulaEditForTest(source, "=1+1");
                window.RaiseSheetTabModifierClickForTest(targetSheet.Id, KeyModifiers.None);
                session.SelectRangeForFormulaEdit(targetRange, source);

                ExecuteZoomToSelection(window);

                session.ActiveSheet.Should().BeSameAs(sourceSheet);
                session.ActiveCell.Should().Be(source);
                session.FormulaEditAddress.Should().BeNull();
                session.ZoomPercent.Should().BeGreaterThan(10);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static void ExecuteZoomToSelection(MainWindow window)
    {
        var commandId = FreeXRibbonCommandCatalog.GetRequired("Zoom to Selection");
        window.RibbonCommandRegistryForTest!.TryGet(commandId, out var command).Should().BeTrue();
        command!.Execute(RibbonCommandContext.Empty);
    }
}
