using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

public static partial class XlsxChartPartReader
{
    /// <summary>
    /// Reads the 3-D column shape (<c>&lt;c:shape&gt;</c>) of a <c>&lt;c:bar3DChart&gt;</c> and of each
    /// of its series: Excel's cylinder, cone and pyramid column/bar charts and the Format Data Series
    /// "Column shape" choice.
    /// </summary>
    private static void ApplyBarShapes(XElement bar3DChart, ChartModel chart)
    {
        chart.BarShape = ParseBarShape(bar3DChart.Element(ChartNs + "shape")?.Attribute("val")?.Value) ?? ChartBarShape.Box;
        var shapes = new Dictionary<int, ChartBarShape>();
        var fallbackIndex = 0;
        foreach (var series in bar3DChart.Elements(ChartNs + "ser"))
        {
            var seriesIndex = XlsxChartSeriesRangeReader.ReadSeriesIndex(series, fallbackIndex);
            if (ParseBarShape(series.Element(ChartNs + "shape")?.Attribute("val")?.Value) is { } shape &&
                shape != chart.BarShape)
            {
                shapes[seriesIndex] = shape;
            }

            fallbackIndex++;
        }

        chart.SeriesBarShapes = shapes;
    }

    /// <summary>Reads <c>&lt;c:wireframe&gt;</c> of a <c>&lt;c:surfaceChart&gt;</c>/<c>&lt;c:surface3DChart&gt;</c>.</summary>
    private static void ApplySurfaceWireframe(XElement surfaceChart, ChartModel chart) =>
        chart.SurfaceWireframe = XlsxChartScalarReader.ReadOptionalBool(
            surfaceChart.Element(ChartNs + "wireframe")?.Attribute("val")?.Value) == true;

    internal static ChartBarShape? ParseBarShape(string? value) => value switch
    {
        "box" => ChartBarShape.Box,
        "cylinder" => ChartBarShape.Cylinder,
        "cone" => ChartBarShape.Cone,
        "coneToMax" => ChartBarShape.ConeToMax,
        "pyramid" => ChartBarShape.Pyramid,
        "pyramidToMax" => ChartBarShape.PyramidToMax,
        _ => null,
    };
}
