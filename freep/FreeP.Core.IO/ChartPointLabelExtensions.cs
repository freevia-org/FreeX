using System.Xml.Linq;

namespace FreeP.Core.IO;

internal static class ChartPointLabelExtensions
{
    private static readonly XNamespace Chart = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace FreeP = "http://freex.dev/freep/2026/presentation";
    private const string LeaderLinesUri = "{FC1C0E82-1C41-4C8E-8D5B-DA6433E5AD91}";

    // Native showLeaderLines applies to the collection, not an individual c:dLbl.
    public static XElement WriteLeaderLines(bool value) =>
        new(Chart + "extLst",
            new XElement(Chart + "ext", new XAttribute("uri", LeaderLinesUri),
                new XElement(FreeP + "pointLabelLeaderLines", new XAttribute("val", value ? "1" : "0"))));

    public static bool? ReadLeaderLines(XElement label) =>
        label.Element(Chart + "extLst")?.Elements(Chart + "ext")
            .FirstOrDefault(ext => (string?)ext.Attribute("uri") == LeaderLinesUri)?
            .Element(FreeP + "pointLabelLeaderLines")?.Attribute("val")?.Value switch
        {
            "1" => true,
            "0" => false,
            _ => null
        };
}
