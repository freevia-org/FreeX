using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// A table and its columns point at differential formats (&lt;dxf&gt;) in styles.xml by index
/// (dataDxfId, headerRowDxfId, totalsRowDxfId and the border variants). A save regenerates the
/// &lt;dxfs&gt; list (conditional formats first), so the source index can point past the end of the
/// list (Excel then repairs the table) or at an unrelated format. On load each referenced dxf is
/// carried with the table as XML under a "#dxf:" key; on save it is appended to the current list
/// and the attribute repointed at it. An index that can be neither carried nor resolved is dropped.
/// </summary>
internal static class XlsxStructuredTableDxfCarrier
{
    private const string CarriedPrefix = "#dxf:";
    private static readonly XNamespace WorkbookNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static readonly string[] DxfAttributes =
    [
        "headerRowDxfId",
        "dataDxfId",
        "totalsRowDxfId",
        "headerRowBorderDxfId",
        "tableBorderDxfId",
        "totalsRowBorderDxfId",
    ];

    public static bool IsCarriedKey(string name) => name.StartsWith(CarriedPrefix, StringComparison.Ordinal);

    internal static void Attach(ZipArchive archive, Dictionary<string, List<PendingStructuredTableModel>> tablesBySheetName)
    {
        if (tablesBySheetName.Count == 0)
            return;

        IReadOnlyList<string> sourceDxfs;
        try
        {
            var stylesEntry = archive.GetEntry("xl/styles.xml");
            if (stylesEntry is null)
                return;
            var styles = XlsxPackageXmlEditor.LoadXml(stylesEntry);
            sourceDxfs = styles.Root?.Element(WorkbookNs + "dxfs")?.Elements(WorkbookNs + "dxf")
                .Select(dxf => dxf.ToString(SaveOptions.DisableFormatting))
                .ToList() ?? [];
        }
        catch
        {
            return;
        }

        if (sourceDxfs.Count == 0)
            return;

        foreach (var tables in tablesBySheetName.Values)
        {
            for (var i = 0; i < tables.Count; i++)
            {
                var table = tables[i];
                tables[i] = table with
                {
                    NativeAttributes = WithCarriedDxfs(table.NativeAttributes, sourceDxfs),
                    Columns = table.Columns
                        .Select(column => column with { NativeAttributes = WithCarriedDxfs(column.NativeAttributes, sourceDxfs) })
                        .ToList(),
                };
            }
        }
    }

    private static IReadOnlyDictionary<string, string>? WithCarriedDxfs(
        IReadOnlyDictionary<string, string>? attributes,
        IReadOnlyList<string> sourceDxfs)
    {
        if (attributes is null || !DxfAttributes.Any(attributes.ContainsKey))
            return attributes;

        var result = new Dictionary<string, string>(attributes, StringComparer.Ordinal);
        foreach (var name in DxfAttributes)
        {
            if (attributes.TryGetValue(name, out var value) &&
                int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) &&
                index >= 0 && index < sourceDxfs.Count)
            {
                result[CarriedPrefix + name] = sourceDxfs[index];
            }
        }

        return result;
    }

    /// <summary>
    /// Repoints the dxf-id attributes already written on <paramref name="element"/> (a table or
    /// tableColumn) at formats appended to <paramref name="dxfs"/>, from the dxf XML carried in
    /// <paramref name="nativeAttributes"/>. Returns true when <paramref name="dxfs"/> changed.
    /// </summary>
    public static bool Remap(XElement element, IReadOnlyDictionary<string, string>? nativeAttributes, XElement? dxfs)
    {
        var changed = false;
        foreach (var name in DxfAttributes)
        {
            var attribute = element.Attribute(name);
            if (attribute is null)
                continue;

            if (dxfs is not null &&
                nativeAttributes is not null &&
                nativeAttributes.TryGetValue(CarriedPrefix + name, out var dxfXml) &&
                TryParseDxf(dxfXml) is { } dxf)
            {
                var newIndex = dxfs.Elements(WorkbookNs + "dxf").Count();
                dxfs.Add(dxf);
                attribute.Value = newIndex.ToString(CultureInfo.InvariantCulture);
                changed = true;
                continue;
            }

            var count = dxfs?.Elements(WorkbookNs + "dxf").Count() ?? 0;
            if (!int.TryParse(attribute.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= count)
                attribute.Remove();
        }

        return changed;
    }

    private static XElement? TryParseDxf(string xml)
    {
        try
        {
            var dxf = XElement.Parse(xml);
            return dxf.Name == WorkbookNs + "dxf" ? dxf : null;
        }
        catch
        {
            return null;
        }
    }
}
