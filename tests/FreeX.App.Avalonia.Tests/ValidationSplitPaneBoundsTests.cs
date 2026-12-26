using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ValidationSplitPaneBoundsTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false, 60, 30)]
    [InlineData(true, 120, 30)]
    public void PointerChoosesTheVisibleOccurrenceOfTheSelectedCellOrMerge(bool merged, double width, double height)
    {
        var sheet = new Workbook().AddSheet("Split");
        var address = new CellAddress(sheet.Id, 1, 1);
        if (merged)
            sheet.AddMergedRegion(new GridRange(address, new CellAddress(sheet.Id, 1, 2)));
        RowMetric[] rows = [new(1, 30, 0), new(2, 30, 30), new(3, 30, 60)];
        ColMetric[] columns = [new(1, 60, 0), new(2, 60, 60), new(3, 60, 120)];
        var viewport = new ViewportModel([], rows, columns, SplitPanes: new SplitPaneState(
            3, 3, rows[..2], columns[..2]));

        Assert.True(MainWindow.TryGetValidationOverlayBounds(viewport, sheet, address, false, 1,
            (address, new Point(15, 15)), out var left, out var top, out var actualWidth, out var actualHeight));
        Assert.Equal((0d, 0d, width, height), (left, top, actualWidth, actualHeight));
        Assert.True(MainWindow.TryGetValidationOverlayBounds(viewport, sheet, address, false, 1,
            (address, new Point(150, 75)), out left, out top, out actualWidth, out actualHeight));
        Assert.Equal((120d, 60d, width, height), (left, top, actualWidth, actualHeight));
        Assert.True(MainWindow.TryGetValidationOverlayBounds(viewport, sheet, address, false, 1,
            (address, new Point(150, 15)), out left, out top, out actualWidth, out actualHeight));
        Assert.Equal((120d, 0d, width, height), (left, top, actualWidth, actualHeight));
    }

    [Fact]
    public async Task ClickingScrollableCopy_PlacesDropdownAtThatCopy()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var address = new CellAddress(sheet.Id, 1, 1);
                sheet.DataValidations.Add(new DataValidation
                {
                    AppliesTo = new GridRange(address, address), Type = DvType.List,
                    Formula1 = "\"One,Two\"", ShowDropdown = true
                });
                Assert.True(window.Session.SetSplitPanes(3, 3).Success);
                window.Session.SelectCell(new CellAddress(sheet.Id, 3, 3));
                window.Session.SetViewportOrigin(1, 1);
                window.Session.UpdateViewportSize(881, 1440);
                window.Show();
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                typeof(MainWindow).GetMethod("RefreshShell",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                window.UpdateLayout();
                var copies = window.GetVisualDescendants().OfType<Border>()
                    .Where(c => AutomationProperties.GetAutomationId(c) == "Cell_A1")
                    .Select(c => (Cell: c, Origin: c.TranslatePoint(default, window)!.Value))
                    .OrderBy(c => c.Origin.X + c.Origin.Y).ToArray();
                Assert.True(copies.Length >= 2,
                    $"Copies {copies.Length}, split {window.Session.Viewport.SplitPanes?.Row}/{window.Session.Viewport.SplitPanes?.Column}, " +
                    $"rows {string.Join(',', window.Session.Viewport.RowMetrics.Take(4).Select(r => r.Row))}, " +
                    $"cols {string.Join(',', window.Session.Viewport.ColMetrics.Take(4).Select(c => c.Col))}");
                var last = copies[^1];
                var click = last.Origin + new Vector(last.Cell.Bounds.Width / 2, last.Cell.Bounds.Height / 2);
                window.MouseDown(click, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseUp(click, MouseButton.Left, RawInputModifiers.None);
                window.UpdateLayout();
                var dropdown = window.GetVisualDescendants().OfType<ComboBox>()
                    .Single(c => AutomationProperties.GetAutomationId(c) == "WorksheetDataValidationDropdown");
                var position = dropdown.TranslatePoint(default, window)!.Value;
                Assert.InRange(position.Y, last.Origin.Y - 1, last.Origin.Y + last.Cell.Bounds.Height + 1);
                Assert.True(position.X >= last.Origin.X);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }
}
