using System.Text.Json;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Retains FreeX's cached conditional display elements in picture snapshot groups.</summary>
internal static class XlsxPictureCellDisplayMetadata
{
    private static readonly XNamespace FreeX = "http://schemas.freexapp.com/drawing/2026/camera";
    private const string ExtensionUri = "{9A53EB91-CC09-441D-9545-67174C58930E}";

    public static XElement? Write(PictureCellSnapshot cell, XNamespace drawing)
    {
        if (cell.ConditionalIcon is null && cell.ConditionalDataBar is null && !cell.IsNumericOrDate)
            return null;

        var metadata = new XElement(FreeX + "cellDisplay", new XAttribute(XNamespace.Xmlns + "fx", FreeX.NamespaceName));
        if (cell.IsNumericOrDate) metadata.Add(new XAttribute("numeric", "1"));
        if (cell.ConditionalIcon is { } icon) metadata.Add(new XAttribute("icon", JsonSerializer.Serialize(icon)));
        if (cell.ConditionalDataBar is { } bar) metadata.Add(new XAttribute("bar", JsonSerializer.Serialize(bar)));
        return new XElement(drawing + "extLst", new XElement(drawing + "ext", new XAttribute("uri", ExtensionUri), metadata));
    }

    public static PictureCellSnapshot Read(PictureCellSnapshot cell, XElement? properties, XNamespace drawing)
    {
        var metadata = properties?.Element(drawing + "extLst")?.Elements(drawing + "ext")
            .FirstOrDefault(ext => (string?)ext.Attribute("uri") == ExtensionUri)?.Element(FreeX + "cellDisplay");
        if (metadata is null) return cell;
        try
        {
            var icon = (string?)metadata.Attribute("icon");
            var bar = (string?)metadata.Attribute("bar");
            return cell with
            {
                IsNumericOrDate = (string?)metadata.Attribute("numeric") == "1",
                ConditionalIcon = icon is { Length: < 2048 } ? JsonSerializer.Deserialize<ConditionalFormatIcon>(icon) : null,
                ConditionalDataBar = bar is { Length: < 2048 } ? JsonSerializer.Deserialize<ConditionalFormatDataBar>(bar) : null
            };
        }
        catch (JsonException)
        {
            return cell;
        }
    }
}
