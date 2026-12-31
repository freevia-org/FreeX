using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormulaReferenceDragScrollTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GripAtEdgeScrollsAndCommitsOnlyOnRelease(bool release)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]) { Width = 1120, Height = 720 };
            window.Show();
            try
            {
                var sheet = window.Session.ActiveSheet;
                var formulaCell = new CellAddress(sheet.Id, 5, 4);
                window.Session.SelectCell(formulaCell);
                window.BeginFormulaEditForTest(formulaCell, "=SUM(A1:B2)");
                typeof(MainWindow).GetMethod("RefreshShellForViewportPan", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.FormulaReferenceGripCountForTest.Should().Be(1);
                var grip = GetField<List<Border>>(window, "_formulaReferenceGripVisuals").Single();
                var start = grip.TranslatePoint(new Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), window)!.Value;
                var grid = window.SheetGridHostForTest;
                var edge = grid.TranslatePoint(new Point(130, grid.Bounds.Height + 2), window)!.Value;
                var lastRow = window.Session.Viewport.RowMetrics[^1].Row;
                window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseMove(edge, RawInputModifiers.LeftMouseButton);
                var timer = GetField<DispatcherTimer>(window, "_cellDragAutoScrollTimer");
                timer.IsEnabled.Should().BeTrue();
                var origin = window.Session.ViewportOrigin.TopRow;
                for (var i = 0; i < 3; i++)
                    Invoke(window, "ContinueCellDragAutoScroll");
                window.Session.ViewportOrigin.TopRow.Should().BeGreaterThan(origin);
                var preview = GetField<Border>(window, "_formulaReferenceDragPreviewVisual");
                preview.IsVisible.Should().BeTrue();
                preview.Parent.Should().Be(GetField<Canvas>(window, "_formulaReferenceGridOverlay"));

                if (release)
                {
                    window.MouseUp(edge, MouseButton.Left, RawInputModifiers.None);
                    var match = Regex.Match(window.FormulaBoxTextForTest ?? "", @"^=SUM\(A1:B(\d+)\)$");
                    match.Success.Should().BeTrue();
                    uint.Parse(match.Groups[1].Value).Should().BeGreaterThan(lastRow);
                }
                else
                {
                    typeof(MainWindow).GetMethod("FormulaReferenceDragPointerCaptureLost", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .Invoke(window, [null, null]);
                    window.FormulaBoxTextForTest.Should().Be("=SUM(A1:B2)");
                }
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

    private static void Invoke(MainWindow window, string name) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, []);
}
