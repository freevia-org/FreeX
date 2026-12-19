using System.Xml;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Reads a preserved chart error-bar element for rendering.</summary>
public static class ChartErrorBarXmlReader
{
    private static readonly XNamespace ChartNamespace = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    public static ChartSeriesErrorBars? Read(string? xml, int seriesIndex)
    {
        if (string.IsNullOrWhiteSpace(xml) || seriesIndex < 0) return null;
        try
        {
            var element = XElement.Parse(xml);
            if (element.Name != ChartNamespace + "errBars") return null;
            var chart = new ChartModel();
            new ChartSeriesErrorBars { SeriesIndex = seriesIndex }.ApplyTo(chart);
            XlsxChartTrendlineErrorBarReader.ReadErrorBarsInto(element, chart);
            return ChartSeriesErrorBars.FromChart(chart, seriesIndex) with { PreservedXml = xml };
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
