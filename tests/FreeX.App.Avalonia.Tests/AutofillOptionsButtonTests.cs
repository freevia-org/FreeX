using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Headless;
using Avalonia.Threading;

using FluentAssertions;

using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>Excel's Auto Fill Options button follows a fill-handle drag and redoes it another way.</summary>
[Collection("AvaloniaHeadless")]
public sealed class AutofillOptionsButtonTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task FillDrag_ShowsTheButton_AndFillSeriesRedoesTheDrag()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(5));
                window.RefreshShellForTest();
                window.AutofillOptionsButtonForTest.Should().BeNull();

                var source = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
                var fill = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 3, 1));
                window.Session.AutofillDragRange(source, fill).Success.Should().BeTrue();
                window.RefreshShellForTest();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

                window.AutofillOptionsButtonForTest.Should().NotBeNull("the Auto Fill Options button follows a fill");
                window.ApplyAutofillOption(AutofillMode.FillSeries);
                sheet.GetValue(3, 1).Should().Be(new NumberValue(7));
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
    public async Task OptionsMenu_ExposesSelectedModeAndAppliesAnotherMode()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(5));
                var source = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1));
                var fill = new GridRange(new CellAddress(sheet.Id, 2, 1), new CellAddress(sheet.Id, 3, 1));
                window.Session.AutofillDragRange(source, fill).Success.Should().BeTrue();
                window.ApplyAutofillOption(AutofillMode.CopyCells);
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

                var menu = window.AutofillOptionsButtonForTest!.Flyout.Should().BeOfType<MenuFlyout>().Subject;
                var items = menu.Items.OfType<MenuItem>().ToArray();
                items.Should().HaveCount(4);
                items.Should().OnlyContain(item => item.ToggleType == MenuItemToggleType.Radio);
                items.Where(item => item.IsChecked).Should().ContainSingle()
                    .Which.Header.Should().Be("Copy Cells");
                items.Single(item => Equals(item.Header, "Fill Series"))
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                sheet.GetValue(3, 1).Should().Be(new NumberValue(7));

                var updated = window.AutofillOptionsButtonForTest!.Flyout.Should().BeOfType<MenuFlyout>().Subject;
                updated.Items.OfType<MenuItem>().Where(item => item.IsChecked).Should().ContainSingle()
                    .Which.Header.Should().Be("Fill Series");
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
    public async Task FillDrag_ToLastVisibleCell_KeepsOptionsButtonInsideGridOverlay()
    {
        await Session.Dispatch(async () =>
        {
            var window = new MainWindow([]);
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var lastRow = window.Session.Viewport.RowMetrics[^1].Row;
                var lastColumn = window.Session.Viewport.ColMetrics[^1].Col;
                sheet.SetCell(new CellAddress(sheet.Id, lastRow - 1, lastColumn), new NumberValue(5));
                window.RefreshShellForTest();

                var source = new GridRange(
                    new CellAddress(sheet.Id, lastRow - 1, lastColumn),
                    new CellAddress(sheet.Id, lastRow - 1, lastColumn));
                var fill = new GridRange(
                    new CellAddress(sheet.Id, lastRow, lastColumn),
                    new CellAddress(sheet.Id, lastRow, lastColumn));
                window.Session.AutofillDragRange(source, fill).Success.Should().BeTrue();
                window.RefreshShellForTest();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

                var button = window.AutofillOptionsButtonForTest;
                button.Should().NotBeNull();
                var overlay = button!.Parent.Should().BeOfType<Canvas>().Subject;
                (Canvas.GetLeft(button) + AutofillOptionsPlanner.ButtonWidth)
                    .Should().BeLessThanOrEqualTo(overlay.Width + 0.01);
                (Canvas.GetTop(button) + AutofillOptionsPlanner.ButtonHeight)
                    .Should().BeLessThanOrEqualTo(overlay.Height + 0.01);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }
}
