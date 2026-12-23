using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class MergedCellAnchorInteractionTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VisibleMergeFragment_UsesAnchorForTooltipAndHyperlink(bool scrollAnchorOut)
    {
        await Session.Dispatch(async () =>
        {
            var window = CreateWindow(out var sheet, out var anchor);
            try
            {
                sheet.Hyperlinks[anchor] = "F20";
                sheet.HyperlinkMetadata[anchor] = new HyperlinkMetadata(
                    HyperlinkTargetKind.PlaceInThisDocument, ScreenTip: "Anchor destination");
                await RefreshAsync(window, scrollAnchorOut);
                var fragment = FindFragment(window);
                ToolTip.GetTip(fragment).Should().Be("Anchor destination");

                var modifier = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
                Click(window, fragment, modifier);
                await DrainAsync();
                window.Session.ActiveCell.Should().Be(new CellAddress(sheet.Id, 20, 6));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VisibleMergeFragment_SelectsAnchor(bool scrollAnchorOut)
    {
        await Session.Dispatch(async () =>
        {
            var window = CreateWindow(out _, out var anchor);
            try
            {
                await RefreshAsync(window, scrollAnchorOut);
                Click(window, FindFragment(window), RawInputModifiers.None);
                await DrainAsync();
                window.Session.ActiveCell.Should().Be(anchor);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VisibleMergeFragment_DoubleClickEditsAnchor(bool scrollAnchorOut)
    {
        await Session.Dispatch(async () =>
        {
            var window = CreateWindow(out var sheet, out var anchor);
            try
            {
                await RefreshAsync(window, scrollAnchorOut);
                var point = FragmentPoint(window, FindFragment(window));
                ClickPoint(window, point, RawInputModifiers.None);
                // Rendering the selection can exceed the double-click interval on a loaded test host.
                // Supply the first press time immediately before delivering the second pointer event.
                typeof(MainWindow).GetField("_lastCellPointerPressTimestamp", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(window, System.Diagnostics.Stopwatch.GetTimestamp());
                ClickPoint(window, point, RawInputModifiers.None);
                await DrainAsync();

                window.InlineCellEditorTextForTest.Should().Be("Merged text");
                window.RaiseInlineCellEditorTextInputForTest("!");
                var editedText = window.InlineCellEditorTextForTest;
                editedText.Should().Contain("!");
                window.RaiseInlineCellEditorKeyDownForTest(new KeyEventArgs { Key = Key.Enter });
                sheet.GetValue(anchor).Should().Be(new TextValue(editedText!));
                sheet.GetValue(new CellAddress(sheet.Id, 7, 2)).Should().Be(BlankValue.Instance);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);
    }

    private static MainWindow CreateWindow(out Sheet sheet, out CellAddress anchor)
    {
        var window = new MainWindow([]);
        sheet = window.Session.Workbook.AddSheet("MergedAnchorFixture");
        window.Session.SelectSheet(sheet.Id);
        anchor = new CellAddress(sheet.Id, 5, 2);
        sheet.SetCell(anchor, new TextValue("Merged text"));
        sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 10, 2)));
        window.Show();
        window.Measure(new Size(1120, 720));
        window.Arrange(new Rect(0, 0, 1120, 720));
        return window;
    }

    private static async Task RefreshAsync(MainWindow window, bool scrollAnchorOut)
    {
        window.Session.SetViewportOrigin(scrollAnchorOut ? 7u : 5u, 1);
        typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, ["Ready"]);
        await DrainAsync();
        window.UpdateLayout();
    }

    private static WorksheetCellBorder FindFragment(MainWindow window)
    {
        var viewport = window.Session.Viewport;
        var rowIndex = viewport.RowMetrics.ToList().FindIndex(metric => metric.Row == 7);
        var colIndex = viewport.ColMetrics.ToList().FindIndex(metric => metric.Col == 2);
        rowIndex.Should().BeGreaterThanOrEqualTo(0);
        colIndex.Should().BeGreaterThanOrEqualTo(0);
        var headerOffset = window.Session.IsShowingHeadings ? 1 : 0;
        var row = rowIndex + headerOffset;
        var col = colIndex + headerOffset;
        return window.GetVisualDescendants().OfType<WorksheetCellBorder>().Single(cell =>
            Grid.GetRow(cell) <= row && row < Grid.GetRow(cell) + Grid.GetRowSpan(cell) &&
            Grid.GetColumn(cell) <= col && col < Grid.GetColumn(cell) + Grid.GetColumnSpan(cell));
    }

    private static Point FragmentPoint(MainWindow window, Control cell)
    {
        cell.Bounds.Width.Should().BeGreaterThan(0);
        cell.Bounds.Height.Should().BeGreaterThan(0);
        // Avoid the selection border and fill handle, which have separate double-click actions.
        return cell.TranslatePoint(
            new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value;
    }

    private static void Click(MainWindow window, Control cell, RawInputModifiers modifiers) =>
        ClickPoint(window, FragmentPoint(window, cell), modifiers);

    private static void ClickPoint(MainWindow window, Point point, RawInputModifiers modifiers)
    {
        window.MouseMove(point, RawInputModifiers.None);
        window.MouseDown(point, MouseButton.Left, modifiers | RawInputModifiers.LeftMouseButton);
        window.MouseUp(point, MouseButton.Left, modifiers);
    }

    private static async Task DrainAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }
}
