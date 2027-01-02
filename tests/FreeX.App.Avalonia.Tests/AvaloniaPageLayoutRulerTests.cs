using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaPageLayoutRulerTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task PageLayoutRuler_TogglesAndStaysOutOfPageBreakPreview()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateWindow();
            try
            {
                Invoke(window, "SetPageLayoutView");
                var pageLayout = Find<Canvas>(window, "PageLayoutOverlay");
                pageLayout.Should().NotBeNull();
                pageLayout!.Children.OfType<TextBlock>().Should().BeEmpty();
                var ruler = Find<Canvas>(window, "PageLayoutMarginRuler");
                ruler.Should().NotBeNull();
                ruler!.Children.OfType<Line>().Should().HaveCount(4);
                ruler.Children.OfType<Rectangle>().Should().HaveCount(4);

                Invoke(window, "ToggleShowRulers");
                window.Session.IsShowingRulers.Should().BeFalse();
                Find<Canvas>(window, "PageLayoutOverlay").Should().NotBeNull();
                Find<Canvas>(window, "PageLayoutMarginRuler").Should().BeNull();

                Invoke(window, "ToggleShowRulers");
                Find<Canvas>(window, "PageLayoutMarginRuler").Should().NotBeNull();
                Invoke(window, "TogglePageBreakPreview");
                Find<Canvas>(window, "PageBreakPreviewOverlay").Should().NotBeNull();
                Find<Canvas>(window, "PageLayoutMarginRuler").Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task SplitPanes_RenderPageSurfacesAndRulersInSeparateClippedCanvases()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateWindow();
            try
            {
                window.Session.SetSplitPanes(3, 3).Success.Should().BeTrue();
                window.Session.SetViewportOrigin(8, 5);
                Invoke(window, "SetPageLayoutView");
                window.UpdateLayout();

                var overlay = Find<Canvas>(window, "PageLayoutOverlay");
                overlay.Should().NotBeNull();
                var panes = overlay!.Children.OfType<Canvas>().ToArray();
                panes.Should().HaveCount(4);
                panes.Should().OnlyContain(pane => pane.ClipToBounds);
                panes.SelectMany(pane => pane.Children.OfType<Canvas>())
                    .Should().NotBeEmpty("each visible printed page has its own margin ruler");
                var clippedRuler = panes[0].Children.OfType<Canvas>().First();
                var guide = (PageMarginGuideLayout)clippedRuler.GetType().GetProperty("Guide")!.GetValue(clippedRuler)!;
                guide.MarginRight.Should().BeGreaterThan(clippedRuler.Width);
                var hitTest = clippedRuler.GetType().GetMethod("HitTestMargin")!;
                hitTest.Invoke(clippedRuler, [new Point(guide.MarginRight, (guide.Top + guide.Bottom) / 2)])
                    .Should().BeNull("a margin line clipped outside this pane cannot capture a pointer in another pane");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task PartiallyVisiblePage_StillShowsMarginGuides()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateWindow();
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.SetPrintAreas([new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 100, 15))]);
                Invoke(window, "SetPageLayoutView");
                window.UpdateLayout();
                Find<Canvas>(window, "PageLayoutMarginRuler").Should().NotBeNull();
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
    public async Task MultiplePrintedPages_HaveSeparateMarginGuides()
    {
        await Session.Dispatch(() =>
        {
            var window = CreateWindow();
            try
            {
                window.Session.ActiveSheet.RowPageBreaks.Add(8);
                Invoke(window, "SetPageLayoutView");
                window.UpdateLayout();

                var first = Find<Canvas>(window, "PageLayoutMarginRuler");
                var second = Find<Canvas>(window, "PageLayoutMarginRuler-2");
                first.Should().NotBeNull();
                second.Should().NotBeNull();
                var firstTop = first!.Children.OfType<Rectangle>().Single(
                    c => AutomationProperties.GetAutomationId(c) == "PageLayoutMarginTop").GetValue(Canvas.TopProperty);
                var secondTop = second!.Children.OfType<Rectangle>().Single(
                    c => AutomationProperties.GetAutomationId(c) == "PageLayoutMarginTop-2").GetValue(Canvas.TopProperty);
                secondTop.Should().BeGreaterThan(firstTop);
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
    public async Task DraggingTheLeftMarginHandle_PreviewsThenCommitsAnUndoableMarginEdit()
    {
        await Session.Dispatch(async () =>
        {
            var window = CreateWindow();
            try
            {
                Invoke(window, "SetPageLayoutView");
                await Dispatcher.UIThread.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.Background);
                var sheet = window.Session.ActiveSheet;
                var margins = sheet.PageMargins;
                var ruler = Find<Canvas>(window, "PageLayoutMarginRuler")!;
                var handle = Find<Rectangle>(window, "PageLayoutMarginLeft")!;
                handle.Bounds.Width.Should().BeGreaterThan(0);
                var start = handle.TranslatePoint(
                    new Point(handle.Bounds.Width / 2, handle.Bounds.Height / 2), window)!.Value;
                var end = new Point(start.X + 24, start.Y);
                var originalLeft = Canvas.GetLeft(handle);

                window.MouseMove(start, RawInputModifiers.None);
                window.MouseDown(start, MouseButton.Left, RawInputModifiers.LeftMouseButton);
                window.MouseMove(end, RawInputModifiers.LeftMouseButton);

                var previewHandle = ruler.Children.OfType<Rectangle>().Single(
                    child => AutomationProperties.GetAutomationId(child) == "PageLayoutMarginLeft");
                Canvas.GetLeft(previewHandle).Should().BeGreaterThan(originalLeft);
                sheet.PageMargins.Should().Be(margins);

                window.MouseUp(end, MouseButton.Left, RawInputModifiers.None);

                sheet.PageMargins.Left.Should().BeGreaterThan(margins.Left);
                (sheet.PageMargins with { Left = margins.Left }).Should().Be(margins);
                window.Session.UndoLastEdit().Success.Should().BeTrue();
                sheet.PageMargins.Should().Be(margins);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static MainWindow CreateWindow()
    {
        var window = new MainWindow([]);
        var sheet = window.Session.ActiveSheet;
        sheet.SetPrintAreas([new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 14, 7))]);
        window.Show();
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        return window;
    }

    private static void Invoke(MainWindow window, string method) =>
        typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, []);

    private static T? Find<T>(MainWindow window, string automationId) where T : Control =>
        window.GetVisualDescendants().OfType<T>().SingleOrDefault(
            control => AutomationProperties.GetAutomationId(control) == automationId);
}
