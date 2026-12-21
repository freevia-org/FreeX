using System.Xml.Linq;

namespace FreeP.Core.IO;

/// <summary>Marks drawings synchronized by FreeP without changing their layout.</summary>
public static class SmartArtDrawingProvenance
{
    private static readonly XNamespace Dsp = "http://schemas.microsoft.com/office/drawing/2008/diagram";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace FreeP = "https://freex.local/freep/smartart/2026";
    private const string ExtensionUri = "{A79C32E1-622F-42B9-B0F4-26E1DCA3A867}";

    public static bool IsMarked(XDocument document) => document.Descendants(Dsp + "spPr")
        .Elements(A + "extLst").Elements(A + "ext")
        .Any(ext => (string?)ext.Attribute("uri") == ExtensionUri && ext.Element(FreeP + "preservedDrawing") is not null);

    public static bool Mark(XDocument document)
    {
        if (IsMarked(document))
            return true;

        var shape = document.Descendants(Dsp + "txBody").Select(body => body.Parent)
            .FirstOrDefault(parent => parent?.Name == Dsp + "sp");
        if (shape is null)
            return false;

        var properties = shape.Element(Dsp + "spPr");
        if (properties is null)
        {
            properties = new XElement(Dsp + "spPr");
            shape.Element(Dsp + "txBody")!.AddBeforeSelf(properties);
        }

        var extensions = properties.Element(A + "extLst");
        if (extensions is null)
        {
            extensions = new XElement(A + "extLst");
            properties.Add(extensions);
        }
        extensions.Add(new XElement(A + "ext", new XAttribute("uri", ExtensionUri),
            new XElement(FreeP + "preservedDrawing")));
        return true;
    }

    public static void Clear(XDocument document)
    {
        foreach (var extension in document.Descendants(Dsp + "spPr")
                     .Elements(A + "extLst").Elements(A + "ext")
                     .Where(ext => (string?)ext.Attribute("uri") == ExtensionUri &&
                                   ext.Element(FreeP + "preservedDrawing") is not null).ToArray())
        {
            var list = extension.Parent!;
            extension.Remove();
            if (!list.HasElements && !list.HasAttributes)
                list.Remove();
        }
    }
}
