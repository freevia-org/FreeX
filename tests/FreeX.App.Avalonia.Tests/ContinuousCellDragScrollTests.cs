using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ContinuousCellDragScrollTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task SelectionContinuesAtStationaryEdgeAndStopsOnRelease()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]) { Width = 1120, Height = 720 };
            window.Show();
            try
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var cell = window.GetVisualDescendants().OfType<Border>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == "Cell_A1");
                var start = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value;
                var grid = window.SheetGridHostForTest;
                var edge = grid.TranslatePoint(new Point(90, grid.Bounds.Height - 5), window)!.Value;
                window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseMove(edge, RawInputModifiers.LeftMouseButton);
                var timer = GetField<DispatcherTimer>(window, "_cellDragAutoScrollTimer");
                timer.IsEnabled.Should().BeTrue();
                var origin = window.Session.ViewportOrigin.TopRow;
                var end = window.Session.SelectedRange.End.Row;
                for (var i = 0; i < 3; i++)
                    typeof(MainWindow).GetMethod("ContinueCellDragAutoScroll", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(window, []);
                window.Session.ViewportOrigin.TopRow.Should().BeGreaterThan(origin);
                window.Session.SelectedRange.End.Row.Should().BeGreaterThan(end);
                window.MouseUp(edge, MouseButton.Left, RawInputModifiers.None);
                timer.IsEnabled.Should().BeFalse();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task FillPreviewContinuesAtStationaryEdgeAndCaptureLossStopsIt()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]) { Width = 1120, Height = 720 };
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var source = new CellAddress(sheet.Id, 1, 2);
                sheet.SetFormula(source, "A1+1");
                window.Session.SetFreezePanes(frozenRows: 1, frozenCols: 0).Success.Should().BeTrue();
                window.Session.SelectCell(source);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var handle = window.GetVisualDescendants().OfType<Border>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == "WorksheetAutofillHandle");
                var start = handle.TranslatePoint(new Point(handle.Bounds.Width / 4, handle.Bounds.Height / 4), window)!.Value;
                var grid = window.SheetGridHostForTest;
                var edge = grid.TranslatePoint(new Point(130, grid.Bounds.Height - 5), window)!.Value;
                window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseMove(edge, RawInputModifiers.LeftMouseButton);
                var timer = GetField<DispatcherTimer>(window, "_cellDragAutoScrollTimer");
                var firstTarget = GetField<CellAddress?>(window, "_autofillTarget");
                firstTarget.Should().NotBeNull();
                for (var i = 0; i < 3; i++)
                    typeof(MainWindow).GetMethod("ContinueCellDragAutoScroll", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(window, []);
                GetField<CellAddress?>(window, "_autofillTarget")!.Value.Row.Should().BeGreaterThan(firstTarget!.Value.Row);
                typeof(MainWindow).GetMethod("CellSelectionCapturePointerCaptureLost", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [null, null]);
                timer.IsEnabled.Should().BeFalse();
                sheet.GetCell(new CellAddress(sheet.Id, 2, 2))?.FormulaText.Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HeaderSelectionScrollsOnlyAlongItsAxis(bool columns)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]) { Width = 1120, Height = 720 };
            window.Show();
            try
            {
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var header = window.GetVisualDescendants().OfType<Border>().Single(control =>
                    AutomationProperties.GetAutomationId(control) == (columns ? "ColumnHeader_A" : "RowHeader_1"));
                var start = header.TranslatePoint(new Point(header.Bounds.Width / 2, header.Bounds.Height / 2), window)!.Value;
                var grid = window.SheetGridHostForTest;
                var edge = grid.TranslatePoint(columns
                    ? new Point(grid.Bounds.Width - 5, header.Bounds.Height / 2)
                    : new Point(header.Bounds.Width / 2, grid.Bounds.Height - 5), window)!.Value;
                window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseMove(edge, RawInputModifiers.LeftMouseButton);
                var timer = GetField<DispatcherTimer>(window, "_cellDragAutoScrollTimer");
                timer.IsEnabled.Should().BeTrue();
                var origin = window.Session.ViewportOrigin;
                var selectionEnd = window.Session.SelectedRange.End;
                for (var i = 0; i < 3; i++)
                    typeof(MainWindow).GetMethod("ContinueCellDragAutoScroll", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(window, []);
                var after = window.Session.ViewportOrigin;
                var details = $"timer={timer.IsEnabled}, anchor={GetField<CellAddress?>(window, "_cellDragSelectionAnchor")}, point={GetField<Point?>(window, "_cellDragAutoScrollPoint")}";
                if (columns)
                {
                    after.LeftCol.Should().BeGreaterThan(origin.LeftCol, details);
                    after.TopRow.Should().Be(origin.TopRow);
                    window.Session.SelectedRange.End.Col.Should().BeGreaterThan(selectionEnd.Col);
                }
                else
                {
                    after.TopRow.Should().BeGreaterThan(origin.TopRow, details);
                    after.LeftCol.Should().Be(origin.LeftCol);
                    window.Session.SelectedRange.End.Row.Should().BeGreaterThan(selectionEnd.Row);
                }
                window.MouseUp(edge, MouseButton.Left, RawInputModifiers.None);
                timer.IsEnabled.Should().BeFalse();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static T GetField<T>(MainWindow window, string name) =>
        (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
}
