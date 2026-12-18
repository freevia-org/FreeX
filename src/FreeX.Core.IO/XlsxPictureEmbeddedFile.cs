using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>FreeX attachment extension on a picture's nonvisual properties.</summary>
internal static class XlsxPictureEmbeddedFile
{
    internal const int MaxBytes = PictureEmbeddedFile.MaxBytes;
    internal const string ExtensionUri = "urn:freex:picture:embedded-file:v1";
    internal const string RelationshipType = "urn:freex:relationships:embedded-file";
    private static readonly XNamespace Fx = "urn:freex:picture:embedded-file:v1";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace SheetDrawing = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    internal static string? Write(ZipArchive archive, string drawingPath, PictureModel picture,
        XElement relationships, XNamespace packageRel)
    {
        if (picture.EmbeddedFile is not { } file)
            return null;
        if (file.Bytes.Length > MaxBytes)
            throw new InvalidDataException("Embedded files must be 32 MB or smaller.");
        var id = "rIdFreeXEmbeddedFile" + picture.Id.ToString("N");
        var path = "xl/embeddings/freexFile" + picture.Id.ToString("N") + ".freexbin";
        archive.GetEntry(path)?.Delete();
        using (var stream = archive.CreateEntry(path).Open())
            stream.Write(file.Bytes);
        XlsxPackageXmlEditor.EnsureDefaultContentType(archive, "freexbin", "application/octet-stream");
        relationships.Add(new XElement(packageRel + "Relationship",
            new XAttribute("Id", id), new XAttribute("Type", RelationshipType),
            new XAttribute("Target", "/" + path)));
        return id;
    }

    internal static XElement? AddExtension(XElement? list, string? relationshipId, string? fileName)
    {
        if (relationshipId is null || string.IsNullOrWhiteSpace(fileName))
            return list;
        list ??= new XElement(Drawing + "extLst");
        list.Add(new XElement(Drawing + "ext", new XAttribute("uri", ExtensionUri),
            new XElement(Fx + "embeddedFile", new XAttribute("name", fileName), new XAttribute(Rel + "id", relationshipId))));
        return list;
    }

    internal static PictureEmbeddedFile? Read(ZipArchive archive, string drawingPath, XElement picture,
        IReadOnlyDictionary<string, string> targets)
    {
        var entry = picture.Element(SheetDrawing + "nvPicPr")?.Element(SheetDrawing + "cNvPr")
            ?.Element(Drawing + "extLst")?.Elements(Drawing + "ext")
            .FirstOrDefault(e => (string?)e.Attribute("uri") == ExtensionUri)?.Element(Fx + "embeddedFile");
        var name = (string?)entry?.Attribute("name");
        var id = (string?)entry?.Attribute(Rel + "id");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id) ||
            !targets.TryGetValue(id, out var target))
            return null;
        var partPath = XlsxPackagePath.ResolveRelationshipTarget(drawingPath, target);
        if (!partPath.StartsWith("xl/embeddings/freexFile", StringComparison.Ordinal) ||
            !partPath.EndsWith(".freexbin", StringComparison.Ordinal))
            return null;
        var part = archive.GetEntry(partPath);
        if (part is null || part.Length > MaxBytes)
            return null;
        using var stream = part.Open();
        using var buffer = new MemoryStream((int)part.Length);
        stream.CopyTo(buffer);
        return new PictureEmbeddedFile(name, buffer.ToArray());
    }
}
