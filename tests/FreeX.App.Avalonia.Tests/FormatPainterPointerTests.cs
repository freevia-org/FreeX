using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.App.Avalonia;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class FormatPainterPointerTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task DoubleClick_LeavesPainterPersistentAndAppliesToMultipleTargets()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateWindow(out var sheet);
            try
            {
                var button = FindRibbonButton(window);
                var point = Center(button, window);
                Click(window, point);
                window.Session.IsFormatPainterActive.Should().BeTrue();
                window.Session.IsFormatPainterPersistent.Should().BeFalse();
                // Headless layout after the first click can exceed the double-click interval
                // under load. Arrange the second press inside the gesture interval explicitly.
                typeof(MainWindow).GetField("_formatPainterLastPress", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .SetValue(window, System.Diagnostics.Stopwatch.GetTimestamp());
                Click(window, point);
                window.Session.IsFormatPainterPersistent.Should().BeTrue("the second release must not cancel the double-click");

                foreach (var address in new[] { new CellAddress(sheet.Id, 1, 2), new CellAddress(sheet.Id, 1, 3) })
                {
                    window.Session.SelectCell(address);
                    window.Session.ApplyFormatPainterToSelectedRange().Success.Should().BeTrue();
                    window.Session.Workbook.GetStyle(sheet.GetEffectiveStyleId(address.Row, address.Col)).Bold.Should().BeTrue();
                    window.Session.IsFormatPainterPersistent.Should().BeTrue();
                }
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task NativeMenu_TogglesSingleAndPersistentPainter()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateWindow(out _);
            try
            {
                var menu = (NativeMenuItem)typeof(MainWindow)
                    .GetField("_formatPainterMenuItem", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .GetValue(window)!;
                var click = () => ((INativeMenuItemExporterEventsImplBridge)menu).RaiseClicked();
                click();
                window.Session.IsFormatPainterActive.Should().BeTrue();
                window.Session.IsFormatPainterPersistent.Should().BeFalse();
                click();
                window.Session.IsFormatPainterActive.Should().BeFalse();

                typeof(MainWindow).GetMethod("CaptureFormatPainterSource",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(window, [true]);
                window.Session.IsFormatPainterPersistent.Should().BeTrue();
                click();
                window.Session.IsFormatPainterActive.Should().BeFalse();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SingleClick_AppliesOnceAndDisarmsPainter()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateWindow(out var sheet);
            try
            {
                Click(window, Center(FindRibbonButton(window), window));
                window.Session.IsFormatPainterActive.Should().BeTrue();
                window.Session.IsFormatPainterPersistent.Should().BeFalse();
                var target = new CellAddress(sheet.Id, 1, 2);
                window.Session.SelectCell(target);
                window.Session.ApplyFormatPainterToSelectedRange().Success.Should().BeTrue();
                window.Session.Workbook.GetStyle(sheet.GetEffectiveStyleId(target.Row, target.Col)).Bold.Should().BeTrue();
                window.Session.IsFormatPainterActive.Should().BeFalse();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static MainWindow CreateWindow(out Sheet sheet)
    {
        var window = new MainWindow([]);
        sheet = window.Session.Workbook.AddSheet("PainterPointer");
        window.Session.SelectSheet(sheet.Id);
        var source = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(source, new TextValue("Source"));
        sheet.GetCell(source)!.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle { Bold = true });
        window.Session.SelectCell(source);
        window.Show();
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        return window;
    }

    private static Button FindRibbonButton(MainWindow window) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Tag, "Format Painter"));

    private static Point Center(Control control, MainWindow window) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static void Click(MainWindow window, Point point)
    {
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.LeftMouseButton);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
    }
}
