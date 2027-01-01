using System.Threading;
using System.Threading.Tasks;

using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

/// <summary>
/// Excel's surface family and cylinder/cone/pyramid columns: the Avalonia host paints the shared
/// band-coloured surface geometry and the projected column shapes instead of a colored matrix and
/// plain boxes.
/// </summary>
[Collection("AvaloniaHeadless")]
public sealed class AvaloniaSurfaceAndShapeChartTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public async Task ThreeDSurface_PaintsBandColouredPolygons_AxisLabels_AndBandLegend()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.ThreeDSurface,
                ShowLegend = true,
                LegendPosition = ChartLegendPosition.Right,
                YAxisMinimum = 0,
                YAxisMaximum = 30,
                YAxisMajorUnit = 10,
            };
            var canvas = Render(chart, [[1, 12, 25], [4, 18, 29]]);

            var palette = AvaloniaChartRenderer.BuildThemePalette(WorkbookTheme.Office);
            var fills = canvas.Children.OfType<Polygon>()
                .Select(p => (p.Fill as ISolidColorBrush)?.Color)
                .Where(c => c is not null)
                .Select(c => new CellColor(c!.Value.R, c.Value.G, c.Value.B))
                .ToHashSet();
            fills.Should().Contain([palette[0], palette[1], palette[2]], "each value band takes the next series colour");
            canvas.Children.OfType<Polygon>().Count(p => p.Fill is ISolidColorBrush).Should().BeGreaterThan(8, "the surface is drawn as band pieces");

            var texts = canvas.Children.OfType<TextBlock>().Select(t => t.Text).ToList();
            texts.Should().Contain(["0-10", "10-20", "20-30"]);
            texts.Should().Contain(["A", "C", "North", "South", "0", "30"]);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ThreeDSurface_AppliesIndexedBandFormatToMeshAndLegend()
    {
        await Session.Dispatch(() =>
        {
            var fill = new CellColor(240, 20, 180);
            var border = new CellColor(10, 200, 230);
            var chart = new ChartModel
            {
                Type = ChartType.ThreeDSurface,
                ShowLegend = true,
                LegendPosition = ChartLegendPosition.Right,
                YAxisMinimum = 0,
                YAxisMaximum = 30,
                YAxisMajorUnit = 10,
                SurfaceBandFormats =
                [
                    new ChartSurfaceBandFormatModel(1, new ChartSurfaceFormatModel
                    {
                        FillColor = fill,
                        BorderColor = border,
                        BorderThickness = 2.25
                    }),
                    new ChartSurfaceBandFormatModel(2, new ChartSurfaceFormatModel
                    {
                        NoFill = true
                    })
                ]
            };

            var canvas = Render(chart, [[1, 12, 25], [4, 18, 29]]);
            var fillColor = Color.FromRgb(fill.R, fill.G, fill.B);
            var borderColor = Color.FromRgb(border.R, border.G, border.B);

            canvas.Children.OfType<Polygon>().Any(p =>
                    p.Fill is ISolidColorBrush fillBrush
                    && fillBrush.Color == fillColor
                    && p.Stroke is ISolidColorBrush strokeBrush
                    && strokeBrush.Color == borderColor
                    && p.StrokeThickness == 2.25)
                .Should().BeTrue();
            canvas.Children.OfType<Rectangle>().Any(r =>
                    r.Fill is ISolidColorBrush fillBrush && fillBrush.Color == fillColor)
                .Should().BeTrue("the band legend swatch uses the same explicit format as the mesh");
            canvas.Children.OfType<Rectangle>().Any(r => r.Fill == Brushes.Transparent)
                .Should().BeTrue("an explicitly unfilled band has a transparent legend swatch");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CylinderColumns_ArePaintedAsProjectedFaces_NotRectangles()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.ThreeDColumn, ShowLegend = false, BarShape = ChartBarShape.Cylinder };
            var box = new ChartModel { Type = ChartType.ThreeDColumn, ShowLegend = false };

            var cylinders = Render(chart, [[10, 20, 30]]);
            var boxes = Render(box, [[10, 20, 30]]);

            var palette = AvaloniaChartRenderer.BuildThemePalette(WorkbookTheme.Office);
            bool IsSeriesRect(Rectangle r) => r.Fill is ISolidColorBrush b && b.Color.R == palette[0].R && b.Color.G == palette[0].G && b.Color.B == palette[0].B;
            boxes.Children.OfType<Rectangle>().Count(IsSeriesRect).Should().Be(3);
            cylinders.Children.OfType<Rectangle>().Count(IsSeriesRect).Should().Be(0);
            cylinders.Children.OfType<Polygon>().Count(p => p.Points.Count > 4).Should().Be(3, "one visible top ellipse per column");
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ShapedColumns_UseOneAuthoredOutlinePerSolid()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.ThreeDColumn, ShowLegend = false, BarShape = ChartBarShape.Cylinder
            };
            chart.SeriesFormats.Add(new ChartSeriesFormat(0,
                StrokeColor: new CellColor(210, 30, 45), StrokeThickness: 3));
            chart.PointFillColors.Add(new ChartPointFillFormat(0, 1, NoLine: true));
            var canvas = Render(chart, [[10, 20, 30]]);
            var outlines = canvas.Children.OfType<Polygon>()
                .Where(p => p.StrokeThickness == 3).ToArray();
            outlines.Should().HaveCount(2, "the middle point explicitly has no border");
            foreach (var outline in outlines)
            {
                outline.Fill.Should().BeNull();
                ((ISolidColorBrush)outline.Stroke!).Color.Should().Be(Color.FromRgb(210, 30, 45));
            }
        }, CancellationToken.None);
    }

    private static Canvas Render(ChartModel chart, double?[][] rows)
    {
        var request = new ChartLayoutRequest
        {
            Chart = chart,
            Categories = ["A", "B", "C"],
            Series = rows.Select((values, i) => new ChartSeriesData
            {
                SeriesIndex = i,
                Name = i == 0 ? "North" : "South",
                Values = values,
            }).ToList(),
            PlotArea = new PlotRect(10, 10, 380, 260),
            TextMeasurer = new AvaloniaTextMeasurer(),
            ChartWidth = 400,
            ChartHeight = 280,
        };

        return new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(ChartLayoutEngine.Layout(request), 400, 280);
    }
}
