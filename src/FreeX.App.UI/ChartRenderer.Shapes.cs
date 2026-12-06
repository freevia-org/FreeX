using OxyPlot;
using OxyPlot.Series;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.UI;

public static partial class ChartRenderer
{
    private static ChartBarShape ResolveThreeDBarShape(ChartModel chart, int seriesIndex) =>
        chart.Type is ChartType.ThreeDColumn or ChartType.ThreeDBar
            ? chart.ResolveBarShape(seriesIndex)
            : ChartBarShape.Box;

    private static void DrawShapeFaces(
        IRenderContext rc,
        ChartBarShape shape,
        bool horizontal,
        OxyRect rect,
        double value,
        OxyRect plotArea,
        OxyColor fill)
    {
        if (fill.IsInvisible())
            return;

        var faces = ChartBarShapeGeometry.BuildPixelFaces(
            shape,
            horizontal,
            new LayoutRect(rect.Left, rect.Top, rect.Width, rect.Height),
            value,
            new LayoutRect(plotArea.Left, plotArea.Top, plotArea.Width, plotArea.Height));
        var color = new CellColor(fill.R, fill.G, fill.B);
        foreach (var face in faces)
        {
            var shaded = ChartBarShapeGeometry.Shade(color, face.Shade);
            var faceColor = OxyColor.FromArgb(fill.A, shaded.R, shaded.G, shaded.B);
            rc.DrawPolygon(
                face.Points.Select(p => new ScreenPoint(p.X, p.Y)).ToList(),
                faceColor,
                faceColor,
                0.5,
                EdgeRenderingMode.Automatic);
        }
    }

    /// <summary>
    /// A 3-D column series drawn as Excel's cylinder / cone / pyramid shapes. The items stay
    /// ordinary rectangles (values, hit testing, data labels); only the painting changes.
    /// </summary>
    private sealed class ShapedRectangleBarSeries : RectangleBarSeries
    {
        public ChartBarShape Shape { get; init; }

        public override void Render(IRenderContext rc)
        {
            if (Shape == ChartBarShape.Box)
            {
                base.Render(rc);
                return;
            }

            foreach (var item in Items)
            {
                var a = Transform(new DataPoint(item.X0, item.Y0));
                var b = Transform(new DataPoint(item.X1, item.Y1));
                var rect = new OxyRect(a, b);
                if (rect.Width <= 0 || rect.Height <= 0)
                    continue;

                var value = Math.Abs(item.Y1) >= Math.Abs(item.Y0) ? item.Y1 : item.Y0;
                var fill = item.Color.IsAutomatic() ? ActualFillColor : item.Color;
                DrawShapeFaces(rc, Shape, horizontal: false, rect, value, PlotModel.PlotArea, fill);
            }
        }
    }

    /// <summary>A 3-D bar series drawn as Excel's cylinder / cone / pyramid shapes (see <see cref="ShapedRectangleBarSeries"/>).</summary>
    private sealed class ShapedBarSeries : BarSeries
    {
        public ChartBarShape Shape { get; init; }

        protected override void RenderItem(IRenderContext rc, double barValue, double categoryValue, double actualBarWidth, BarItem item, OxyRect rect)
        {
            if (Shape == ChartBarShape.Box)
            {
                base.RenderItem(rc, barValue, categoryValue, actualBarWidth, item, rect);
                return;
            }

            var fill = item.Color.IsAutomatic() ? ActualFillColor : item.Color;
            DrawShapeFaces(rc, Shape, horizontal: true, rect, item.Value, PlotModel.PlotArea, fill);
        }
    }
}
