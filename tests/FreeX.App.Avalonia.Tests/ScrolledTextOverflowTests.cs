using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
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
