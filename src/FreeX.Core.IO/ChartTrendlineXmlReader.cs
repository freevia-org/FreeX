using System.Xml;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Reads a preserved trendline element for rendering.</summary>
public static class ChartTrendlineXmlReader
{
    private static readonly XNamespace ChartNamespace = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    public static ChartSeriesTrendline? Read(string? xml, int seriesIndex)
    {
        if (string.IsNullOrWhiteSpace(xml) || seriesIndex < 0) return null;
        try
        {
            var element = XElement.Parse(xml);
            if (element.Name != ChartNamespace + "trendline") return null;
            var chart = new ChartModel();
            new ChartSeriesTrendline { SeriesIndex = seriesIndex }.ApplyTo(chart);
            XlsxChartTrendlineErrorBarReader.ReadTrendlineInto(element, chart);
            return ChartSeriesTrendline.FromChart(chart, seriesIndex);
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
