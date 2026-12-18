using System.Text.Json;
using System.Xml.Linq;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static class XlsxWorksheetTextImportMapper
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace FreeX = "urn:freex:text-import:v1";
    private const string Uri = "urn:freex:text-import:v1";

    public static IReadOnlyList<WorksheetTextImportSource> Read(XDocument xml, XNamespace ns)
    {
        var result = new List<WorksheetTextImportSource>();
        var extension = xml.Root?.Element(ns + "extLst")?.Elements(ns + "ext")
            .FirstOrDefault(element => (string?)element.Attribute("uri") == Uri);
        foreach (var element in extension?.Elements(FreeX + "source") ?? [])
        {
            if (element.Value.Length > 65536)
                continue;
            try
            {
                var source = JsonSerializer.Deserialize<WorksheetTextImportSource>(element.Value);
                if (source is { IsValid: true } && !result.Any(item => item.Row == source.Row && item.Col == source.Col))
                    result.Add(source);
            }
            catch (JsonException) { }
        }
        return result;
    }

    public static void Save(XlsxWorksheetXmlEditSession session, Workbook workbook)
    {
        foreach (var sheet in workbook.Sheets)
        {
            if (!session.TryGetWorksheet(sheet, out var edit))
                continue;
            var root = edit.Root;
            var list = root.Element(Main + "extLst");
            var existing = list?.Elements(Main + "ext").Where(e => (string?)e.Attribute("uri") == Uri).ToList() ?? [];
            var sources = sheet.TextImportSources.Where(source => source.IsValid).ToList();
            if (existing.Count == 0 && sources.Count == 0)
                continue;
            foreach (var element in existing)
                element.Remove();
            if (sources.Count > 0)
            {
                if (list is null)
                {
                    list = new XElement(Main + "extLst");
                    XlsxWorksheetElementOrder.Insert(root, list);
                }
                list.Add(new XElement(Main + "ext", new XAttribute("uri", Uri),
                    sources.Select(source => new XElement(FreeX + "source", JsonSerializer.Serialize(source)))));
            }
            else if (list is not null && !list.HasElements)
                list.Remove();
            session.MarkDirty(edit);
        }
    }
}
