using FluentAssertions;
using FreeX.App.UI;
using FreeX.Core.Model;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FreeX.App.UI.Tests;

/// <summary>
/// R91-render-frozen-print-titles-5-2: the WPF Page Break Preview / Page Layout overlay
/// (GridView.Overlays.cs) used to compute its preview range as <c>PrintArea ?? PagePreviewRange</c>
/// -- where <c>GridView.PrintArea</c> only ever carries the FIRST configured
/// <c>_xlnm.Print_Area</c> region (<c>Sheet.PrintArea</c> is the first of <c>Sheet.PrintAreas</c>) --
/// so a sheet with more than one configured print area got its later regions dimmed/excluded from the
/// overlay even though they DO print and appear in the real PDF/print export
/// (<c>WorkbookExportPrintPlanner</c>) and in the Avalonia shell's own overlay. These tests cover
/// <see cref="GridView.ResolvePageBreakPreviewRanges"/>, the exact range-selection logic
/// <c>RenderWorksheetViewOverlay</c> feeds into <c>PageBreakPreviewLayoutPlanner.Calculate</c>.
/// </summary>
public sealed class R91_PageBreakPreviewMultiAreaTests
{
    private static GridRange Range(uint fromRow, uint fromCol, uint toRow, uint toCol)
    {
        var sheetId = SheetId.New();
        return new GridRange(new CellAddress(sheetId, fromRow, fromCol), new CellAddress(sheetId, toRow, toCol));
    }

    private static GridView CreateMultiAreaGrid(WorksheetViewMode viewMode, out GridRange areaA, out GridRange areaB)
    {
        areaA = Range(1, 1, 3, 2);
        areaB = Range(1, 5, 3, 6);
        var viewport = new ViewportModel(
            [],
            [new RowMetric(1, 50, 0), new RowMetric(2, 50, 50), new RowMetric(3, 50, 100)],
            Enumerable.Range(0, 8).Select(index => new ColMetric((uint)index + 1, 50, index * 50)).ToArray());
        var grid = new GridView
        {
            Width = 400,
            Height = 160,
            ShowHeaders = false,
            ShowGridLines = false,
            ShowRulers = true,
            WorksheetViewMode = viewMode,
            PrintArea = areaA,
            PrintAreas = [areaA, areaB],
            PaperSize = WorksheetPaperSize.Letter,
            PageOrientation = WorksheetPageOrientation.Portrait,
            PageMargins = WorksheetPageMargins.Normal,
            Viewport = viewport
        };
        grid.Measure(new Size(400, 160));
        grid.Arrange(new Rect(0, 0, 400, 160));
        grid.UpdateLayout();
        return grid;
    }

    [Fact]
    public void PageBreakPreview_DrawsBoundaryForEveryConfiguredPrintArea()
    {
        WpfTestThread.Run(() =>
        {
            var grid = CreateMultiAreaGrid(WorksheetViewMode.PageBreakPreview, out _, out _);
            var bitmap = new RenderTargetBitmap(400, 160, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(grid);

            var foundBlueBoundary = false;
            for (var y = 20; y < 130 && !foundBlueBoundary; y++)
            for (var x = 299; x <= 301; x++)
            {
                var pixel = new byte[4];
                bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
                var blue = pixel[0];
                var green = pixel[1];
                var red = pixel[2];
                if (pixel[3] > 128 && blue > green + 30 && blue > red + 50)
                {
                    foundBlueBoundary = true;
                    break;
                }
            }

            foundBlueBoundary.Should().BeTrue("the later configured print area needs the same visible boundary as the first");
        });
    }

    [Fact]
    public void PageLayout_HitTestsMarginGuideOnSecondConfiguredPrintArea()
    {
        WpfTestThread.Run(() =>
        {
            var grid = CreateMultiAreaGrid(WorksheetViewMode.PageLayout, out _, out var areaB);
            var guide = FreeX.App.Presentation.PageLayout.PageMarginGuideLayoutPlanner.CalculateGuide(
                grid.Viewport!,
                areaB,
                grid.ActualRowHeaderWidth,
                grid.EffectiveColHeaderHeight,
                grid.PaperSize,
                grid.PageOrientation,
                grid.PageMargins);

            guide.Should().NotBeNull();
            var point = new Point(guide!.Value.MarginLeft, (guide.Value.Top + guide.Value.Bottom) / 2);

            var bitmap = new RenderTargetBitmap(400, 160, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(grid);
            var foundBlueGuide = false;
            var guideX = (int)Math.Round(guide.Value.MarginLeft);
            for (var y = (int)guide.Value.Top; y < (int)guide.Value.Bottom && !foundBlueGuide; y++)
            for (var x = guideX - 1; x <= guideX + 1; x++)
            {
                var pixel = new byte[4];
                bitmap.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
                if (pixel[3] > 128 && pixel[0] > pixel[1] + 30 && pixel[0] > pixel[2] + 50)
                {
                    foundBlueGuide = true;
                    break;
                }
            }

            foundBlueGuide.Should().BeTrue("the later configured print area needs visible margin guides");

            var hit = grid.HitTestPageMarginGuide(point);

            hit.Should().NotBeNull();
            hit!.Value.Range.Should().Be(areaB);
            hit.Value.Edge.Should().Be(WorksheetPageMarginEdge.Left);
        });
    }

    [Fact]
    public void MultiAreaPrintAreas_PrefersFullListOverSingleRangeFallbacks()
    {
        var areaA = Range(1, 1, 10, 4);
        var areaB = Range(1, 6, 10, 8);
        var singlePrintArea = Range(1, 1, 5, 5);

        var resolved = GridView.ResolvePageBreakPreviewRanges(
            printAreas: [areaA, areaB],
            printArea: singlePrintArea,
            pagePreviewRange: null);

        resolved.Should().BeEquivalentTo([areaA, areaB],
            "with a configured multi-area print range every area must be paginated/un-masked, not just the first");
    }

    [Fact]
    public void NoMultiAreaList_FallsBackToSinglePrintArea_NoRegression()
    {
        var singlePrintArea = Range(1, 1, 5, 5);

        var resolved = GridView.ResolvePageBreakPreviewRanges(
            printAreas: null,
            printArea: singlePrintArea,
            pagePreviewRange: null);

        resolved.Should().ContainSingle().Which.Should().Be(singlePrintArea);
    }

    [Fact]
    public void EmptyMultiAreaList_FallsBackToSinglePrintArea_NoRegression()
    {
        // Sheet.PrintAreas is never null (empty list when unset) -- confirm an empty (as opposed to
        // null) list is treated the same as "no multi-area list configured".
        var singlePrintArea = Range(1, 1, 5, 5);

        var resolved = GridView.ResolvePageBreakPreviewRanges(
            printAreas: [],
            printArea: singlePrintArea,
            pagePreviewRange: null);

        resolved.Should().ContainSingle().Which.Should().Be(singlePrintArea);
    }

    [Fact]
    public void NoPrintAreaEither_FallsBackToPagePreviewRange_NoRegression()
    {
        var pagePreviewRange = Range(1, 1, 20, 20);

        var resolved = GridView.ResolvePageBreakPreviewRanges(
            printAreas: null,
            printArea: null,
            pagePreviewRange: pagePreviewRange);

        resolved.Should().ContainSingle().Which.Should().Be(pagePreviewRange);
    }

    [Fact]
    public void NothingConfigured_ReturnsNull_NoRegression()
    {
        GridView.ResolvePageBreakPreviewRanges(printAreas: null, printArea: null, pagePreviewRange: null)
            .Should().BeNull();
    }
}
