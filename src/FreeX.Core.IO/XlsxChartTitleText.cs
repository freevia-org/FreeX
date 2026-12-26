using System.Xml.Linq;

namespace FreeX.Core.IO;

internal static class XlsxChartTitleText
{
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace ChartNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    public static string? Read(XElement? title)
    {
        if (title is null)
            return null;

        var paragraphs = title.Descendants(DrawingNs + "p").Select(paragraph =>
            string.Concat(paragraph.Descendants()
                .Where(element => element.Name == DrawingNs + "t" || element.Name == DrawingNs + "br")
                .Select(element => element.Name == DrawingNs + "br" ? "\n" : element.Value))).ToArray();
        var text = string.Join("\n", paragraphs);
        if (!string.IsNullOrWhiteSpace(text))
            return text;
        return title.Element(ChartNs + "tx")?.Element(ChartNs + "strRef")?
            .Element(ChartNs + "strCache")?.Elements(ChartNs + "pt")
            .OrderBy(point => (int?)point.Attribute("idx") ?? 0)
            .Select(point => point.Element(ChartNs + "v")?.Value).FirstOrDefault();
    }

    public static XElement Paragraph(string text, XNamespace drawingNs, Func<XElement?>? runProperties = null)
    {
        var paragraph = new XElement(drawingNs + "p");
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            if (index > 0)
                paragraph.Add(new XElement(drawingNs + "br"));
            if (lines[index].Length > 0)
                paragraph.Add(new XElement(drawingNs + "r", runProperties?.Invoke(),
                    new XElement(drawingNs + "t", lines[index])));
        }
        return paragraph;
    }
}
