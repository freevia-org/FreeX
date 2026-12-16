using System.Globalization;
using System.Xml.Linq;

namespace FreeX.Core.IO;

/// <summary>Resolves an OLE VML shape without confusing its local id with its Office spid.</summary>
internal static class XlsxOleVmlIdentity
{
    private static readonly XNamespace VmlNs = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace OfficeNs = "urn:schemas-microsoft-com:office:office";
    private const string Prefix = "_x0000_s";

    public static bool TryFind(XDocument vml, uint shapeId, out XElement? shape)
    {
        shape = null;
        var target = Prefix + shapeId.ToString(CultureInfo.InvariantCulture);
        var shapes = vml.Descendants(VmlNs + "shape").ToArray();
        var matches = shapes.Where(s => (string?)s.Attribute("id") == target ||
            (string?)s.Attribute(OfficeNs + "spid") == target).ToArray();
        if (matches.Length == 0)
            return true;
        if (matches.Length != 1)
            return false;

        var candidate = matches[0];
        var id = (string?)candidate.Attribute("id");
        var spid = (string?)candidate.Attribute(OfficeNs + "spid");
        if (spid is not null && spid != target ||
            id is not null && id.StartsWith(Prefix, StringComparison.Ordinal) &&
            uint.TryParse(id.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out _) &&
            id != target ||
            id is not null && shapes.Count(s => (string?)s.Attribute("id") == id) != 1)
            return false;

        shape = candidate;
        return true;
    }

    public static XElement? Find(XDocument vml, uint shapeId) =>
        TryFind(vml, shapeId, out var shape) ? shape :
            throw new InvalidDataException("The OLE VML shape identity is conflicting or ambiguous.");
}
