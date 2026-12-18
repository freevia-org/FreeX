using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.App.Services;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormulaTraceNavigationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ReplacingWorkbook_ClearsPreviousTraceArrows()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var arrows = (List<FormulaTraceArrow>)typeof(MainWindow)
                    .GetField("_formulaTraceArrows", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(window)!;
                var sheet = window.Session.ActiveSheet.Id;
                arrows.Add(new FormulaTraceArrow(new CellAddress(sheet, 1, 1), new CellAddress(sheet, 2, 1)));
                window.ReplaceSession(new WorkbookSessionFactory().CreateNew(600, 800, includeObjects: false));
                arrows.Should().BeEmpty();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SplitPaneTraceMarker_UsesPinnedCellGeometryForNavigation()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("SplitTrace");
            window.Session.SelectSheet(sheet.Id);
            var pinned = new CellAddress(sheet.Id, 1, 1);
            var target = new CellAddress(sheet.Id, 100, 26);
            sheet.SplitRow = 3;
            sheet.SplitColumn = 2;
            window.Session.SelectCell(new CellAddress(sheet.Id, 10, 5));
            sheet.ViewTopRow = 10;
            sheet.ViewLeftCol = 5;
            try
            {
                var arrows = (List<FormulaTraceArrow>)typeof(MainWindow)
                    .GetField("_formulaTraceArrows", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(window)!;
                arrows.Add(new FormulaTraceArrow(pinned, target));
                window.Session.UpdateViewportSize(881, 1440);
                window.Show();
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                window.UpdateLayout();

                var cell = window.GetVisualDescendants().OfType<Border>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == "Cell_A1");
                var point = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window);
                point.Should().NotBeNull();
                window.MouseMove(point!.Value, RawInputModifiers.None);
                window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
                window.Session.ActiveCell.Should().Be(target);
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
    public async Task ClickingTraceMarker_NavigatesToItsOtherEndpoint(bool crossSheet)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("TraceSource");
            var other = window.Session.Workbook.AddSheet("TraceTarget");
            window.Session.SelectSheet(sheet.Id);
            var visible = new CellAddress(sheet.Id, 2, 2);
            var target = crossSheet ? new CellAddress(other.Id, 3, 3) : new CellAddress(sheet.Id, 200, 3);
            try
            {
                var arrows = (List<FormulaTraceArrow>)typeof(MainWindow)
                    .GetField("_formulaTraceArrows", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(window)!;
                arrows.Add(new FormulaTraceArrow(visible, target));
                window.Show();
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                window.UpdateLayout();
                var cell = window.GetVisualDescendants().OfType<Border>()
                    .Single(control => AutomationProperties.GetAutomationId(control) == "Cell_B2");
                var point = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window);
                point.Should().NotBeNull();
                window.MouseMove(point!.Value, RawInputModifiers.None);
                window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
                window.Session.ActiveCell.Should().Be(target);
                window.Session.ActiveSheet.Id.Should().Be(target.Sheet);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
