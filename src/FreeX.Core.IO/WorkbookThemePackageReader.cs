using System.IO.Compression;
using System.Xml.Linq;
using Free.Shared.Opc;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Reads the theme part of an Office .thmx package without importing its other parts.</summary>
public static class WorkbookThemePackageReader
{
    public static WorkbookTheme Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var document = OpcRelationships.Load(archive, "_rels/.rels")
            .FirstOrDefault(r => !r.IsExternal && r.Type.EndsWith("/officeDocument", StringComparison.Ordinal));
        if (string.IsNullOrWhiteSpace(document.Target))
            throw new InvalidDataException("The theme package has no document relationship.");

        var owner = OpcPathHelper.ResolveRelationshipTargetZipPath(archive, "", document.Target);
        var themePath = DrawingMlThemeReader.ResolveThemePartPath(archive, owner);
        if (themePath is null || archive.GetEntry(themePath) is not { } entry || entry.Length > 16 * 1024 * 1024)
            throw new InvalidDataException("The theme package has no supported theme part.");

        var xml = XlsxPackageXmlEditor.LoadXml(entry);
        XNamespace drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
        if (xml.Root?.Name != drawing + "theme" ||
            xml.Root.Element(drawing + "themeElements")?.Element(drawing + "clrScheme") is null)
            throw new InvalidDataException("The package does not contain a valid Office theme.");

        return XlsxWorkbookThemeReader.Read(xml);
    }
}
