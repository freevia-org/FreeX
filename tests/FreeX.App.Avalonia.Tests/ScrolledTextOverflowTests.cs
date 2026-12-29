using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Avalonia.Threading;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class ScrolledTextOverflowTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task TextOverflowCannotCrossVerticalSplitInEitherDirection()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("SplitOverflow");
                const string left = "Left pane text extending across the divider";
                const string right = "Right aligned text extending across the divider";
                var rightAddress = new CellAddress(sheet.Id, 2, 3);
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue(left));
                sheet.SetCell(rightAddress, new TextValue(right));
                sheet.GetCell(rightAddress)!.StyleId = window.Session.Workbook.RegisterStyle(
                    new CellStyle { HorizontalAlignment = HorizontalAlignment.Right });
                window.Session.SelectSheet(sheet.Id);
                window.Session.SelectCell(new CellAddress(sheet.Id, 1, 3));
                window.Session.UpdateViewportSize(120, 500);
                OverflowTexts((Grid)window.RebuildSheetGridForTest()).Should().Contain(left).And.Contain(right);

                sheet.SplitColumn = 3;
                sheet.ViewLeftCol = 3;
                window.Session.UpdateViewportSize(121, 500);
                window.Session.Viewport.SplitPanes.Should().NotBeNull();
                OverflowTexts((Grid)window.RebuildSheetGridForTest()).Should().NotContain(left).And.NotContain(right);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeftScrolledTextStopsAtAnOccupiedInterveningCell(bool blocked)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("ScrolledOverflow");
                const string text = "Long text extending across several empty worksheet columns after scrolling";
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue(text));
                if (blocked)
                    sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Block"));
                window.Session.SelectSheet(sheet.Id);
                window.Session.UpdateViewportSize(120, 260);
                window.Session.SetViewportOrigin(1, 3);

                OverflowTexts((Grid)window.RebuildSheetGridForTest()).Contains(text).Should().Be(!blocked);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(HorizontalAlignment.General)]
    [InlineData(HorizontalAlignment.Right)]
    [InlineData(HorizontalAlignment.Center)]
    public async Task RightToLeftTextFromAnEarlierColumnCanEnterTheViewport(HorizontalAlignment alignment)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("RtlOverflow");
                sheet.IsRightToLeft = true;
                var address = new CellAddress(sheet.Id, 1, 1);
                const string text = "Long text extending into subsequent right-to-left worksheet columns";
                sheet.SetCell(address, new TextValue(text));
                sheet.GetCell(address)!.StyleId = window.Session.Workbook.RegisterStyle(
                    new CellStyle { HorizontalAlignment = alignment });
                window.Session.SelectSheet(sheet.Id);
                window.Session.UpdateViewportSize(120, 260);
                window.Session.SetViewportOrigin(1, 3);

                OverflowTexts((Grid)window.RebuildSheetGridForTest()).Should().Contain(text);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(HorizontalAlignment.Left, true)]
    [InlineData(HorizontalAlignment.Center, true)]
    [InlineData(HorizontalAlignment.Right, false)]
    public async Task RightToLeftTextFromALaterColumnCanOnlyOverflowTowardTheViewportWhenAligned(
        HorizontalAlignment alignment, bool expected)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("RtlLaterOverflow");
                sheet.IsRightToLeft = true;
                window.Session.SelectSheet(sheet.Id);
                window.Session.UpdateViewportSize(120, 260);
                var column = window.Session.Viewport.ColMetrics[^1].Col + 1;
                var address = new CellAddress(sheet.Id, 1, column);
                const string text = "Long text entering from a later right-to-left worksheet column";
                sheet.SetCell(address, new TextValue(text));
                sheet.GetCell(address)!.StyleId = window.Session.Workbook.RegisterStyle(
                    new CellStyle { HorizontalAlignment = alignment });
                window.Session.SetViewportOrigin(1, 2);
                window.Session.SetViewportOrigin(1, 1);

                OverflowTexts((Grid)window.RebuildSheetGridForTest()).Contains(text).Should().Be(expected);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(HorizontalAlignment.General, true)]
    [InlineData(HorizontalAlignment.Right, true)]
    [InlineData(HorizontalAlignment.Left, false)]
    public async Task RightToLeftVisibleTextOverflowsOnTheAlignedPhysicalSide(
        HorizontalAlignment alignment, bool towardPhysicalLeft)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("RtlVisibleOverflow");
                sheet.IsRightToLeft = true;
                var address = new CellAddress(sheet.Id, 1, 3);
                const string text = "Long text extending beyond the cell on a right-to-left worksheet";
                sheet.SetCell(address, new TextValue(text));
                sheet.GetCell(address)!.StyleId = window.Session.Workbook.RegisterStyle(
                    new CellStyle { HorizontalAlignment = alignment });
                window.Session.SelectSheet(sheet.Id);
                window.Show();
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                window.RefreshShellForTest();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var grid = window.SheetGridHostForTest.GetVisualDescendants().OfType<WorksheetGridSurface>().Single();
                var source = grid.GetVisualDescendants().OfType<WorksheetCellBorder>()
                    .Single(border => border.AutomationCoordinate == (1u, 3u));
                var extension = grid.Children.OfType<Canvas>()
                    .Where(canvas => AutomationProperties.GetAutomationId(canvas) == "WorksheetCellTextOverflowOverlay")
                    .SelectMany(canvas => canvas.Children.OfType<Canvas>())
                    .Single(canvas => canvas.Children.OfType<TextBlock>().Any(block => block.Text == text));
                var sourceBounds = new Rect(source.Bounds.Size).TransformToAABB(source.TransformToVisual(window)!.Value);
                var extensionBounds = new Rect(extension.Bounds.Size).TransformToAABB(extension.TransformToVisual(window)!.Value);
                if (towardPhysicalLeft)
                    extensionBounds.Right.Should().BeLessThanOrEqualTo(sourceBounds.Left + 1);
                else
                    extensionBounds.Left.Should().BeGreaterThanOrEqualTo(sourceBounds.Right - 1);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ScrolledTextCanEnterTheRightSplitBandFromItsOwnLeftEdge()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("SplitScrolledOverflow");
                const string text = "Long text entering the scrolling split pane from column C";
                sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue(text));
                window.Session.SelectSheet(sheet.Id);
                window.Session.UpdateViewportSize(120, 500);
                window.Session.SetSplitPanes(null, 3u).Success.Should().BeTrue();
                window.Session.SetViewportOrigin(1, 4);

                OverflowTexts((Grid)window.RebuildSheetGridForTest()).Should().Contain(text);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RightAlignedTextCanEnterFromBeyondTheRightEdge()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("RightOverflow");
                window.Session.SelectSheet(sheet.Id);
                window.Session.UpdateViewportSize(120, 260);
                var last = window.Session.Viewport.ColMetrics[^1].Col;
                var address = new CellAddress(sheet.Id, 1, last + 1);
                const string text = "Right aligned text extending into the visible worksheet columns";
                sheet.SetCell(address, new TextValue(text));
                sheet.GetCell(address)!.StyleId = window.Session.Workbook.RegisterStyle(
                    new CellStyle { HorizontalAlignment = HorizontalAlignment.Right });
                window.Session.SetViewportOrigin(1, 2);
                window.Session.SetViewportOrigin(1, 1);

                OverflowTexts((Grid)window.RebuildSheetGridForTest()).Should().Contain(text);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(1u, false)]
    [InlineData(2u, true)]
    public async Task ScrolledTextCannotCrossFrozenDivider(uint sourceColumn, bool expected)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("FrozenOverflow");
                sheet.FrozenCols = 1;
                const string text = "Long text extending across the scrolling worksheet columns";
                sheet.SetCell(new CellAddress(sheet.Id, 1, sourceColumn), new TextValue(text));
                window.Session.SelectSheet(sheet.Id);
                window.Session.UpdateViewportSize(120, 400);
                window.Session.SetViewportOrigin(1, 4);
                OverflowTexts((Grid)window.RebuildSheetGridForTest()).Contains(text).Should().Be(expected);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task HiddenColumnsDoNotBlockOverflowAndEditsInvalidateTheIndex()
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("HiddenOverflow");
                const string text = "Long text extending across the visible worksheet columns";
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue(text));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Hidden blocker"));
                sheet.HiddenCols.Add(2);
                window.Session.SelectSheet(sheet.Id);
                window.Session.UpdateViewportSize(120, 260);
                window.Session.SetViewportOrigin(1, 3);
                OverflowTexts((Grid)window.RebuildSheetGridForTest()).Should().Contain(text);

                sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Visible blocker"));
                window.Session.SetViewportOrigin(1, 4);
                OverflowTexts((Grid)window.RebuildSheetGridForTest()).Should().NotContain(text);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static IEnumerable<string?> OverflowTexts(Grid grid) => grid.Children.OfType<Grid>()
        .SelectMany(OverflowTexts)
        .Concat(grid.Children.OfType<Canvas>()
        .Where(canvas => AutomationProperties.GetAutomationId(canvas) == "WorksheetCellTextOverflowOverlay")
        .SelectMany(canvas => canvas.Children.OfType<Canvas>())
        .SelectMany(canvas => canvas.Children.OfType<TextBlock>())
        .Select(text => text.Text));
}
