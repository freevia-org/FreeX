using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using FreeX.App.Avalonia;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class WorksheetHatchZoomTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(CellFillPatternStyle.LightHorizontal)]
    [InlineData(CellFillPatternStyle.LightTrellis)]
    public async Task WorksheetHatchTileScalesWithZoom(CellFillPatternStyle pattern)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            var sheet = window.Session.Workbook.AddSheet("HatchZoom");
            window.Session.SelectSheet(sheet.Id);
            var cell = Cell.FromValue(new TextValue("Hatch"));
            cell.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle { FillPatternStyle = pattern });
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), cell);
            window.Session.UpdateViewportSize(881, 1440);

            double TileWidth(int zoom)
            {
                Assert.True(window.Session.SetZoomPercent(zoom).Success);
                var border = Descendants(window.RebuildSheetGridForTest()).OfType<WorksheetCellBorder>()
                    .Single(c => c.AutomationCoordinate == (1u, 1u));
                var brush = Assert.Single(Descendants(border).OfType<Rectangle>()
                    .Select(rect => rect.Fill).OfType<DrawingBrush>());
                Assert.Equal(TileMode.Tile, brush.TileMode);
                return brush.DestinationRect.Rect.Width;
            }

            var normal = TileWidth(100);
            var doubled = TileWidth(200);
            Assert.True(normal > 0);
            Assert.Equal(normal * 2, doubled, precision: 6);
        }, CancellationToken.None);
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        if (root is Decorator { Child: { } child })
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
        else if (root is Panel panel)
        {
            foreach (var item in panel.Children)
            {
                yield return item;
                foreach (var descendant in Descendants(item))
                    yield return descendant;
            }
        }
        else if (root is ContentControl { Content: Control content })
        {
            yield return content;
            foreach (var descendant in Descendants(content))
                yield return descendant;
        }
    }
}
